using System;
using System.Collections.Generic;
using Comfort.Common;
using Diz.Jobs;
using Diz.Skinning;
using EFT;
using EFT.Visual;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>
/// The mannequin of the hideout. One stands near the player, and each time they look away there is one more and all are
/// closer. They never move in sight. When the crowd is gone, one stays with the player for the rest of the raid: it
/// steps into their way while they turn, and is gone once they look elsewhere.
/// </summary>
internal sealed class Mannequins : Haunt
{
    internal override bool ShowsFigure => true;
    internal override string Name => "Mannequins";
    protected override string About => "A mannequin stands somewhere near. Each time you look away there is one more, and they are closer. Afterwards one of them follows you for the rest of the raid and appears when you turn. They cannot hurt you or block your way, and shots do nothing to them.";
    protected override float MinDread => 0.4f;
    protected override float Cooldown => 900f;
    internal override float Relief => 0.1f;
    internal override bool Running => _state != State.Off;
    /// <summary>They are patient, and the follower never keeps other things from happening.</summary>
    internal override bool Busy => _state == State.Vanishing || _state == State.Gathering && _crowd.Count > 3;

    private enum State { Off, Loading, Gathering, Vanishing, Following }

    private const float LoadTime = 25f, Patience = 260f, VanishTime = 0.45f;
    private static readonly (EBodyModelPart Part, string Path)[] Bundles =
    {
        (EBodyModelPart.Body, "assets/content/characters/character/prefabs/top_mannequin.bundle"),
        (EBodyModelPart.Feet, "assets/content/characters/character/prefabs/pants_mannequin.bundle"),
        (EBodyModelPart.Head, "assets/content/characters/character/prefabs/head_mannequin.bundle"),
    };
    // Poses in Dummy: hanging arms, two from a shop window, and pointing.
    private static readonly int[] Poses = { 6, 15, 16, 15, 16, 7 };

    private static Mannequins _live;

    private sealed class One
    {
        internal Dummy Body;
        internal int Pose;
        internal float LastOn, Seen, PlacedAt;
        /// <summary>It is the player's turn to look away.</summary>
        internal bool Noticed;
    }

    private State _state;
    private Il2CppSystem.Threading.Tasks.Task _loading;
    private GameObject _store;
    private readonly List<BodyPart> _parts = new();
    private readonly List<One> _crowd = new();
    /// <summary>Made, but without a place yet.</summary>
    private One _spare;
    private float _since, _until, _stepAt, _next;
    /// <summary>How far away the crowd may be by now. Only ever shrinks, so walking on does not shake them off.</summary>
    private float _reach;
    /// <summary>When a shot at them was last written to the log.</summary>
    private float _shotAt;

    // The one that follows.
    private One _follower;
    private float _yaw, _swing, _readyAt, _side, _cameAt;
    private int _visits;
    private bool _leaving;

    protected override bool TryStart(float power)
    {
        if (Raid.InFight)
        {
            Detail = "Not during a fight. Wait until 20 seconds after the last shot near you.";
            return false;
        }
        if (Plugin.Crowd.Value == 0 && !Plugin.Follower.Value)
        {
            Detail = "Both the crowd and the follower are switched off in the settings.";
            return false;
        }
        if (!Singleton<ObjectsFactory>.Instantiated || Raid.Player.PlayerBody.SkeletonRootJoint is not { } skeleton || !skeleton)
        {
            Detail = "The game's models are not available.";
            return false;
        }
        var models = new Il2CppSystem.Collections.Generic.List<ResourceKey>();
        foreach (var (_, path) in Bundles) models.Add(Key(path));
        _loading = Singleton<ObjectsFactory>.Instance.LoadBundlesAndCreatePools(ObjectsFactory.PoolsCategory.Raid, ObjectsFactory.AssemblyType.Online,
            models.Cast<Il2CppSystem.Collections.Generic.ICollection<ResourceKey>>(), JobYieldPriority.General, null, default(Il2CppSystem.Threading.CancellationToken));
        _live = this;
        _shotAt = float.MinValue;
        _visits = 0;
        Enter(State.Loading);
        Detail = Plugin.Crowd.Value > 0 ? "The first one comes where you are not looking. Look around, then look away." : "It follows you from now on. Turn round.";
        return true;
    }

    /// <summary>The test key again: no more waiting.</summary>
    internal override bool Poke()
    {
        switch (_state)
        {
            case State.Off:
                return false;
            case State.Gathering:
                Detail = $"{_crowd.Count} of {Plugin.Crowd.Value} are here{(_crowd.Count > 0 ? $", the nearest is {Nearest().Body.Where()}" : "")}. More come when you look away.";
                _stepAt = 0f;
                foreach (var one in _crowd) one.Noticed = true;
                break;
            case State.Following:
                _readyAt = 0f;
                Detail = _follower.Body.Shown ? $"The follower is {_follower.Body.Where()}." : "The follower comes the next time you turn.";
                break;
            default:
                Detail = "One moment.";
                break;
        }
        return true;
    }

    private void Enter(State state)
    {
        _state = state;
        _since = Raid.Clock;
    }

    protected override void Run()
    {
        if (!Enabled)
        {
            Reset();
            return;
        }
        switch (_state)
        {
            case State.Loading:
                if (_loading.IsCompleted && !_loading.IsFaulted && !_loading.IsCanceled)
                {
                    _loading = null;
                    Unpack();
                    if (Plugin.Crowd.Value == 0) Follow();
                    else
                    {
                        _until = Raid.Clock + Patience;
                        _next = _stepAt = 0f;
                        _reach = 10f;
                        Enter(State.Gathering);
                    }
                }
                else if (_loading.IsCompleted || Raid.Clock - _since > LoadTime)
                {
                    Plugin.Logger.LogWarning($"Mannequins: the game's models did {(_loading.IsCompleted ? "not load: " + _loading.Exception?.Message : "not load in time")}.");
                    Reset();
                }
                break;
            case State.Gathering:
                Gather();
                break;
            case State.Vanishing:
                float gone = (Raid.Clock - _since) / VanishTime;
                foreach (var one in _crowd)
                    if (one.Body.Shown) one.Body.Darken(Mathf.Clamp01(gone * 2.5f), Mathf.Clamp01(gone * 2.5f - 1.2f));
                if (gone < 1f) break;
                Clear();
                if (Plugin.Follower.Value) Follow();
                else Reset();
                break;
            case State.Following:
                if (Plugin.Follower.Value) Shadow();
                else Reset();
                break;
        }
    }

    // ---- The model ----

    private static ResourceKey Key(string path) => new() { path = path, rcid = "" };

    /// <summary>Its parts name the bones they hang on, just like clothing. The player's skeleton knows those names.</summary>
    private void Unpack()
    {
        _store = new GameObject("ParanormalMannequinParts");
        _store.SetActive(false);
        var bones = Raid.Player.PlayerBody.SkeletonRootJoint.Bones;
        _parts.Clear();
        foreach (var (part, path) in Bundles)
        {
            var model = EasyAssetsExtensions.InstantiateAsset<LoddedSkin>(Singleton<ObjectsFactory>.Instance.EasyAssets, Key(path), _store.transform);
            if (!model || model._lods == null) throw new InvalidOperationException($"The mannequin has no {part}.");
            bool found = false;
            foreach (var lod in model._lods)
            {
                if (!lod) continue;
                var skin = lod.TryCast<Skin>() ?? lod.TryCast<TorsoSkin>()?.GetSkin();
                if (!skin) skin = model.GetComponentInChildren<Skin>(true);
                var renderer = skin ? skin._skinnedMeshRenderer : null;
                var names = skin ? skin._bonePaths : null;
                if (!renderer || !renderer.sharedMesh || names == null || names.Length == 0) continue;
                var list = new Il2CppReferenceArray<Transform>(names.Length);
                int missing = 0;
                for (int i = 0; i < names.Length; i++)
                {
                    if (bones.TryGetValue(names[i], out var bone) && bone) list[i] = bone;
                    else missing++;
                }
                if (missing == names.Length) throw new InvalidOperationException($"None of the bones of the mannequin's {part} are known, such as {names[0]}.");
                if (missing > 0) Plugin.Logger.LogWarning($"Mannequins: {missing} of {names.Length} bones of {part} are unknown.");
                _parts.Add(new BodyPart(part, renderer, list));
                found = true;
                break;
            }
            if (!found) throw new InvalidOperationException($"The mannequin's {part} has nothing to show.");
        }
    }

    private One New()
    {
        var one = new One { Body = Dummy.Make("ParanormalMannequin", false, false, false, _parts), Pose = Poses[Random.Range(0, Poses.Length)] };
        one.Body.Hide();
        return one;
    }

    // ---- The crowd ----

    private void Gather()
    {
        One near = null;
        float unseen = float.MaxValue;
        bool any = false;
        foreach (var one in _crowd)
        {
            Look(one);
            if (near == null || one.Body.Distance() < near.Body.Distance()) near = one;
            if (!one.Noticed) continue;
            any = true;
            unseen = Mathf.Min(unseen, Raid.Clock - one.LastOn);
        }
        float away = near?.Body.Distance() ?? float.MaxValue;
        float least = Plugin.JumpScares.Value ? 2.2f : 3.2f;
        bool full = _crowd.Count >= Plugin.Crowd.Value;
        // While they are being shot at, and shortly after, being seen close up does not end it: it would look like the shot did.
        bool shot = Raid.Clock - _shotAt < 8f;
        string why = Raid.Attacked ? "someone shot near you or you were hurt" : Raid.Leaving ? "you are leaving"
            : away < 1.3f ? "you came close" : full && !shot && away < least + 0.8f && near.Seen > 0.8f ? "they were close enough" : Raid.Clock > _until && !shot ? "their time is up" : null;
        if (why != null)
        {
            Plugin.Logger.LogInfo($"Mannequins: {_crowd.Count} are gone, {why}.");
            if (_crowd.Count > 0)
            {
                Haunts.Also<Lights>(0.6f);
                Audio.Play("gone", near.Body.Top, 0.6f, 3f, 30f, 0.8f, 1.2f);
                if (away < 4f) Director.Scare(0.06f);
            }
            Enter(State.Vanishing);
            return;
        }

        if (Raid.Clock < _next || Raid.InFight) return;
        // Once one was seen, looking away is enough. Unnoticed, they take their time.
        bool step = _crowd.Count == 0 || Raid.Clock - _stepAt > (any ? 2.2f : full ? 8f : 14f) && (!any || unseen > 0.35f);
        if (!step) return;
        _next = Raid.Clock + 0.25f;

        int moved = 0;
        foreach (var one in _crowd)
        {
            if (!one.Body.OffScreen()) continue;
            float now = one.Body.Distance();
            if (now <= least + 0.2f) continue;
            float max = Mathf.Max(least + 0.3f, Mathf.Min(_reach * 1.35f, now * 0.88f)), min = Mathf.Max(least - 0.3f, max * 0.6f);
            // From where it stood, or from anywhere if it was left behind or there is no room.
            if (now < _reach * 2.5f && Put(one, one.Body.Feet - Raid.Feet, 25f, min, max, 8) || Put(one, Raid.Direction(180f), 115f, min, max, 10)) moved++;
        }
        bool more = false;
        if (!full)
        {
            var one = _spare ??= New();
            float close = Mathf.Min(_reach, Mathf.Lerp(11f, 5f, _crowd.Count / 6f));
            more = Put(one, Raid.Direction(180f), 120f, close * 0.6f, close * 1.3f, 24);
            if (more)
            {
                _crowd.Add(one);
                _spare = null;
            }
        }
        if (moved == 0 && !more)
        {
            // No room here.
            _next = Raid.Clock + 0.6f;
            return;
        }
        _stepAt = Raid.Clock;
        _reach = Mathf.Max(least, _reach * 0.82f);
        foreach (var one in _crowd) one.Noticed = false;
        var nearest = Nearest();
        if (_crowd.Count > 1) Audio.Play("creak", nearest.Body.Middle, 0.4f, 2f, 20f, Random.Range(1.5f, 1.8f), 1.2f);
        Plugin.Logger.LogInfo($"Mannequins: {_crowd.Count} of {Plugin.Crowd.Value}, {moved} came closer, the nearest is {nearest.Body.Where()}, wanted within {_reach * 1.35f:0.0} m next.");
    }

    private One Nearest()
    {
        One best = null;
        foreach (var one in _crowd)
            if (best == null || one.Body.Distance() < best.Body.Distance()) best = one;
        return best;
    }

    /// <summary>Keeps track of when the player saw it.</summary>
    private static bool Look(One one)
    {
        if (one.Body.OffScreen()) return false;
        // On screen, even if something is in front of it.
        one.LastOn = Raid.Clock;
        if (!one.Body.Watched()) return false;
        one.Seen += Raid.Dt;
        if (one.Seen > 0.1f) one.Noticed = true;
        return true;
    }

    // ---- The one that follows ----

    private void Follow()
    {
        _follower = New();
        _yaw = Raid.Camera.transform.eulerAngles.y;
        _swing = 0f;
        _leaving = false;
        // Let them believe that it is over.
        Rest(Plugin.Crowd.Value == 0 ? 0f : 0.7f);
        Enter(State.Following);
        Plugin.Logger.LogInfo("Mannequins: one follows you from now on.");
    }

    private void Rest(float share) => _readyAt = Raid.Clock + Plugin.FollowerPause.Value * share * Random.Range(0.6f, 1.5f) * Mathf.Lerp(1.2f, 0.7f, Director.Dread);

    private void Shadow()
    {
        // How far the player has turned in one go, more than 0 = to the right.
        float yaw = Raid.Camera.transform.eulerAngles.y, turned = Mathf.DeltaAngle(_yaw, yaw);
        _yaw = yaw;
        // Older movement fades, so that slowly looking around does not add up. A mouse does not move in every frame.
        _swing = _swing * Mathf.Exp(-Raid.Dt / 0.35f) + turned;

        var body = _follower.Body;
        if (!body.Alive)
        {
            Reset();
            return;
        }
        if (_leaving)
        {
            float gone = (Raid.Clock - _since) / VanishTime;
            body.Darken(Mathf.Clamp01(gone * 2.5f), Mathf.Clamp01(gone * 2.5f - 1.2f));
            if (gone >= 1f) Dismiss();
            return;
        }
        if (body.Shown)
        {
            Stand(body);
            return;
        }
        // It waits for a turn, and keeps out of fights and other events.
        if (Raid.Clock < _readyAt || Raid.Clock < _next || Mathf.Abs(_swing) < 28f || Raid.InFight || Raid.Leaving || FalseDeath.Dark || Haunts.OthersBusy(this)) return;
        if (!Come()) return;
        _visits++;
        Plugin.Logger.LogInfo($"Mannequins: the follower comes, visit {_visits}, {body.Where()}, as you turn {(_side > 0f ? "right" : "left")}.");
    }

    /// <summary>To the side the player is turning to.</summary>
    private bool Come()
    {
        _next = Raid.Clock + 0.04f;
        // Just beyond the side of the picture they are turning to.
        float edge = Mathf.Atan(Mathf.Tan(Raid.Camera.fieldOfView * 0.5f * Mathf.Deg2Rad) * Raid.Camera.aspect * 1.3f) * Mathf.Rad2Deg;
        float far = Mathf.Lerp(10f, 3.5f, _visits / 9f) * Random.Range(0.8f, 1.35f);
        _follower.Pose = Poses[Random.Range(0, Poses.Length)];
        // Not much further round, as most turns are a quarter of a circle or less.
        float side = Mathf.Sign(_swing), spread = Mathf.Max(5f, (170f - edge) * 0.16f);
        if (!Put(_follower, Raid.Direction(side * (edge + 4f + spread)), spread, far * 0.6f, far, 5)) return false;
        _side = side;
        _cameAt = _follower.Body.Distance();
        return true;
    }

    private void Stand(Dummy body)
    {
        bool before = _follower.Noticed;
        bool watched = Look(_follower);
        float away = body.Distance();
        if (!before && _follower.Noticed)
        {
            Plugin.Logger.LogInfo($"Mannequins: the follower is seen, {away:0.0} m away.");
            Director.Scare(away < 4f ? 0.03f : 0.015f);
            if (away < 3f && Plugin.JumpScares.Value) Audio.Play("appear", body.Top, 0.5f, 3f, 40f);
        }
        if (watched && away < 1.2f)
        {
            Plugin.Logger.LogInfo("Mannequins: the follower vanishes, you came close.");
            _leaving = true;
            _since = Raid.Clock;
            Haunts.Also<Lights>(0.4f);
            Audio.Play("gone", body.Top, 0.5f, 2.5f, 25f, 0.8f, 1.2f);
            return;
        }
        float unseen = Raid.Clock - _follower.LastOn;
        if (!_follower.Noticed && unseen > 0f)
        {
            // They turned back before they saw it: it is on that side now.
            if (Raid.Clock >= _next && Mathf.Abs(_swing) >= 28f && Mathf.Sign(_swing) != _side && !Raid.InFight && Come()) return;
            // They walked off.
            if (away > _cameAt * 1.6f + 2f)
            {
                Dismiss();
                return;
            }
        }
        // Looked away from, or never found at all. It has gone without a sound.
        if (unseen < (_follower.Noticed ? 0.5f : 7f)) return;
        if (_follower.Noticed) Audio.Play("creak", body.Middle, 0.3f, 2f, 16f, Random.Range(1.5f, 1.8f), 1.2f);
        Dismiss();
    }

    private void Dismiss()
    {
        // Never seen: that visit does not count.
        if (_follower.Noticed) Rest(1f);
        else
        {
            _visits--;
            _readyAt = Raid.Clock + 2f;
        }
        // Black for good once it has dissolved, so it needs a new body.
        if (_leaving)
        {
            _follower.Body.Destroy();
            _follower = New();
        }
        _leaving = false;
        _follower.Body.Hide();
        _follower.Noticed = false;
        _follower.Seen = 0f;
    }

    // ---- Places ----

    /// <summary>
    /// Stands it on open floor, out of the picture but with nothing between it and the player. The body faces roughly
    /// towards them, the head exactly.
    /// </summary>
    private bool Put(One one, Vector3 way, float spread, float min, float max, int tries)
    {
        var body = one.Body;
        bool shown = body.Shown;
        var old = body.Now;
        var eye = Raid.Camera.transform.position;
        way.y = 0f;
        if (way.sqrMagnitude < 0.01f) way = Raid.Direction(180f);
        way.Normalize();
        bool touched = false;
        for (int i = 0; i < tries; i++)
        {
            var over = eye + Quaternion.AngleAxis(Random.Range(-spread, spread), Vector3.up) * way * Random.Range(min, max);
            if (Raid.InView(over) || Raid.Hidden(eye, over)) continue;
            if (!Physics.Raycast(over, Vector3.down, out var ground, 3.4f, Raid.Solid, QueryTriggerInteraction.Ignore)) continue;
            if (ground.normal.y < 0.94f || Mathf.Abs(ground.point.y - Raid.Feet.y) > 1.8f || Raid.BotWithin(ground.point, 3f) || Crowded(one, ground.point)) continue;
            touched = true;
            Pose(body, ground.point, Raid.Facing(ground.point) + (one.Pose == 7 ? 0f : Random.Range(-40f, 40f)), one.Pose, eye);
            if (!body.OffScreen() || !body.Fits() || Raid.Hidden(eye, body.Middle + Vector3.up * 0.3f)) continue;
            body.Show();
            one.PlacedAt = one.LastOn = Raid.Clock;
            one.Seen = 0f;
            one.Noticed = false;
            return true;
        }
        if (touched && shown) Pose(body, old.Feet, old.Turn, old.Pose, eye);
        return false;
    }

    private static void Pose(Dummy body, Vector3 feet, float turn, int pose, Vector3 eye)
    {
        body.Place(feet, turn, pose);
        body.Stare(eye, Random.Range(-9f, 9f));
    }

    private bool Crowded(One self, Vector3 at)
    {
        foreach (var one in _crowd)
            if (one != self && one.Body.Shown && (one.Body.Feet - at).sqrMagnitude < 1.1f * 1.1f) return true;
        return false;
    }

    /// <summary>
    /// True if the shot was meant for one of them. It goes through and they stand there as before, but it is no fight.
    /// With somebody alive behind them it is one.
    /// </summary>
    internal static bool HeardShot(Vector3 from, Vector3 way)
    {
        var live = _live;
        if (live == null || !Raid.Ready || live._state is not (State.Gathering or State.Following)) return false;
        if ((from - Raid.Head).sqrMagnitude > 9f || way.sqrMagnitude < 0.0001f) return false;
        way.Normalize();
        bool hit = live._follower is { } follower && follower.Body.Alive && follower.Body.Shown && follower.Body.Hit(from, way);
        foreach (var one in live._crowd) hit |= one.Body.Alive && one.Body.Hit(from, way);
        if (!hit || Raid.BotAhead(from, way)) return false;
        // Not for every bullet of a burst.
        if (Raid.Clock - live._shotAt > 3f) Plugin.Logger.LogInfo("Mannequins: shot, and still standing.");
        live._shotAt = Raid.Clock;
        return true;
    }

    private void Clear()
    {
        foreach (var one in _crowd) one.Body.Destroy();
        _crowd.Clear();
        _spare?.Body.Destroy();
        _spare = null;
    }

    protected override void Reset()
    {
        _state = State.Off;
        _live = null;
        Clear();
        _follower?.Body.Destroy();
        _follower = null;
        _leaving = false;
        _parts.Clear();
        if (_store) UnityEngine.Object.Destroy(_store);
        _store = null;
        _loading = null;
    }
}

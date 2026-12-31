using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>
/// Black arms fade in and rise out of the floor, pair after pair, and then out of the walls and the ceiling
/// if there are any close by, until they are all round the player.
/// Their hands twitch without a pause. Then they all hold still at once, and are gone.
/// </summary>
internal sealed class BlackHands : Haunt
{
    internal override string Name => "Black hands";
    protected override string About => "Black hands rise out of the floor all around you, and out of the walls and ceiling if they are close, twitching rapidly. After a while they all stop at once and are pulled back in. They cannot touch you. They go away at once if someone shoots near you or you are hurt.";
    protected override float MinDread => 0.65f;
    protected override float Weight => 1f;
    protected override float Cooldown => 480f;
    internal override float Relief => 0.12f;
    internal override bool Running => _state != State.Off;

    private enum State { Off, Rising, Around, Still, Sinking }

    private enum On { Floor, Wall, Ceiling }

    private const int Fewest = 4, MostOnFloor = 18;
    private const float Low = -0.32f, AroundTime = 11f, StillTime = 0.9f, Apart = 0.55f;
    // The floor first. Without a wall or a ceiling close by, more of them come out of the floor.
    private const string Order = "FFFFFFWFWCFWFCWFWCFWFCWFWF";
    // First where the player looks, last behind them.
    private static readonly float[] Turns = { 0f, 48f, -48f, 95f, -95f, 140f, -140f, 180f };

    private sealed class Pair
    {
        internal Arms Arms;
        /// <summary>What it comes out of, and what it is meant to come out of if there is any.</summary>
        internal On On, Meant;
        /// <summary>Where it comes out, and which way that surface faces.</summary>
        internal Vector3 At, Normal = Vector3.up, Forward;
        internal int Failed;
        internal float Height = Low, Top, Phase, Retry;
        internal bool Up;
    }

    private readonly List<Pair> _pairs = new();
    private State _state;
    private float _since, _next, _until, _nextSound, _nextWhoosh, _sinkTime, _slowest;

    protected override bool TryStart(float power)
    {
        if (Raid.InFight)
        {
            Detail = "Not during a fight. Wait until 20 seconds after the last shot near you.";
            return false;
        }
        if (Raid.NearestBot < 20f)
        {
            Detail = $"Someone is only {Raid.NearestBot:0} m away.";
            return false;
        }
        int room = 0;
        foreach (float turn in Turns)
            if (FloorSpot(turn, 1.4f, 2.4f, out _)) room++;
        if (room < Fewest)
        {
            Detail = "There is too little open floor around you.";
            return false;
        }
        _next = _nextWhoosh = _slowest = 0f;
        _until = Raid.Clock + 40f;
        _nextSound = Raid.Clock + 2f;
        Enter(State.Rising);
        Detail = "They rise in front of you first. Look at the floor.";
        return true;
    }

    private void Enter(State state)
    {
        _state = state;
        _since = Raid.Clock;
    }

    protected override void Run()
    {
        if (_state != State.Sinking)
        {
            if (Raid.Attacked) Sink(0.4f, "someone shot near you or you were hurt");
            else if (Raid.Leaving) Sink(0.6f, "you are at an extract");
        }
        float time = Raid.Clock - _since;
        switch (_state)
        {
            case State.Rising:
                // One in each frame at most, as each takes a moment to make.
                if (Raid.Clock < _next) break;
                if (_pairs.Count < Order.Length)
                {
                    char on = Order[_pairs.Count];
                    var meant = on == 'W' ? On.Wall : on == 'C' ? On.Ceiling : On.Floor;
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    var pair = new Pair { Arms = new Arms(), Phase = Random.Range(0f, 6.28f), On = meant, Meant = meant };
                    _slowest = Mathf.Max(_slowest, (float)watch.Elapsed.TotalMilliseconds);
                    _pairs.Add(pair);
                    Rise(pair, _pairs.Count <= Turns.Length ? Turns[_pairs.Count - 1] : Random.Range(-180f, 180f));
                    _next = Raid.Clock + Mathf.Lerp(1.3f, 0.18f, _pairs.Count / 6f);
                    break;
                }
                Plugin.Logger.LogInfo($"Black hands: around you, {Up()}. {_pairs[0].Arms.Fingers} finger bones each, {_slowest:0} ms at most to make one.");
                Enter(State.Around);
                break;

            case State.Around:
                if (time < AroundTime && Raid.Clock < _until) break;
                Enter(State.Still);
                break;

            case State.Still:
                if (time < StillTime) break;
                Audio.Play("whoosh", Raid.Feet, 0.6f, 3f, 20f, 0.6f, 1f);
                if (Plugin.JumpScares.Value) Audio.Play("breath", Raid.Head + Raid.Behind(20f) * 0.8f, 0.8f, 1.5f, 15f, 0.8f, 1f);
                Director.Scare(0.04f);
                Sink(0.3f, "they are done");
                break;

            case State.Sinking:
                if (time < _sinkTime + 0.1f) break;
                Reset();
                return;
        }

        if (_state is State.Rising or State.Around && Raid.Clock >= _nextSound && _pairs.Count > 0)
        {
            var one = _pairs[Random.Range(0, _pairs.Count)];
            var from = one.At + one.Normal * 0.4f;
            // Joints, mostly.
            if (Random.value < 0.25f) Audio.Play("whisper", from, 0.35f, 1.5f, 15f, 0.75f, 1f);
            else Audio.Play("creak", from, 0.22f, 1.2f, 10f, 1.8f, 1f);
            _nextSound = Raid.Clock + Random.Range(0.6f, 1.6f);
        }

        float wild = _state is State.Still or State.Sinking ? 0f : 1f;
        foreach (var pair in _pairs) Move(pair, wild, time);
    }

    private void Move(Pair pair, float wild, float time)
    {
        float away = Level(pair.At - Raid.Feet);
        var (tooClose, tooFar) = pair.On switch { On.Floor => (0.5f, 3.4f), On.Wall => (0.6f, 4.6f), _ => (0.2f, 3.2f) };
        if (_state == State.Sinking) pair.Up = false;
        // The ring stays around the player: whoever walks off finds new ones there.
        else if (_state != State.Still && pair.Up && (away > tooFar || away < tooClose))
        {
            pair.Up = false;
            pair.On = pair.Meant;
        }
        else if (_state is State.Rising or State.Around && !pair.Up && pair.Height <= Low + 0.01f && Raid.Clock >= pair.Retry)
        {
            if (!Rise(pair, Random.Range(-180f, 180f))) pair.Retry = Raid.Clock + Random.Range(0.3f, 0.6f);
        }

        if (pair.Up)
        {
            // Slowly further and further out.
            float height = pair.Top + (_state == State.Around ? 0.1f * Mathf.Clamp01(time / AroundTime) : _state == State.Still ? 0.1f : 0f) + 0.02f * wild * Mathf.Sin(Raid.Clock * 2.3f + pair.Phase);
            pair.Height = Mathf.Lerp(pair.Height, height, 1f - Mathf.Exp(-2.6f * Raid.Dt));
        }
        else pair.Height = Mathf.MoveTowards(pair.Height, Low, Raid.Dt * 0.85f / (_state == State.Sinking ? _sinkTime : 0.45f));
        pair.Arms.Place(pair.At, pair.Forward, pair.Normal, pair.Height, Mathf.Clamp01((pair.Height - Low) / 0.42f), wild);
    }

    private bool Rise(Pair pair, float turn)
    {
        // Nothing of the kind around here.
        if (pair.On != On.Floor && pair.Failed >= 3 && _pairs.FindAll(other => other.On == On.Floor).Count < MostOnFloor) pair.On = On.Floor;
        var normal = Vector3.up;
        bool found = pair.On switch
        {
            On.Floor => FloorSpot(turn, _pairs.Count > Turns.Length ? 1.1f : 1.4f, _pairs.Count > Turns.Length ? 2.9f : 2.4f, out pair.At),
            On.Wall => WallSpot(out pair.At, out normal),
            _ => CeilingSpot(out pair.At, out normal),
        };
        if (found)
            foreach (var other in _pairs)
                if (other != pair && other.Up && (other.At - pair.At).sqrMagnitude < Apart * Apart) found = false;
        if (!found)
        {
            pair.Failed++;
            return false;
        }
        pair.Failed = 0;
        pair.Normal = normal;
        // They reach for the player, along the surface as well.
        var to = Raid.Feet + Vector3.up * 1.2f - pair.At;
        to -= normal * Vector3.Dot(to, normal);
        if (to.sqrMagnitude < 0.01f) to = Vector3.Cross(normal, Mathf.Abs(normal.y) < 0.9f ? Vector3.up : Vector3.right);
        pair.Forward = Quaternion.AngleAxis(Random.Range(-25f, 25f), normal) * to.normalized;
        pair.Top = Random.Range(0.2f, 0.33f);
        pair.Height = Low;
        pair.Up = true;
        if (Raid.Clock >= _nextWhoosh)
        {
            _nextWhoosh = Raid.Clock + 0.4f;
            Audio.Play("whoosh", pair.At, 0.25f, 1.5f, 15f, 0.55f, 1f);
        }
        return true;
    }

    /// <summary>Open floor about that way from where the player looks.</summary>
    private static bool FloorSpot(float turn, float nearest, float farthest, out Vector3 at)
    {
        for (int i = 0; i < 8; i++)
        {
            var over = Raid.Feet + Vector3.up + Raid.Direction(turn + Random.Range(-14f, 14f)) * Random.Range(nearest, farthest);
            if (!Raid.Blocked(Raid.Feet + Vector3.up, over) && Puddles.Floor(over, out at)) return true;
        }
        at = default;
        return false;
    }

    private static bool WallSpot(out Vector3 at, out Vector3 normal)
    {
        for (int i = 0; i < 8; i++)
        {
            var from = Raid.Feet + Vector3.up * Random.Range(0.45f, 2f);
            // Not through a low ceiling.
            if (Raid.Blocked(Raid.Feet + Vector3.up * 0.4f, from)) continue;
            if (Flat(from, Raid.Direction(Random.Range(-180f, 180f)), 4f, out at, out normal) && Mathf.Abs(normal.y) < 0.25f && Level(at - Raid.Feet) > 0.85f) return true;
        }
        at = normal = default;
        return false;
    }

    private static bool CeilingSpot(out Vector3 at, out Vector3 normal)
    {
        for (int i = 0; i < 8; i++)
        {
            var from = Raid.Head + Raid.Direction(Random.Range(-180f, 180f)) * Random.Range(0.45f, 2.4f);
            if (!Raid.Blocked(Raid.Head, from) && Flat(from, Vector3.up, 3.8f, out at, out normal) && normal.y < -0.85f) return true;
        }
        at = normal = default;
        return false;
    }

    /// <summary>A surface that way that is even for a hand's breadth around, and neither glass nor something that moves.</summary>
    private static bool Flat(Vector3 from, Vector3 way, float reach, out Vector3 at, out Vector3 normal)
    {
        at = normal = default;
        if (!Physics.Raycast(from, way, out var hit, reach, Raid.Solid, QueryTriggerInteraction.Ignore)) return false;
        if (!Gore.Bare(hit) || Raid.IsGlass(hit.collider)) return false;
        at = hit.point;
        normal = hit.normal;
        var side = Vector3.Cross(normal, Mathf.Abs(normal.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
        var other = Vector3.Cross(side, normal);
        foreach (var offset in new[] { side, -side, other, -other })
            if (!Physics.Raycast(at + offset * 0.22f + normal * 0.15f, -normal, 0.22f, Raid.Solid, QueryTriggerInteraction.Ignore)) return false;
        return true;
    }

    /// <summary>How many are out, for the log.</summary>
    private string Up()
    {
        int Of(On on) => _pairs.FindAll(pair => pair.Up && pair.On == on).Count;
        return $"{Of(On.Floor)} pairs on the floor, {Of(On.Wall)} on walls, {Of(On.Ceiling)} on the ceiling";
    }

    private static float Level(Vector3 way)
    {
        way.y = 0f;
        return way.magnitude;
    }

    private void Sink(float seconds, string why)
    {
        _sinkTime = seconds;
        Plugin.Logger.LogInfo($"Black hands: gone, {why}. {Up()}.");
        Enter(State.Sinking);
    }

    protected override void Reset()
    {
        _state = State.Off;
        foreach (var pair in _pairs) pair.Arms.Destroy();
        _pairs.Clear();
    }
}

/// <summary>Two raised arms in flat black. The rest of the body is folded into a point behind the surface they come out of.</summary>
internal sealed class Arms
{
    private sealed class Joint
    {
        internal Transform Bone;
        internal Quaternion Rest, Now = Quaternion.identity, Aim = Quaternion.identity;
        internal Vector3 Most;
        internal float Next;
    }

    private readonly BodyCopy _copy;
    private readonly Material _black;
    private readonly List<Renderer> _skins = new();
    private readonly Thermals.Look _heat;
    /// <summary>Where the rest of the body goes.</summary>
    private readonly Transform _fold;
    private readonly List<Joint> _joints = new();
    /// <summary>How high the palms are above the feet.</summary>
    private readonly float _reach;

    /// <summary>How many finger bones there are.</summary>
    internal int Fingers { get; }

    internal Arms()
    {
        _copy = BodyCopy.Make("ParanormalHands", false);
        try
        {
            var shader = Shader.Find("Sprites/Default");
            if (!shader) throw new InvalidOperationException("Shader Sprites/Default is missing.");
            _black = new Material(shader) { color = Color.clear };
            _heat = Thermals.Make(_skins);
            _fold = new GameObject("Fold").transform;
            _fold.SetParent(_copy.Root.transform, false);
            _fold.localScale = Vector3.zero;
            for (int i = 0; i < _copy.Sources.Count; i++)
                if (_copy.Sources[i].Part == EFT.EBodyModelPart.Body) Skin(_copy.Sources[i].Renderer, _copy.RealBones[i]);
            Thermals.Add(_heat);

            foreach (var (name, bone) in _copy.Bones)
            {
                if (name.Contains("Forearm") || name is "Base HumanLPalm" or "Base HumanRPalm") bone.localPosition *= 1.2f;
                if (!name.Contains("Digit")) continue;
                // Longer than they should be.
                bone.localPosition *= 1.15f;
                Fingers++;
            }
            float height = float.MaxValue;
            foreach (var (side, way) in new[] { ("L", -1f), ("R", 1f) })
            {
                Aim($"Base Human{side}Upperarm", $"Base Human{side}Forearm1", new(way * Random.Range(0.1f, 0.35f), 1f, Random.Range(0f, 0.2f)));
                Aim($"Base Human{side}Forearm1", $"Base Human{side}Palm", new(way * Random.Range(-0.1f, 0.15f), 1f, Random.Range(0.05f, 0.35f)));
                var palm = _copy.Bone($"Base Human{side}Palm") ?? throw new InvalidOperationException("The body has no hands.");
                height = Mathf.Min(height, palm.position.y);
                Add(_copy.Bone($"Base Human{side}Forearm1"), new(6f, 6f, 6f));
                Add(palm, new(26f, 26f, 26f));
            }
            foreach (var (name, bone) in _copy.Bones)
                if (name.Contains("Digit")) Add(bone, new(5f, 7f, 24f));
            _reach = height;
            var (left, right) = (_copy.Bone("Base HumanLUpperarm"), _copy.Bone("Base HumanRUpperarm"));
            _fold.position = (left.position + right.position) * 0.5f;
        }
        catch
        {
            Destroy();
            throw;
        }
    }

    private void Add(Transform bone, Vector3 most)
    {
        if (bone) _joints.Add(new Joint { Bone = bone, Rest = bone.localRotation, Most = most });
    }

    private void Aim(string name, string next, Vector3 way)
    {
        var bone = _copy.Bone(name);
        var end = _copy.Bone(next);
        if (bone && end) bone.rotation = Quaternion.FromToRotation(end.position - bone.position, way) * bone.rotation;
    }

    private static bool OfArm(string name) => name.Contains("Upperarm") || name.Contains("Forearm") || name.Contains("Palm") || name.Contains("Digit");

    private void Skin(SkinnedMeshRenderer source, Il2CppReferenceArray<Transform> real)
    {
        var bones = new Il2CppReferenceArray<Transform>(real.Length);
        for (int b = 0; b < real.Length; b++) bones[b] = real[b] && OfArm(real[b].name) ? _copy.Bones[real[b].name] : _fold;
        SkinnedMeshRenderer Skinned()
        {
            var holder = new GameObject(source.sharedMesh.name) { layer = source.gameObject.layer };
            holder.transform.SetParent(_copy.Root.transform, false);
            var made = holder.AddComponent<SkinnedMeshRenderer>();
            made.sharedMesh = source.sharedMesh;
            made.bones = bones;
            made.rootBone = _copy.Pelvis;
            made.updateWhenOffscreen = true;
            return made;
        }
        _heat?.Add(Skinned(), source.sharedMesh, source.gameObject.layer);
        var renderer = Skinned();
        _skins.Add(renderer);
        var materials = new Il2CppReferenceArray<Material>(Mathf.Max(1, source.sharedMesh.subMeshCount));
        for (int i = 0; i < materials.Length; i++) materials[i] = _black;
        renderer.sharedMaterials = materials;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    /// <summary>The palms so far out of the surface, so opaque, and twitching so much, each from 0 to 1.</summary>
    internal void Place(Vector3 at, Vector3 forward, Vector3 normal, float height, float cover, float wild)
    {
        if (!_copy.Root) return;
        var root = _copy.Root.transform;
        root.position = at + normal * (height - _reach);
        if (forward != Vector3.zero) root.rotation = Quaternion.LookRotation(forward, normal);
        _black.color = new Color(0f, 0f, 0f, cover);
        if (_heat != null) _heat.Warm = cover;
        if (wild <= 0f || cover <= 0f) return;
        // Every joint jerks to somewhere else many times a second, each in its own time.
        float follow = 1f - Mathf.Exp(-55f * Raid.Dt);
        foreach (var joint in _joints)
        {
            if (Raid.Clock >= joint.Next)
            {
                joint.Next = Raid.Clock + Random.Range(0.03f, 0.1f);
                var most = joint.Most * wild;
                joint.Aim = Quaternion.Euler(Random.Range(-most.x, most.x), Random.Range(-most.y, most.y), Random.Range(-most.z, most.z));
            }
            joint.Now = Quaternion.Slerp(joint.Now, joint.Aim, follow);
            joint.Bone.localRotation = joint.Rest * joint.Now;
        }
    }

    internal void Destroy()
    {
        Thermals.Remove(_heat);
        if (_copy?.Root) Object.Destroy(_copy.Root);
        if (_black) Object.Destroy(_black);
    }
}

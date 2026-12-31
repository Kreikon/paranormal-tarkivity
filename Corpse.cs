using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>
/// The player's own dead body, with everything they are wearing. It never moves while any of it is
/// on screen. Each time the player looks away it is closer, and less dead.
/// </summary>
internal sealed class WeepingCorpse : Haunt
{
    internal override bool ShowsFigure => true;
    private enum State { Off, Hunting, Caught, Fallen, Fading }

    internal override string Name => "Weeping corpse";
    protected override string About => "Your own dead body lies somewhere near. It never moves while you look at it, and is closer each time you look away. In the end it fades to black. It cannot hurt you.";
    protected override float MinDread => 0.45f;
    protected override float Weight => 0.9f;
    protected override float Cooldown => 600f;
    internal override float Relief => 0.12f;
    internal override bool Running => _state != State.Off;
    /// <summary>It is patient, so other things may happen until it is right behind the player.</summary>
    internal override bool Busy => _state == State.Hunting && _stage == Last;

    // Metres from the player's eyes, for each pose in Dummy.
    private static readonly (float Min, float Max)[] Near = { (8f, 16f), (7f, 11f), (5f, 7.5f), (3.2f, 4.8f), (2f, 3f), (1f, 1.35f) };
    private const int Last = 5, WithLights = 3;
    private const float Patience = 300f;
    /// <summary>Seconds to turn black, and then to dissolve.</summary>
    private const float Blacken = 1.4f, Dissolve = 1.8f;

    private static WeepingCorpse _live;

    private State _state;
    private Dummy _body;
    private int _stage, _misses;
    private bool _noticed, _hurry;
    private float _until, _onScreen, _placedAt, _seen, _retryAt, _nextBreath, _fadeStart;

    protected override bool TryStart(float power)
    {
        if (Raid.InFight)
        {
            Detail = "Not during a fight.";
            return false;
        }
        _body = Dummy.Make();
        _stage = _misses = 0;
        _hurry = false;
        if (!Put(0))
        {
            Reset();
            Detail = "No open floor out of your sight nearby.";
            return false;
        }
        _state = State.Hunting;
        _until = Raid.Clock + Patience;
        _live = this;
        if (Haunts.Allows<Blood>() && Gore.Problem() == null) Gore.Splatter(_body.Middle, Vector3.up, 6);
        Detail = $"Your body lies {_body.Where()}. Look at it, then look away.";
        return true;
    }

    /// <summary>The test key again: do not wait, move the next time the player looks away.</summary>
    internal override bool Poke()
    {
        if (_state == State.Off) return false;
        _hurry = true;
        Detail = _state == State.Hunting ? $"stage {_stage + 1} of {Last + 1}, {_body.Where()}. It moves as soon as you look away." : $"it has caught you, {_body.Where()}.";
        return true;
    }

    protected override void Run()
    {
        if (!_body.Alive)
        {
            Reset();
            return;
        }
        if (_state == State.Fading)
        {
            Fade();
            return;
        }
        if (!_body.OffScreen())
        {
            _onScreen = Raid.Clock;
            if (Raid.InFight) StartFade("a fight started");
            else if (Raid.Clock > _until) StartFade("its time is up");
            else if (_body.Watched()) Watch();
            return;
        }

        // Nothing below here happens while the player could see it.
        float unseen = Raid.Clock - _onScreen;
        if (Raid.InFight || Raid.Clock > _until)
        {
            Plugin.Logger.LogInfo($"Weeping corpse: gone, {(Raid.InFight ? "a fight started" : "its time is up")}.");
            Reset();
            return;
        }
        switch (_state)
        {
            case State.Hunting:
                Hunt(unseen);
                break;
            case State.Caught when unseen > 0.3f:
                Fall();
                break;
            case State.Fallen when unseen > 20f:
                Audio.Play("gone", _body.Middle, 0.35f, 2f, 25f);
                Plugin.Logger.LogInfo("Weeping corpse: gone.");
                Reset();
                break;
        }
    }

    /// <summary>The player is looking straight at it.</summary>
    private void Watch()
    {
        _seen += Raid.Dt;
        // Stared at for long enough at the end, standing or lying.
        if (_state == State.Caught && _seen > 2.5f || _state == State.Fallen && _seen > 0.8f)
        {
            StartFade("you looked at it");
            return;
        }
        if (_noticed || _seen < 0.08f || _state != State.Hunting) return;
        _noticed = true;
        Plugin.Logger.LogInfo($"Weeping corpse: seen in stage {_stage + 1}, {_body.Distance():0.#} m away.");
        if (_stage == Last)
        {
            _state = State.Caught;
            _seen = 0f;
            if (Plugin.JumpScares.Value) Audio.Play("visit", _body.Top, 0.9f, 3f, 40f, 1f, 3f);
            Director.Scare(0.1f);
        }
        else if (_stage >= WithLights)
        {
            if (Plugin.JumpScares.Value) Audio.Play("appear", _body.Top, 0.6f, 4f, 60f);
            Director.Scare(0.03f);
        }
    }

    private void Hunt(float unseen)
    {
        if (_stage == Last)
        {
            // Right behind the player, waiting for them to turn round.
            if (Raid.Clock >= _nextBreath)
            {
                Audio.Play("breath", _body.Top, 0.8f, 1.5f, 15f, 0.88f, 2f);
                _nextBreath = Raid.Clock + Random.Range(7f, 11f);
            }
            // They walked on without looking.
            if (_body.Distance() > 3f && Raid.Clock >= _retryAt && !Put(Last)) _retryAt = Raid.Clock + 0.5f;
            return;
        }

        // Once seen, the blink of an eye is enough. Unnoticed, it takes its time.
        float wait = _hurry || _seen > 0.25f ? 0.3f : _stage == 0 ? 30f : 7f;
        if (unseen < wait || Raid.Clock - _placedAt < wait || Raid.Clock < _retryAt) return;

        // Never found where it lay: be somewhere else.
        int next = _stage == 0 && _seen <= 0.25f && !_hurry ? 0 : _stage + 1;
        if (!Put(next))
        {
            _retryAt = Raid.Clock + 0.4f;
            // No room at this distance here, so try the next.
            if (++_misses % 8 == 0 && _stage < Last - 1) _stage++;
            return;
        }
        Plugin.Logger.LogInfo($"Weeping corpse: stage {_stage + 1} of {Last + 1}, {_body.Where()}.");
        if (_stage == 0) return;
        Audio.Play("step", _body.Feet, 0.45f, 2f, 30f, 0.85f);
        if (_stage == WithLights) Haunts.Also<Lights>(0.5f);
        if (_stage == Last) _nextBreath = Raid.Clock + 1.2f;
    }

    /// <summary>It turns black where it is, then the black dissolves.</summary>
    private void StartFade(string why)
    {
        _state = State.Fading;
        _fadeStart = Raid.Clock;
        Audio.Play("gone", _body.Middle, 0.45f, 2f, 25f, 0.8f);
        Plugin.Logger.LogInfo($"Weeping corpse: fading to black in stage {_stage + 1}, {why}.");
    }

    private void Fade()
    {
        float time = Raid.Clock - _fadeStart;
        if (time < Blacken + Dissolve)
        {
            _body.Darken(time < Blacken ? time / Blacken : 1f, time < Blacken ? 0f : (time - Blacken) / Dissolve);
            return;
        }
        Plugin.Logger.LogInfo("Weeping corpse: gone.");
        Reset();
    }

    /// <summary>Only a body again, where it stood.</summary>
    private void Fall()
    {
        _state = State.Fallen;
        _seen = 0f;
        _onScreen = Raid.Clock;
        var feet = _body.Feet;
        for (int i = 0; i < 12; i++)
        {
            _body.Place(feet, Random.Range(0f, 360f), 0);
            if (!_body.Fits() || !_body.OffScreen()) continue;
            Audio.Play("splat", feet, 0.6f, 2f, 30f);
            Plugin.Logger.LogInfo("Weeping corpse: it fell down.");
            return;
        }
        Plugin.Logger.LogInfo("Weeping corpse: gone, no room to fall.");
        Reset();
    }

    /// <summary>Tries to put it down in the pose and at the distance of a stage, all of it out of sight.</summary>
    private bool Put(int stage)
    {
        var eye = Raid.Camera.transform.position;
        bool placed = _body.Shown;
        var old = _body.Now;
        float current = placed ? _body.Distance() : float.MaxValue;
        var (min, max) = Near[stage];
        if (stage == Last && !Plugin.JumpScares.Value) (min, max) = (2.4f, 3f);
        // Always closer than it was, but no closer than its next step.
        if (stage > 0 && stage < Last) max = Mathf.Clamp(current * 0.85f, min, max);

        var bearing = placed ? _body.Feet - eye : Raid.Behind(100f);
        bearing.y = 0f;
        for (int i = 0; i < 40; i++)
        {
            var way = stage == Last ? Raid.Behind(35f)
                : i < 12 && bearing.sqrMagnitude > 0.01f ? Quaternion.AngleAxis(Random.Range(-20f, 20f), Vector3.up) * bearing.normalized
                : Raid.Direction(Random.Range(0f, 360f));
            var over = eye + way * Random.Range(min, max);
            if (Raid.Blocked(eye, over)) continue;
            if (!Physics.Raycast(over, Vector3.down, out var ground, 3.2f, Raid.Solid, QueryTriggerInteraction.Ignore)) continue;
            if (ground.normal.y < 0.97f || Mathf.Abs(ground.point.y - Raid.Feet.y) > 1.6f || Raid.BotWithin(ground.point, 4f)) continue;

            var to = eye - ground.point;
            float turn = stage == 0 ? Random.Range(0f, 360f) : Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
            _body.Place(ground.point, turn, stage);
            if (!_body.OffScreen() || !_body.Fits() || Raid.Blocked(eye, _body.Middle + Vector3.up * 0.25f)) continue;

            _body.Show();
            _stage = stage;
            _misses = 0;
            _seen = 0f;
            _noticed = _hurry = false;
            _placedAt = _onScreen = Raid.Clock;
            return true;
        }
        if (placed) _body.Place(old.Feet, old.Turn, old.Pose);
        return false;
    }

    /// <summary>Shooting it only makes it hurry, and at the end fade. True if the shot was meant for it.</summary>
    internal static bool HeardShot(Vector3 from, Vector3 way)
    {
        var live = _live;
        if (live == null || live._state == State.Off || !Raid.Ready || live._body is not { Alive: true }) return false;
        if ((from - Raid.Head).sqrMagnitude > 9f || way.sqrMagnitude < 0.0001f || !live._body.Hit(from, way.normalized)) return false;
        if (live._state is State.Caught or State.Fallen) live.StartFade("shot");
        if (live._state != State.Hunting) return true;
        if (!live._hurry) Plugin.Logger.LogInfo("Weeping corpse: shot.");
        live._hurry = true;
        return true;
    }

    protected override void Reset()
    {
        _state = State.Off;
        _live = null;
        _body?.Destroy();
        _body = null;
    }
}

/// <summary>
/// A lifeless copy of the player that can be put into one of a few poses. Nothing can touch it.
/// Either as they are, or as a tall black shape with long arms and pale eyes.
/// </summary>
internal sealed class Dummy
{
    // How far the surface is from the middle of a bone, to lay it on the floor and not into it.
    private static readonly (string Bone, float Thick)[] Solid =
    {
        ("Base HumanPelvis", 0.12f), ("Base HumanRibcage", 0.13f), ("Base HumanHead", 0.1f),
        ("Base HumanLPalm", 0.03f), ("Base HumanRPalm", 0.03f), ("Base HumanLForearm1", 0.05f), ("Base HumanRForearm1", 0.05f),
        ("Base HumanLCalf", 0.07f), ("Base HumanRCalf", 0.07f), ("Base HumanLFoot", 0.09f), ("Base HumanRFoot", 0.09f),
        ("Base HumanLToe", 0.03f), ("Base HumanRToe", 0.03f),
    };

    private BodyCopy _copy;
    private readonly List<(Transform Bone, Vector3 At, Quaternion Turn)> _upright = new();
    private readonly List<(Transform Bone, float Thick)> _solid = new();
    private readonly List<Renderer> _renderers = new(), _shade = new();
    private readonly List<Renderer> _eyes = new();
    private Material _black, _pale;
    private bool _dark;
    /// <summary>What thermal vision shows instead. None if nobody looks at it that way.</summary>
    private Thermals.Look _heat;
    private bool _cold;
    /// <summary>Only if it is made of other parts than the player.</summary>
    private string _name;
    /// <summary>Not seen itself, only the shadow it casts.</summary>
    private bool _shadow;
    private Quaternion _headLevel;
    private Transform _ribs;

    internal bool Shown;
    /// <summary>How many steps it has taken, for the walking pose.</summary>
    internal float Stride;
    /// <summary>For the leaning pose: how far, from 0 to 1, and to which side, 1 = its right.</summary>
    internal float Lean, Side = 1f;
    /// <summary>1 = its usual width. Less to fit behind something narrow.</summary>
    internal float Width = 1f;
    /// <summary>Of the whole figure, 1 = taller than anyone.</summary>
    internal float Size = 1f;
    internal (Vector3 Feet, float Turn, int Pose) Now;

    internal bool Alive => _copy != null && _copy.Root;
    internal Vector3 Feet => _copy.Root.transform.position;
    internal Vector3 Middle => _copy.Pelvis.position;
    internal Vector3 Top => _copy.Head.position;

    internal static Dummy Make(string name = "ParanormalCorpse", bool gear = true, bool dark = false, bool shadow = false, List<BodyPart> instead = null, bool cold = false)
    {
        var dummy = new Dummy { _copy = BodyCopy.Make(name, gear, instead), _name = instead == null ? null : name, _dark = dark, _shadow = shadow, _cold = cold || shadow };
        try
        {
            dummy.Dress();
            return dummy;
        }
        catch
        {
            dummy.Destroy();
            throw;
        }
    }

    private void Dress()
    {
        var root = _copy.Root.transform;
        int layer = _copy.Layer;
        var flat = Shader.Find("Sprites/Default");
        if (flat) _black = new Material(flat) { color = Color.clear };
        else if (_dark) throw new InvalidOperationException("Shader Sprites/Default is missing.");
        else Plugin.Logger.LogWarning("Weeping corpse: shader Sprites/Default is missing, so it cannot fade.");
        if (!_cold) _heat = Thermals.Make(_renderers, _shade, _eyes);
        for (int i = 0; i < _copy.Sources.Count; i++)
        {
            var source = _copy.Sources[i].Renderer;
            var real = _copy.RealBones[i];
            var bones = new Il2CppReferenceArray<Transform>(real.Length);
            for (int b = 0; b < real.Length; b++) bones[b] = real[b] ? _copy.Bones[real[b].name] : _copy.Pelvis;
            SkinnedMeshRenderer Skinned()
            {
                var holder = new GameObject(source.sharedMesh.name);
                holder.transform.SetParent(root, false);
                var renderer = holder.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh = source.sharedMesh;
                renderer.bones = bones;
                renderer.rootBone = _copy.Pelvis;
                renderer.updateWhenOffscreen = true;
                return renderer;
            }
            if (!_dark || _shadow) Keep(Skinned(), source, layer);
            if (_black && !_shadow) Shade(Skinned(), source.sharedMesh, layer);
            _heat?.Add(Skinned(), source.sharedMesh, layer);
        }

        int hung = 0;
        foreach (var source in _copy.Stiff)
        {
            var mesh = source.GetComponent<MeshFilter>();
            var bone = source.transform;
            while (bone && !_copy.Real.ContainsKey(bone.name)) bone = bone.parent;
            if (!mesh || !mesh.sharedMesh || !bone) continue;
            var place = bone.worldToLocalMatrix * source.transform.localToWorldMatrix;
            MeshRenderer Hung()
            {
                var holder = new GameObject(mesh.sharedMesh.name);
                holder.transform.SetParent(_copy.Bones[bone.name], false);
                holder.transform.localPosition = place.GetPosition();
                holder.transform.localRotation = place.rotation;
                holder.transform.localScale = place.lossyScale;
                holder.AddComponent<MeshFilter>().sharedMesh = mesh.sharedMesh;
                return holder.AddComponent<MeshRenderer>();
            }
            if (!_dark || _shadow) Keep(Hung(), source, layer);
            if (_black && !_shadow) Shade(Hung(), mesh.sharedMesh, layer);
            _heat?.Add(Hung(), mesh.sharedMesh, layer);
            hung++;
        }

        if (_dark) Stretch(layer);
        Thermals.Add(_heat);
        foreach (var bone in _copy.Bones.Values) _upright.Add((bone, bone.localPosition, bone.localRotation));
        _upright.Add((_copy.Space, _copy.Space.localPosition, _copy.Space.localRotation));
        foreach (var (name, thick) in Solid)
            if (_copy.Bone(name) is { } bone) _solid.Add((bone, thick));
        _headLevel = Quaternion.Inverse(root.rotation) * _copy.Head.rotation;
        _ribs = _copy.Bone("Base HumanRibcage") ?? _copy.Bone("Base HumanSpine3") ?? _copy.Pelvis;
        Plugin.Logger.LogInfo($"{_name ?? (_dark ? "Black figure" : "Weeping corpse")}: made of {_copy.Sources.Count} soft and {hung} stiff parts, {_copy.Bones.Count} bones, {_copy.Height:0.00} m, layer {layer}.");
    }

    /// <summary>Taller and thinner than anyone, with arms that are too long.</summary>
    private void Stretch(int layer)
    {
        var root = _copy.Root.transform;
        _pale = new Material(_black.shader) { color = new Color(0.8f, 0.86f, 0.82f, 1f) };
        foreach (float side in new[] { -0.032f, 0.032f })
        {
            var ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            var collider = ball.GetComponent<Collider>();
            if (collider) UnityEngine.Object.DestroyImmediate(collider);
            ball.layer = layer;
            ball.transform.position = _copy.Head.position + root.rotation * new Vector3(side, 0.08f, 0.115f);
            ball.transform.localScale = Vector3.one * 0.02f;
            ball.transform.SetParent(_copy.Head, true);
            var renderer = ball.GetComponent<Renderer>();
            // After the black, which would cover them.
            _pale.renderQueue = 3001;
            renderer.sharedMaterial = _pale;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.enabled = false;
            _eyes.Add(renderer);
        }
        _copy.Head.localPosition *= 1.2f;
        foreach (var (name, bone) in _copy.Bones)
            if (name.StartsWith("Base HumanLForearm") || name.StartsWith("Base HumanRForearm") || name is "Base HumanLPalm" or "Base HumanRPalm") bone.localPosition *= 1.22f;
        root.localScale = new Vector3(0.86f, 1.13f, 0.86f);
    }

    internal void Eyes(bool open)
    {
        _open = open;
        foreach (var eye in _eyes) eye.enabled = open && Shown;
    }
    private bool _open;

    private void Keep(Renderer renderer, Renderer source, int layer)
    {
        renderer.gameObject.layer = layer;
        renderer.sharedMaterials = source.sharedMaterials;
        if (_shadow) renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
        renderer.enabled = false;
        _renderers.Add(renderer);
    }

    /// <summary>The same shape once more in flat black, unseen until it fades.</summary>
    private void Shade(Renderer renderer, Mesh mesh, int layer)
    {
        renderer.gameObject.layer = layer;
        var materials = new Il2CppReferenceArray<Material>(Mathf.Max(1, mesh.subMeshCount));
        for (int i = 0; i < materials.Length; i++) materials[i] = _black;
        renderer.sharedMaterials = materials;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.enabled = false;
        _shade.Add(renderer);
    }

    /// <summary>Both from 0 to 1: how black it is, and then how much of the black is gone.</summary>
    internal void Darken(float black, float gone)
    {
        // It cools down as it fades. One that is always black is only ever as warm as it is visible.
        Warm(_dark ? gone > 0f ? 1f - gone : black : gone > 0f ? 0.5f - 0.5f * gone : 1f - 0.5f * black);
        if (!_black) return;
        _black.color = new Color(0f, 0f, 0f, gone > 0f ? 1f - gone : black);
        foreach (var renderer in _shade) renderer.enabled = true;
        // Once it is all black, only the black is left to dissolve.
        foreach (var renderer in _renderers) renderer.enabled = gone <= 0f;
    }

    /// <summary>Its flat shape in another colour than black. Only for a picture.</summary>
    internal void Paint(Color color)
    {
        if (!_black) return;
        _black.color = color;
        foreach (var renderer in _shade) renderer.enabled = true;
        foreach (var renderer in _renderers) renderer.enabled = false;
    }

    private void Warm(float warm)
    {
        if (_heat != null) _heat.Warm = warm;
    }

    internal void Show()
    {
        if (Shown) return;
        Shown = true;
        Warm(1f);
        foreach (var renderer in _renderers) renderer.enabled = true;
        if (_dark) Darken(1f, 0f);
        foreach (var eye in _eyes) eye.enabled = _open;
    }

    internal void Hide()
    {
        Shown = false;
        Warm(0f);
        foreach (var renderer in _renderers) renderer.enabled = false;
        foreach (var renderer in _shade) renderer.enabled = false;
        foreach (var eye in _eyes) eye.enabled = false;
    }

    /// <summary>Only the head, cocked to one side and bent down by so many metres per metre.</summary>
    internal void Nod(float roll, float down = 0.05f) => Look(new(0f, -down, 1f), Vector3.up, roll);

    /// <summary>The whole body, so that its face is at a point.</summary>
    internal void MoveHead(Vector3 at) => _copy.Root.transform.position += at - (_copy.Head.position + Vector3.up * 0.08f);

    internal void Destroy()
    {
        Thermals.Remove(_heat);
        _heat = null;
        if (Alive) UnityEngine.Object.Destroy(_copy.Root);
        if (_black) UnityEngine.Object.Destroy(_black);
        if (_pale) UnityEngine.Object.Destroy(_pale);
        _pale = null;
        _eyes.Clear();
        _copy = null;
        _black = null;
        _renderers.Clear();
        _shade.Clear();
        Shown = false;
    }

    // ---- What the player sees of it ----

    /// <summary>None of it is on screen or close to the edge. Walls do not count, as some can be seen through.</summary>
    internal bool OffScreen()
    {
        foreach (var (bone, _) in _solid)
            if (Raid.InView(bone.position)) return false;
        return true;
    }

    /// <summary>A random point on it, more often on the trunk.</summary>
    internal Vector3 Somewhere() => Vector3.Lerp(_solid[Random.Range(0, _solid.Count)].Bone.position, _ribs.position, Random.Range(0f, 0.75f));

    /// <summary>Level metres from the player.</summary>
    internal float Distance()
    {
        var to = Feet - Raid.Camera.transform.position;
        to.y = 0f;
        return to.magnitude;
    }

    internal string Where()
    {
        var to = Feet - Raid.Camera.transform.position;
        float up = Feet.y - Raid.Feet.y;
        to.y = 0f;
        float angle = Vector3.SignedAngle(Raid.Direction(0f), to, Vector3.up);
        string side = Mathf.Abs(angle) < 45f ? "in front of you" : Mathf.Abs(angle) > 135f ? "behind you" : angle < 0f ? "to your left" : "to your right";
        return $"{Distance():0.#} m away, {side}{(Mathf.Abs(up) > 1.5f ? $", {Mathf.Abs(up):0} m {(up > 0f ? "higher" : "lower")}" : "")}";
    }

    internal bool Watched()
    {
        var eye = Raid.Camera.transform.position;
        foreach (var point in new[] { Top, _ribs.position, Middle })
        {
            var at = Raid.Camera.WorldToViewportPoint(point);
            if (at.z > 0f && at.x is > 0f and < 1f && at.y is > 0f and < 1f && !Raid.Hidden(eye, point + Vector3.up * 0.1f)) return true;
        }
        return false;
    }

    /// <summary>The middle of the screen is on it or right next to it, from its head down to a point.</summary>
    internal bool Centred(Vector3 down)
    {
        var camera = Raid.Camera;
        if (camera.WorldToViewportPoint(Top).z <= 0.05f || camera.WorldToViewportPoint(down).z <= 0.05f) return false;
        // In heights of the screen, from its middle.
        Vector2 On(Vector3 point)
        {
            var at = camera.WorldToViewportPoint(point);
            return new((at.x - 0.5f) * camera.aspect, at.y - 0.5f);
        }
        Vector2 head = On(Top + Vector3.up * 0.12f), hips = On(down), along = hips - head;
        float part = along.sqrMagnitude > 0.000001f ? Mathf.Clamp01(-Vector2.Dot(head, along) / along.sqrMagnitude) : 0f;
        float width = 0.25f / (2f * Mathf.Max(1f, Distance()) * Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad));
        return (head + along * part).magnitude < 0.045f + width;
    }

    internal bool Hit(Vector3 from, Vector3 way)
    {
        foreach (var (bone, _) in _solid)
        {
            var to = bone.position - from;
            float along = Vector3.Dot(to, way);
            if (along > 0f && (to - way * along).sqrMagnitude < 0.25f * 0.25f && !Raid.Hidden(from, bone.position + Vector3.up * 0.05f)) return true;
        }
        return false;
    }

    /// <summary>No part is inside something, and there is floor under all of it.</summary>
    internal bool Fits()
    {
        foreach (var (bone, thick) in _solid)
        {
            var at = bone.position;
            if (Physics.CheckSphere(at + Vector3.up * (0.16f - Mathf.Min(thick, 0.1f)), 0.09f, Raid.Solid, QueryTriggerInteraction.Ignore)) return false;
            if (!Physics.Raycast(at + Vector3.up * 0.15f, Vector3.down, at.y - Feet.y + 0.35f, Raid.Solid, QueryTriggerInteraction.Ignore)) return false;
        }
        return true;
    }

    // ---- Poses ----

    internal void Place(Vector3 feet, float turn, int pose)
    {
        Now = (feet, turn, pose);
        var root = _copy.Root.transform;
        root.position = feet;
        root.rotation = Quaternion.Euler(0f, turn, 0f);
        if (_dark) root.localScale = new Vector3(0.86f * Width, 1.13f, 0.86f) * Size;
        foreach (var (bone, at, rotation) in _upright)
        {
            bone.localPosition = at;
            bone.localRotation = rotation;
        }

        // Directions are as seen from the body: x to its right, y up, z towards the player.
        switch (pose)
        {
            case 0: // On its back, the way it fell.
                Tilt(-90f);
                Arm("L", new(-0.9f, 0f, 0.35f), new(-0.45f, 0f, -0.9f));
                Arm("R", new(0.7f, 0f, 0.7f), new(0.35f, 0f, 0.95f));
                Leg("L", new(-0.25f, 0f, 1f), new(-0.1f, 0f, 1f));
                Leg("R", new(0.45f, 0.2f, 0.9f), new(-0.35f, -0.2f, 0.95f));
                Look(new(0.75f, 0.6f, 0.1f), Vector3.back, 0f);
                break;
            case 1: // The same, but it has lifted its head.
                Tilt(-90f);
                Bend("Base HumanSpine3", 14f);
                Bend("Base HumanNeck", 28f);
                Arm("L", new(-0.45f, 0f, 0.9f), new(-0.15f, 0f, 1f));
                Arm("R", new(0.45f, 0f, 0.9f), new(0.15f, 0f, 1f));
                Leg("L", new(-0.15f, 0f, 1f), new(-0.05f, 0f, 1f));
                Leg("R", new(0.15f, 0f, 1f), new(0.05f, 0f, 1f));
                Look(new(0f, 0.35f, 0.94f), Vector3.up, 12f);
                break;
            case 2: // Sitting up, arms hanging.
                Tilt(-8f);
                Slump(9f);
                Arm("L", new(-0.25f, -1f, 0.15f), new(-0.05f, -0.75f, 0.65f));
                Arm("R", new(0.25f, -1f, 0.05f), new(0.1f, -0.8f, 0.55f));
                Leg("L", new(-0.22f, 0f, 1f), new(-0.05f, -0.05f, 1f));
                Leg("R", new(0.3f, 0.65f, 0.75f), new(0f, -0.9f, 0.4f));
                Look(new(0f, 0.1f, 1f), Vector3.up, 24f);
                break;
            case 3: // Crawling, one arm stretched out.
                Tilt(74f);
                Slump(-9f);
                Arm("L", new(-0.2f, 0.12f, 1f), new(-0.02f, -0.12f, 1f));
                Arm("R", new(0.65f, -0.55f, 0.3f), new(-0.1f, -0.5f, 0.9f));
                Leg("L", new(-0.2f, -0.1f, -1f), new(-0.05f, 0f, -1f));
                Leg("R", new(0.75f, -0.1f, -0.35f), new(0.05f, 0f, -1f));
                Look(new(0f, 0.3f, 0.95f), Vector3.up, -28f);
                break;
            case 4: // On its feet, bent, reaching.
                Tilt(12f);
                Slump(9f);
                Arm("L", new(-0.35f, -0.45f, 0.85f), new(0.05f, 0.15f, 1f));
                Arm("R", new(0.45f, -0.75f, 0.5f), new(-0.05f, -0.15f, 1f));
                Leg("L", new(-0.12f, -1f, 0.35f), new(-0.02f, -1f, -0.3f));
                Leg("R", new(0.15f, -1f, -0.05f), new(0.05f, -1f, -0.4f));
                Look(new(0f, 0f, 1f), Vector3.up, 34f);
                break;
            case 6: // Standing, watching, arms hanging.
                Tilt(2f);
                Slump(2f);
                Arm("L", new(-0.13f, -1f, 0.03f), new(-0.03f, -1f, 0.1f));
                Arm("R", new(0.13f, -1f, 0.03f), new(0.03f, -1f, 0.1f));
                Leg("L", new(-0.05f, -1f, 0.02f), new(0f, -1f, -0.02f));
                Leg("R", new(0.05f, -1f, 0.02f), new(0f, -1f, -0.02f));
                Look(new(0f, -0.05f, 1f), Vector3.up, 4f);
                break;
            case 7: // One long arm raised at the player.
                Tilt(5f);
                Slump(4f);
                Arm("L", new(-0.15f, -1f, 0.05f), new(-0.03f, -1f, 0.15f));
                Arm("R", new(0.12f, -0.05f, 1f), new(-0.05f, 0.02f, 1f));
                Leg("L", new(-0.08f, -1f, 0.2f), new(0f, -1f, -0.15f));
                Leg("R", new(0.08f, -1f, -0.05f), new(0f, -1f, -0.15f));
                Look(new(0f, -0.05f, 1f), Vector3.up, 26f);
                break;
            case 8: // Staggering along, arms half raised. One step per whole number of Stride.
                float swing = Mathf.Sin(Stride * Mathf.PI), lift = Mathf.Cos(Stride * Mathf.PI);
                Tilt(9f + 3f * Mathf.Abs(swing));
                Slump(5f);
                Arm("L", new(-0.35f, -0.55f, 0.75f - 0.15f * swing), new(-0.05f, -0.05f, 1f));
                Arm("R", new(0.45f, -0.7f, 0.5f + 0.2f * swing), new(-0.05f, -0.35f, 1f));
                Leg("L", new(-0.07f, -1f, 0.42f * swing), new(0f, -1f, 0.25f * swing - 0.12f - 0.4f * Mathf.Max(0f, lift)));
                Leg("R", new(0.07f, -1f, -0.42f * swing), new(0f, -1f, -0.25f * swing - 0.12f - 0.4f * Mathf.Max(0f, -lift)));
                Look(new(0f, -0.05f, 1f), Vector3.up, 18f + 10f * swing);
                break;
            case 9: // Leaning over to one side, round something.
                Roll(_copy.Space, 13f);
                foreach (string part in new[] { "Base HumanSpine1", "Base HumanSpine2", "Base HumanSpine3" }) Roll(_copy.Bone(part), 9f);
                Arm("L", new(-0.13f, -1f, 0.03f), new(-0.03f, -1f, 0.1f));
                Arm("R", new(0.13f, -1f, 0.03f), new(0.03f, -1f, 0.1f));
                Leg("L", new(-0.07f, -1f, 0.02f), new(0f, -1f, -0.02f));
                Leg("R", new(0.07f, -1f, 0.02f), new(0f, -1f, -0.02f));
                Look(new(0f, -0.05f, 1f), Vector3.up, -Side * (6f + 30f * Lean));
                break;
            case 10: // On all fours, limbs spread like a spider's. Opposite limbs move together, one step per whole number of Stride.
                float reach = Mathf.Sin(Stride * Mathf.PI), raise = Mathf.Max(0f, Mathf.Cos(Stride * Mathf.PI)) * 0.35f, other = Mathf.Max(0f, -Mathf.Cos(Stride * Mathf.PI)) * 0.35f;
                // Shoulders lower than the hips, or the hands would not reach the ground.
                Tilt(104f);
                Slump(-7f);
                Arm("L", new(-0.85f, 0.35f + raise, 0.4f + 0.5f * reach), new(-0.2f, -1f + raise, 0.3f + 0.35f * reach));
                Arm("R", new(0.85f, 0.35f + other, 0.4f - 0.5f * reach), new(0.2f, -1f + other, 0.3f - 0.35f * reach));
                Leg("L", new(-0.9f, 0.4f + other, 0.05f - 0.5f * reach), new(-0.15f, -1f + other, -0.2f - 0.25f * reach));
                Leg("R", new(0.9f, 0.4f + raise, 0.05f + 0.5f * reach), new(0.15f, -1f + raise, -0.2f + 0.25f * reach));
                break;
            case 11: // Running. One step per whole number of Stride.
                float cycle = Mathf.Repeat(Stride * 0.5f, 1f), half = Mathf.Repeat(cycle + 0.5f, 1f);
                float hipL = Wave(RunHip, cycle), hipR = Wave(RunHip, half);
                Tilt(11f);
                Slump(3f);
                // The shoulders turn against the hips.
                Twist("Base HumanSpine3", (hipL - hipR) * 0.13f);
                RunLeg("L", -0.05f, hipL, Wave(RunKnee, cycle));
                RunLeg("R", 0.05f, hipR, Wave(RunKnee, half));
                RunArm("L", -0.2f, hipR);
                RunArm("R", 0.2f, hipL);
                Look(new(0f, -0.05f, 1f), Vector3.up, 0f);
                break;
            case 12: // Laid out straight, arms along the front. Only for a picture.
                Arm("L", new(-0.06f, -1f, 0.12f), new(0.28f, -1f, 0.2f));
                Arm("R", new(0.06f, -1f, 0.12f), new(-0.28f, -1f, 0.2f));
                Leg("L", new(0.03f, -1f, 0f), new(0f, -1f, 0f));
                Leg("R", new(-0.03f, -1f, 0f), new(0f, -1f, 0f));
                Look(new(0f, -0.08f, 1f), Vector3.up, 9f);
                break;
            case 13: // Hanging in the air, limp. The arms rise towards the player with Lean.
                Tilt(5f);
                Slump(4f);
                Arm("L", Vector3.Lerp(new(-0.16f, -1f, 0.02f), new(-0.32f, -0.12f, 1f), Lean), Vector3.Lerp(new(-0.02f, -1f, 0.14f), new(0.06f, 0.05f, 1f), Lean));
                Arm("R", Vector3.Lerp(new(0.16f, -1f, 0.02f), new(0.32f, -0.2f, 1f), Lean), Vector3.Lerp(new(0.02f, -1f, 0.1f), new(-0.06f, -0.08f, 1f), Lean));
                Leg("L", new(-0.03f, -1f, 0.1f), new(0f, -1f, -0.16f));
                Leg("R", new(0.03f, -1f, 0.02f), new(0f, -1f, -0.4f));
                // Toes pointing down.
                Aim("Base HumanLFoot", "Base HumanLToe", new(0f, -1f, 0.3f));
                Aim("Base HumanRFoot", "Base HumanRToe", new(0f, -1f, 0.1f));
                Look(new(0f, -0.25f, 1f), Vector3.up, 24f);
                break;
            case 14: // Standing with its face to a wall, head hanging, arms down.
                Tilt(3f);
                Slump(5f);
                Arm("L", new(-0.1f, -1f, 0.02f), new(0f, -1f, 0.08f));
                Arm("R", new(0.1f, -1f, 0.02f), new(0f, -1f, 0.08f));
                Leg("L", new(-0.02f, -1f, 0.02f), new(0f, -1f, -0.02f));
                Leg("R", new(0.02f, -1f, 0.02f), new(0f, -1f, -0.02f));
                Look(new(0f, -0.6f, 1f), Vector3.up, 3f);
                break;
            case 15: // As in a shop window: stiff, one hand at the hip, the other held out a little.
                Arm("L", new(-0.55f, -0.85f, -0.15f), new(0.75f, -0.45f, 0.4f));
                Arm("R", new(0.28f, -1f, 0.1f), new(0.12f, -0.55f, 0.85f));
                Leg("L", new(-0.05f, -1f, 0f), new(0f, -1f, 0f));
                Leg("R", new(0.13f, -1f, 0.16f), new(0.02f, -1f, -0.06f));
                Look(new(0f, 0f, 1f), Vector3.up, 0f);
                break;
            case 16: // As in a shop window: both forearms raised, as if to take something.
                Arm("L", new(-0.2f, -1f, 0.12f), new(-0.05f, 0.05f, 1f));
                Arm("R", new(0.2f, -1f, 0.05f), new(0.08f, 0.4f, 0.9f));
                Leg("L", new(-0.08f, -1f, 0.12f), new(0f, -1f, -0.04f));
                Leg("R", new(0.08f, -1f, -0.06f), new(0f, -1f, -0.04f));
                Look(new(0f, 0f, 1f), Vector3.up, 0f);
                break;
            default: // Standing over the player, hands on either side of their head.
                Tilt(5f);
                Slump(4f);
                Arm("L", new(-0.4f, 0f, 0.9f), new(0.12f, 0.2f, 1f));
                Arm("R", new(0.4f, 0f, 0.9f), new(-0.12f, 0.2f, 1f));
                Leg("L", new(-0.1f, -1f, 0.1f), new(-0.02f, -1f, -0.12f));
                Leg("R", new(0.1f, -1f, 0f), new(0.02f, -1f, -0.1f));
                Look(new(0f, -0.05f, 1f), Vector3.up, 20f);
                break;
        }

        // Down onto the floor, or up out of it.
        float lowest = float.MaxValue;
        foreach (var (bone, thick) in _solid) lowest = Mathf.Min(lowest, bone.position.y - thick * Size);
        _copy.Space.position += Vector3.up * (feet.y - lowest);
        // Between two steps a runner is in the air.
        if (pose == 11)
        {
            float air = Mathf.Clamp01((Mathf.Repeat(Stride, 1f) - 0.62f) / 0.38f);
            _copy.Space.position += Vector3.up * (0.075f * Size * Mathf.Sin(air * Mathf.PI));
        }
    }

    // A running leg over one cycle of two steps, in degrees: how far the thigh is forward, and how far the knee is bent.
    // It lands at 0, pushes off at about 0.31, and is then folded up and swung through.
    private static readonly (float At, float Angle)[] RunHip = { (0f, 27f), (0.15f, 6f), (0.31f, -24f), (0.45f, -14f), (0.6f, 14f), (0.76f, 41f), (0.9f, 38f) };
    private static readonly (float At, float Angle)[] RunKnee = { (0f, 16f), (0.15f, 34f), (0.31f, 14f), (0.45f, 68f), (0.6f, 98f), (0.76f, 72f), (0.9f, 28f) };

    /// <summary>A smooth line through the points, which starts over after 1.</summary>
    private static float Wave((float At, float Angle)[] points, float at)
    {
        int count = points.Length, i = count - 1;
        for (int k = 0; k < count - 1; k++)
            if (at < points[k + 1].At)
            {
                i = k;
                break;
            }
        float from = points[i].At, to = i + 1 < count ? points[i + 1].At : 1f, t = Mathf.Clamp01((at - from) / (to - from));
        float a = points[(i + count - 1) % count].Angle, b = points[i].Angle, c = points[(i + 1) % count].Angle, d = points[(i + 2) % count].Angle;
        return 0.5f * (2f * b + (c - a) * t + (2f * a - 5f * b + 4f * c - d) * t * t + (3f * b - a - 3f * c + d) * t * t * t);
    }

    private void RunLeg(string side, float out1, float hip, float knee)
    {
        float thigh = hip * Mathf.Deg2Rad, calf = (hip - knee) * Mathf.Deg2Rad;
        Leg(side, new(out1, -Mathf.Cos(thigh), Mathf.Sin(thigh)), new(0f, -Mathf.Cos(calf), Mathf.Sin(calf)));
    }

    /// <summary>Along with the leg of the other side, the elbow bent at about a right angle.</summary>
    private void RunArm(string side, float out1, float otherHip)
    {
        float upper = (otherHip * 0.95f - 14f) * Mathf.Deg2Rad, fore = upper + (88f + otherHip * 0.35f) * Mathf.Deg2Rad;
        Arm(side, new(out1, -Mathf.Cos(upper), Mathf.Sin(upper)), new(-out1 * 0.9f, -Mathf.Cos(fore), Mathf.Sin(fore)));
    }

    private void Twist(string name, float degrees)
    {
        var bone = _copy.Bone(name);
        if (bone) bone.rotation = Quaternion.AngleAxis(degrees, _copy.Root.transform.up) * bone.rotation;
    }

    // ---- For a picture ----

    internal int Layer => _copy.Layer;

    /// <summary>The space it takes up.</summary>
    internal Bounds Box()
    {
        var box = _renderers[0].bounds;
        foreach (var renderer in _renderers) box.Encapsulate(renderer.bounds);
        return box;
    }

    internal IEnumerable<Vector3> EyePoints()
    {
        var turn = _copy.Head.rotation * Quaternion.Inverse(_headLevel);
        foreach (float side in new[] { -0.032f, 0.032f }) yield return _copy.Head.position + turn * new Vector3(side, 0.08f, 0.115f);
    }

    /// <summary>The same textures with another shader, shining by themselves.</summary>
    internal void Repaint(Shader shader, List<Material> made)
    {
        foreach (var renderer in _renderers) renderer.sharedMaterials = Plain(renderer.sharedMaterials, shader, made);
    }

    internal static Il2CppReferenceArray<Material> Plain(Il2CppReferenceArray<Material> old, Shader shader, List<Material> made)
    {
        var materials = new Il2CppReferenceArray<Material>(old.Length);
        for (int i = 0; i < old.Length; i++)
        {
            var material = new Material(shader) { color = Color.black };
            if (material.HasProperty("_Emission")) material.SetColor("_Emission", new Color(0.5f, 0.5f, 0.5f, 1f));
            if (old[i] && old[i].HasProperty("_MainTex")) material.SetTexture("_MainTex", old[i].GetTexture("_MainTex"));
            materials[i] = material;
            made.Add(material);
        }
        return materials;
    }

    /// <summary>On all fours on any surface: a floor, a slope or a ceiling.</summary>
    internal void Cling(Vector3 at, Vector3 forward, Vector3 normal)
    {
        Place(at, 0f, 10);
        var level = forward - normal * Vector3.Dot(forward, normal);
        if (level.sqrMagnitude > 0.0001f) _copy.Root.transform.rotation = Quaternion.LookRotation(level, normal);
    }

    /// <summary>Turns only its head to a point, wherever the body faces.</summary>
    internal void Stare(Vector3 at, float roll)
    {
        var way = at - _copy.Head.position;
        if (way.sqrMagnitude > 0.0001f) _copy.Head.rotation = Quaternion.LookRotation(way, _copy.Root.transform.up) * Quaternion.Euler(0f, 0f, roll) * _headLevel;
    }

    /// <summary>A bigger or smaller head for its body.</summary>
    internal void Head(float size) => _copy.Head.localScale *= size;

    /// <summary>Over to its side, as far as it leans.</summary>
    private void Roll(Transform bone, float degrees)
    {
        if (!bone) return;
        var middle = _copy.Pelvis.position;
        bone.rotation = Quaternion.AngleAxis(-Side * degrees * Lean, _copy.Root.transform.forward) * bone.rotation;
        if (bone == _copy.Space) bone.position += middle - _copy.Pelvis.position;
    }

    /// <summary>Puts a hand somewhere, or as near to it as the arm reaches, with the elbow hanging.</summary>
    internal void Grab(string side, Vector3 at)
    {
        var upper = _copy.Bone($"Base Human{side}Upperarm");
        var fore = _copy.Bone($"Base Human{side}Forearm1");
        var palm = _copy.Bone($"Base Human{side}Palm");
        if (!upper || !fore || !palm) return;
        float a = Vector3.Distance(upper.position, fore.position), b = Vector3.Distance(fore.position, palm.position);
        var to = at - upper.position;
        float far = Mathf.Clamp(to.magnitude, Mathf.Abs(a - b) + 0.01f, a + b - 0.005f);
        var line = to.normalized;
        var hang = Vector3.down - line * Vector3.Dot(Vector3.down, line);
        hang = hang.sqrMagnitude > 0.001f ? hang.normalized : _copy.Root.transform.forward;
        float along = (a * a - b * b + far * far) / (2f * far);
        var elbow = upper.position + line * along + hang * Mathf.Sqrt(Mathf.Max(0f, a * a - along * along));
        upper.rotation = Quaternion.FromToRotation(fore.position - upper.position, elbow - upper.position) * upper.rotation;
        fore.rotation = Quaternion.FromToRotation(palm.position - fore.position, at - fore.position) * fore.rotation;
    }

    /// <summary>The whole body, forwards for more than 0.</summary>
    private void Tilt(float degrees)
    {
        var middle = _copy.Pelvis.position;
        _copy.Space.rotation = Quaternion.AngleAxis(degrees, _copy.Root.transform.right) * _copy.Space.rotation;
        _copy.Space.position += middle - _copy.Pelvis.position;
    }

    private void Bend(string name, float degrees)
    {
        var bone = _copy.Bone(name);
        if (bone) bone.rotation = Quaternion.AngleAxis(degrees, _copy.Root.transform.right) * bone.rotation;
    }

    private void Slump(float degrees)
    {
        Bend("Base HumanSpine1", degrees);
        Bend("Base HumanSpine2", degrees);
        Bend("Base HumanSpine3", degrees);
    }

    private void Arm(string side, Vector3 upper, Vector3 fore)
    {
        Aim($"Base Human{side}Upperarm", $"Base Human{side}Forearm1", upper);
        Aim($"Base Human{side}Forearm1", $"Base Human{side}Palm", fore);
    }

    private void Leg(string side, Vector3 thigh, Vector3 calf)
    {
        Aim($"Base Human{side}Thigh1", $"Base Human{side}Calf", thigh);
        Aim($"Base Human{side}Calf", $"Base Human{side}Foot", calf);
    }

    /// <summary>Turns a bone so that the next one lies in a direction.</summary>
    private void Aim(string name, string next, Vector3 way)
    {
        var bone = _copy.Bone(name);
        var end = _copy.Bone(next);
        if (bone && end) bone.rotation = Quaternion.FromToRotation(end.position - bone.position, _copy.Root.transform.TransformDirection(way)) * bone.rotation;
    }

    private void Look(Vector3 way, Vector3 up, float roll)
    {
        var facing = Quaternion.LookRotation(way, up) * Quaternion.Euler(0f, 0f, roll);
        _copy.Head.rotation = _copy.Root.transform.rotation * facing * _headLevel;
    }
}

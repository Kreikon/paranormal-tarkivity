using System;
using System.Collections.Generic;
using EFT.Interactive;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>
/// The dark closes in around the player, and no light helps.
/// </summary>
internal sealed class BlackFog : Haunt
{
    internal override string Name => "Black fog";
    protected override string About => "A black fog closes in around you that no light gets through, then draws back. It goes away at once if someone shoots near you, you are hurt or someone comes near. Your own shots do not drive it off.";
    protected override float MinDread => 0.4f;
    protected override float Weight => 0.8f;
    protected override float Cooldown => 480f;
    internal override float Relief => 0.1f;
    internal override bool Running => _state != State.Off;

    private enum State { Off, Closing, Closed, Leaving }

    private const float CloseTime = 14f, OpenScale = 45f;

    private State _state;
    private Murk _murk;
    private float _near, _amount, _leaveTime, _until, _nextSound;

    protected override bool TryStart(float power)
    {
        if (Raid.Attacked)
        {
            Detail = "Not during a fight.";
            return false;
        }
        // It hides whoever is out there, so only when nobody is.
        if (Raid.NearestBot < 25f)
        {
            Detail = $"Someone is only {Raid.NearestBot:0} m away.";
            return false;
        }
        _murk = new Murk();
        _near = Mathf.Lerp(8f, 5f, power);
        _amount = 0f;
        _state = State.Closing;
        _until = Raid.Clock + CloseTime + Random.Range(18f, 30f);
        _nextSound = Raid.Clock + CloseTime * 0.6f;
        Audio.Play("gone", Raid.Head + Raid.Behind(60f) * 8f, 0.5f, 4f, 50f, 0.6f);
        Detail = $"It closes in to {_near:0.#} m within {CloseTime:0} seconds.";
        Follow();
        return true;
    }

    protected override void Run()
    {
        if (!_murk.Alive)
        {
            Reset();
            return;
        }
        if (_state != State.Leaving)
        {
            if (Raid.Attacked) Leave(1f, "someone shot near you or you were hurt");
            else if (Raid.NearestBot < 14f) Leave(2f, "someone is near");
            else if (Raid.Leaving) Leave(2f, "you are at an extract");
            else if (Raid.Clock > _until) Leave(7f, "its time is up");
        }
        switch (_state)
        {
            case State.Closing:
                _amount = Mathf.Min(1f, _amount + Raid.Dt / CloseTime);
                if (_amount >= 1f) _state = State.Closed;
                break;
            case State.Leaving:
                _amount -= Raid.Dt / _leaveTime;
                if (_amount <= 0f)
                {
                    Reset();
                    return;
                }
                break;
        }
        if (_state != State.Leaving && Raid.Clock >= _nextSound)
        {
            // Something is in there.
            var at = Raid.Head + Raid.Direction(Random.Range(70f, 290f)) * (_near + 1.5f);
            Audio.Play(Random.value < 0.5f ? "whisper" : "breath", at, 0.5f, 2f, 25f, 0.85f);
            _nextSound = Raid.Clock + Random.Range(7f, 12f);
        }
        Follow();
    }

    private void Leave(float seconds, string why)
    {
        _state = State.Leaving;
        _leaveTime = seconds;
        Plugin.Logger.LogInfo($"Black fog: drawing back, {why}.");
    }

    private void Follow()
    {
        float shown = Mathf.SmoothStep(0f, 1f, _amount);
        _murk.Place(Mathf.Lerp(OpenScale, _near, shown), Mathf.Clamp01(_amount * 3f));
    }

    protected override void Reset()
    {
        _state = State.Off;
        _murk?.Destroy();
        _murk = null;
    }
}

/// <summary>
/// Darkness that grows with distance: many thin black shells around the camera, one inside the
/// other. The further away something is, the more of them lie in front of it.
/// </summary>
internal sealed class Murk
{
    private const int Shells = 48, Around = 24, Rows = 14;
    /// <summary>The outermost shell is this many times as far away as the first.</summary>
    private const float Depth = 5f;
    /// <summary>What each shell takes away of the light behind it.</summary>
    private const float Thickness = 0.09f;

    private GameObject _object;
    private MeshRenderer _renderer;
    private Mesh _mesh;
    private Material _material;

    internal Murk()
    {
        var shader = Shader.Find("Sprites/Default");
        if (!shader) throw new InvalidOperationException("Shader Sprites/Default is missing.");
        _material = new Material(shader) { color = Color.clear, renderQueue = 3900 };
        _mesh = Build();
        _object = new GameObject("ParanormalFog");
        _object.AddComponent<MeshFilter>().sharedMesh = _mesh;
        _renderer = _object.AddComponent<MeshRenderer>();
        _renderer.sharedMaterial = _material;
        _renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _renderer.receiveShadows = false;
    }

    /// <summary>What it looks like far away.</summary>
    internal Color Tint = Color.black;

    internal bool Alive => _object;

    internal bool Visible { set => _renderer.enabled = value; }

    /// <summary>Around the camera. It begins <paramref name="near"/> metres away, and is as thick as it gets at 1.</summary>
    internal void Place(float near, float thick)
    {
        var place = _object.transform;
        place.position = Raid.Camera.transform.position;
        // Its edge is uneven, so turning makes it drift.
        place.rotation = Quaternion.Euler(0f, Raid.Clock * 5f, 0f);
        place.localScale = Vector3.one * (near * (1f + 0.05f * Mathf.Sin(Raid.Clock * 0.9f)));
        _material.color = new Color(Tint.r, Tint.g, Tint.b, Thickness * thick);
    }

    private static Mesh Build()
    {
        int ring = Around + 1, each = ring * (Rows + 1);
        var points = new Il2CppStructArray<Vector3>(Shells * each);
        var triangles = new Il2CppStructArray<int>(Shells * Around * Rows * 6);
        int t = 0;
        for (int s = 0; s < Shells; s++)
        {
            float radius = Mathf.Pow(Depth, s / (Shells - 1f));
            for (int r = 0; r <= Rows; r++)
            {
                float tilt = Mathf.PI * r / Rows;
                for (int a = 0; a <= Around; a++)
                {
                    float turn = 2f * Mathf.PI * (a % Around) / Around;
                    var way = new Vector3(Mathf.Sin(tilt) * Mathf.Cos(turn), Mathf.Cos(tilt), Mathf.Sin(tilt) * Mathf.Sin(turn));
                    // The same for every shell, so that they never cross.
                    float uneven = 1f + 0.12f * Mathf.Sin(3f * turn + 1.3f) * Mathf.Sin(tilt) + 0.07f * Mathf.Sin(5f * turn + 4f * tilt) * Mathf.Sin(tilt);
                    points[s * each + r * ring + a] = way * (radius * uneven);
                }
            }
            for (int r = 0; r < Rows; r++)
            for (int a = 0; a < Around; a++)
            {
                int i = s * each + r * ring + a;
                triangles[t++] = i;
                triangles[t++] = i + ring;
                triangles[t++] = i + 1;
                triangles[t++] = i + 1;
                triangles[t++] = i + ring;
                triangles[t++] = i + ring + 1;
            }
        }
        var mesh = new Mesh { name = "ParanormalFog" };
        mesh.vertices = points;
        mesh.triangles = triangles;
        mesh.bounds = new Bounds(Vector3.zero, Vector3.one * Depth * 2.5f);
        return mesh;
    }

    internal void Destroy()
    {
        if (_object) UnityEngine.Object.Destroy(_object);
        if (_mesh) UnityEngine.Object.Destroy(_mesh);
        if (_material) UnityEngine.Object.Destroy(_material);
    }
}

/// <summary>The player's flashlight flickers and goes out for a few seconds.</summary>
internal sealed class DeadLight : Haunt
{
    internal override string Name => "Flashlight";
    protected override string About => "Your flashlight flickers, goes out for a few seconds and comes back. It comes back at once if a fight starts.";
    protected override float MinDread => 0.2f;
    protected override float Weight => 1.2f;
    protected override float Cooldown => 200f;
    internal override float Relief => 0.05f;
    internal override bool Running => _until > 0f;

    private readonly List<Light> _lights = new();
    private readonly List<Renderer> _beams = new();
    private float _darkAt, _backAt, _until, _next;
    private bool _on, _dark, _breath, _checked;

    protected override bool TryStart(float power)
    {
        if (Raid.InFight || Raid.NearestBot < 15f)
        {
            Detail = Raid.InFight ? "Not during a fight." : $"Someone is only {Raid.NearestBot:0} m away.";
            return false;
        }
        FindLights(_lights, _beams, true);
        if (_lights.Count == 0)
        {
            Detail = "Your flashlight is not on.";
            return false;
        }
        _on = true;
        _dark = _checked = false;
        _breath = power > 0.5f && Plugin.JumpScares.Value;
        _next = Raid.Clock;
        _darkAt = Raid.Clock + Random.Range(1.1f, 1.9f);
        _backAt = _darkAt + Mathf.Lerp(2.5f, 5.5f, power);
        _until = _backAt + 0.7f;
        Detail = $"{_lights.Count} lights, dark for {_backAt - _darkAt:0.#} seconds.";
        return true;
    }

    /// <summary>
    /// Searching the player's own object found no lit weapon light, so this goes by distance: nobody else
    /// is near, which makes every lit device within reach the player's.
    /// </summary>
    internal static void FindLights(List<Light> lights, List<Renderer> beams, bool explain)
    {
        const float reach = 2.5f;
        var eye = Raid.Camera.transform.position;
        bool Near(Vector3 at) => (at - Raid.Head).sqrMagnitude < reach * reach || (at - eye).sqrMagnitude < reach * reach;

        var seen = new List<string>();
        foreach (var found in UnityEngine.Object.FindObjectsByType(Il2CppType.Of<TacticalComboVisualController>(), FindObjectsInactive.Exclude))
        {
            var device = found.TryCast<TacticalComboVisualController>();
            if (!device || !Near(device.transform.position)) continue;
            int before = lights.Count;
            foreach (var light in device.GetComponentsInChildren<Light>())
            {
                seen.Add($"{device.name}/{light.name} {(light.enabled ? "on" : "off")} {light.intensity:0.##}");
                if (light.enabled && light.intensity > 0f) lights.Add(light);
            }
            if (lights.Count == before)
            {
                seen.Add($"{device.name} without light");
                continue;
            }
            foreach (var renderer in device.GetComponentsInChildren<Renderer>())
                if (renderer && renderer.enabled && renderer.name.Contains("beam", StringComparison.OrdinalIgnoreCase)) beams.Add(renderer);
        }
        if (lights.Count > 0) return;

        // Another mod may have put the beam somewhere else. Lamps do not hang this close to the eyes.
        foreach (var found in UnityEngine.Object.FindObjectsByType(Il2CppType.Of<Light>(), FindObjectsInactive.Exclude))
        {
            var light = found.TryCast<Light>();
            if (!light || !Near(light.transform.position)) continue;
            seen.Add($"{light.name} {light.type} {(light.enabled ? "on" : "off")} {light.intensity:0.##}");
            if (light.type == LightType.Spot && light.enabled && light.intensity > 0f && (light.transform.position - eye).sqrMagnitude < 1.3f * 1.3f) lights.Add(light);
        }
        if (explain && lights.Count == 0) Plugin.Logger.LogInfo($"Flashlight: nothing lit within reach. Found: {(seen.Count > 0 ? string.Join("; ", seen) : "no lights at all")}.");
    }

    protected override void Run()
    {
        if (Raid.InFight || Raid.Clock >= _until)
        {
            Click(0.5f);
            Reset();
            return;
        }
        if (Raid.Clock >= _darkAt && Raid.Clock < _backAt)
        {
            if (!_dark)
            {
                _dark = true;
                Click(0.7f);
            }
            // The game may have switched them on again.
            if (!_checked && Raid.Clock > _darkAt + 0.5f)
            {
                _checked = true;
                int lit = _lights.FindAll(light => light && light.isActiveAndEnabled).Count;
                Plugin.Logger.LogInfo($"Flashlight: {(lit == 0 ? "stays dark" : $"{lit} lights were switched on again by something else")}.");
            }
            Set(false);
            if (_breath && Raid.Clock > (_darkAt + _backAt) * 0.5f)
            {
                _breath = false;
                Audio.Play("breath", Raid.Head + Raid.Behind(25f) * 0.9f, 0.8f, 1.5f, 15f, 0.9f);
            }
            return;
        }
        if (Raid.Clock < _next) return;
        _next = Raid.Clock + Random.Range(0.04f, 0.17f);
        Set(!_on);
        if (Random.value < 0.35f) Click(0.35f);
    }

    private static void Click(float volume) => Audio.Play("flick", Raid.Head + Raid.Direction(20f) * 0.6f, volume, 1f, 12f);

    private void Set(bool on)
    {
        _on = on;
        foreach (var light in _lights)
            if (light && light.enabled != on) light.enabled = on;
        foreach (var beam in _beams)
            if (beam && beam.enabled != on) beam.enabled = on;
    }

    protected override void Reset()
    {
        Set(true);
        _lights.Clear();
        _beams.Clear();
        _until = 0f;
    }
}

/// <summary>A radio nobody carries, with someone on it who knows the player's name.</summary>
internal sealed class DeadRadio : Haunt
{
    internal override string Name => "Radio";
    protected override string About => "A radio crackles near you, or on a dead body, and someone speaks. It goes silent when you come close.";
    protected override float MinDread => 0.2f;
    protected override float Cooldown => 280f;
    internal override float Relief => 0.05f;
    internal override bool Running => _step >= 0;

    private static readonly string[][] Talks =
    {
        new[] { "...anyone still alive in there?", "...negative. {0} died an hour ago." },
        new[] { "...{0}, do not answer this.", "...it can hear you." },
        new[] { "...we found your body, {0}.", "...so who is still walking?" },
        new[] { "...stop looking for the way out.", "...there never was one." },
        new[] { "...I can see you, {0}.", "...no. Behind you." },
    };

    private const float Length = 3.6f, Pause = 1.3f, Fade = 0.3f;

    private int _step = -1, _last = -1, _spoken;
    private string[] _lines;
    private Vector3 _at;
    private AudioSource _static;
    private float _start;

    protected override bool TryStart(float power)
    {
        if (Raid.InFight)
        {
            Detail = "Not during a fight.";
            return false;
        }
        bool body = Raid.NearestCorpse(14f, out _at);
        if (body) _at += Vector3.up * 0.2f;
        else if (!Hidden(out _at))
        {
            Detail = "No room for it near you.";
            return false;
        }
        _static = Audio.Loop("static", _at, 0.4f, 1.5f, 30f, 1f);
        int pick = Random.Range(0, Talks.Length);
        if (pick == _last) pick = (pick + 1) % Talks.Length;
        _last = pick;
        _lines = Array.ConvertAll(Talks[pick], line => "[radio] " + string.Format(line, Raid.Player.Profile.Nickname));
        _step = _spoken = 0;
        _start = Raid.Clock + 1.6f;
        Detail = $"{(body ? "On a dead body" : "Out of sight")}, {Vector3.Distance(_at, Raid.Head):0.#} m away. \"{Talks[pick][0]}\"";
        return true;
    }

    private static bool Hidden(out Vector3 at)
    {
        for (int i = 0; i < 16; i++)
        {
            var way = Raid.Direction(Random.Range(60f, 300f));
            float room = Physics.Raycast(Raid.Head, way, out var hit, 9f, Raid.Solid, QueryTriggerInteraction.Ignore) ? hit.distance - 0.3f : 9f;
            at = Raid.Head + way * room - Vector3.up * 1.1f;
            if (room > 3.5f) return true;
        }
        at = default;
        return false;
    }

    protected override void Run()
    {
        if (Raid.InFight || (_at - Raid.Head).sqrMagnitude < 2.2f * 2.2f)
        {
            Audio.Play("flick", _at, 0.5f, 1.5f, 15f);
            Plugin.Logger.LogInfo($"Radio: silent, {(Raid.InFight ? "a fight started" : "you came close")}.");
            Reset();
            return;
        }
        float time = Raid.Clock - _start;
        if (time < 0f) return;
        if (time > Length + Pause)
        {
            _start = Raid.Clock;
            if (++_step >= _lines.Length)
            {
                Audio.Play("glitch", _at, 0.4f, 1.5f, 25f);
                Reset();
            }
            return;
        }
        if (_spoken <= _step)
        {
            _spoken = _step + 1;
            Audio.Play("whisper", _at, 0.45f, 1.5f, 25f, 0.8f, 1f);
        }
        Overlay.Subtitle(time < Length ? _lines[_step] : null, Mathf.Clamp01(Mathf.Min(time, Length - time) / Fade));
    }

    protected override void Reset()
    {
        if (_step >= 0) Overlay.Subtitle(null, 0f);
        _step = -1;
        if (_static) Audio.FadeOut(_static);
        _static = null;
    }
}

/// <summary>
/// A dead body has turned its head towards the player each time they look back at it. The bodies
/// that belong to the map are one solid piece, so those are gone at the next look, and later back.
/// </summary>
internal sealed class DeadBodies : Haunt
{
    internal override string Name => "Dead bodies";
    protected override string About => "A dead body near you has turned its head to look at you each time you look back at it. Bodies that are part of the map vanish and come back instead. They can still be looted as usual.";
    protected override float MinDread => 0.3f;
    protected override float Weight => 1.3f;
    protected override float Cooldown => 240f;
    internal override float Relief => 0.05f;
    internal override bool Running => _head || _prop.Count > 0;
    internal override bool Busy => false;

    private const float Range = 18f, Furthest = 75f;

    internal sealed class Body
    {
        internal Transform Head, Neck;
        internal Vector3 At;
        internal List<Renderer> Prop;
        internal float Distance;
    }

    /// <summary>How the head bone is turned on somebody upright who faces along z.</summary>
    private static Quaternion? _level;
    internal static Quaternion Upright => _level ??= Level();

    private Transform _head, _neck;
    private Quaternion _headWas, _neckWas, _headNow;
    private int _turns;
    private bool _seen, _breathed;
    private float _onScreen, _turnedAt, _until;

    private readonly List<Renderer> _prop = new();
    private Vector3 _propAt;
    private bool _gone;

    protected override bool TryStart(float power)
    {
        var bodies = new List<Body>();
        string found = FindReal(bodies, out int settling) + ", " + FindProps(bodies);
        if (bodies.Count == 0)
        {
            Detail = settling > 0 ? "The body near you is still settling. Try again in a moment." : $"No dead body within {Range:0} m.";
            Plugin.Logger.LogInfo($"Dead bodies: none in reach. {found}.");
            return false;
        }
        bodies.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        var body = bodies[0];
        _seen = _breathed = _gone = false;
        _turns = 0;
        _turnedAt = _onScreen = Raid.Clock;
        _until = Raid.Clock + 120f;
        if (body.Prop != null)
        {
            _prop.AddRange(body.Prop);
            _propAt = body.At;
            Detail = $"One of the map's, {body.Distance:0.#} m away. Look at it, then look away.";
        }
        else
        {
            _level ??= Level();
            _head = body.Head;
            _neck = body.Neck;
            _headWas = _head.rotation;
            _neckWas = _neck ? _neck.rotation : default;
            Detail = $"One {body.Distance:0.#} m away. It turns its head whenever you look away.";
        }
        if (Raid.InFight) Detail += " It waits until 20 seconds after the last shot near you.";
        Plugin.Logger.LogInfo($"Dead bodies: {found}.");
        return true;
    }

    // ---- Finding one ----

    /// <summary>Everyone who died in this raid, or lay here from the start.</summary>
    internal static string FindReal(List<Body> bodies, out int settling)
    {
        var known = new HashSet<IntPtr>();
        int corpses = 0, falling = 0, skins = 0;
        float nearest = float.MaxValue;

        void Add(Transform head, Transform neck)
        {
            if (!head || !known.Add(head.Pointer)) return;
            float distance = Vector3.Distance(head.position, Raid.Head);
            nearest = Mathf.Min(nearest, distance);
            if (distance <= Range) bodies.Add(new Body { Head = head, Neck = neck, At = head.position, Distance = distance });
        }

        foreach (var item in UnityEngine.Object.FindObjectsByType(Il2CppType.Of<Corpse>(), FindObjectsInactive.Include))
        {
            var corpse = item.TryCast<Corpse>();
            if (!corpse) continue;
            corpses++;
            Transform head = null, neck = null;
            Search(corpse.transform, ref head, ref neck);
            if (!head && corpse.PlayerBody) Search(corpse.PlayerBody.transform, ref head, ref neck);
            // Still falling: the ragdoll would undo it.
            if (head && corpse.Ragdoll is { _isPhysicsDone: false })
            {
                if (Vector3.Distance(head.position, Raid.Head) <= Range) falling++;
                known.Add(head.Pointer);
                continue;
            }
            Add(head, neck);
        }

        // Whatever else has a head and does not belong to anyone alive.
        var alive = Raid.World.AllAlivePlayersList;
        foreach (var item in UnityEngine.Object.FindObjectsByType(Il2CppType.Of<SkinnedMeshRenderer>(), FindObjectsInactive.Exclude))
        {
            var skin = item.TryCast<SkinnedMeshRenderer>();
            if (!skin || (skin.bounds.center - Raid.Head).sqrMagnitude > (Range + 3f) * (Range + 3f)) continue;
            var bones = skin.bones;
            Transform head = null, neck = null;
            for (int i = 0; bones != null && i < bones.Length; i++) Check(bones[i], ref head, ref neck);
            if (!head || known.Contains(head.Pointer) || head.root.name.StartsWith("Paranormal")) continue;
            skins++;
            bool living = head.IsChildOf(Raid.Player.transform) || Raid.Player.PlayerBody && head.IsChildOf(Raid.Player.PlayerBody.transform);
            for (int i = 0; !living && alive != null && i < alive.Count; i++)
                living = alive[i] != null && (head.IsChildOf(alive[i].transform) || alive[i].PlayerBody && head.IsChildOf(alive[i].PlayerBody.transform));
            if (living) known.Add(head.Pointer);
            else Add(head, neck);
        }
        settling = falling;
        return $"{corpses} dead on the map, {settling} near you still settling, {skins} other bodies near, nearest head {(nearest < float.MaxValue ? $"{nearest:0.#} m" : "none")}";
    }

    private static void Search(Transform root, ref Transform head, ref Transform neck)
    {
        foreach (var bone in root.GetComponentsInChildren<Transform>(true)) Check(bone, ref head, ref neck);
    }

    private static void Check(Transform bone, ref Transform head, ref Transform neck)
    {
        if (!bone) return;
        string name = bone.name;
        if (name == "Base HumanHead") head = bone;
        else if (name == "Base HumanNeck") neck = bone;
    }

    /// <summary>Lootable bodies that are part of the map: corpse_scav_01, Corpse_Usec_var_02 and so on.</summary>
    internal static string FindProps(List<Body> bodies, float range = Range)
    {
        var known = new HashSet<IntPtr>();
        float nearest = float.MaxValue;
        foreach (var item in UnityEngine.Object.FindObjectsByType(Il2CppType.Of<LootableContainer>(), FindObjectsInactive.Exclude))
        {
            var container = item.TryCast<LootableContainer>();
            if (!container) continue;
            Transform whole = null;
            var part = container.transform;
            for (int up = 0; part && up < 4; up++, part = part.parent)
                if (part.name.StartsWith("corpse_", StringComparison.OrdinalIgnoreCase)) whole = part;
            if (!whole || !known.Add(whole.Pointer)) continue;

            var renderers = new List<Renderer>();
            var box = new Bounds();
            foreach (var renderer in whole.GetComponentsInChildren<Renderer>())
            {
                if (!renderer || renderer.forceRenderingOff) continue;
                if (renderers.Count == 0) box = renderer.bounds;
                else box.Encapsulate(renderer.bounds);
                renderers.Add(renderer);
            }
            // Several bodies under one name would all vanish together.
            if (renderers.Count == 0 || box.size.magnitude > 4f) continue;
            float distance = Vector3.Distance(box.center, Raid.Head);
            nearest = Mathf.Min(nearest, distance);
            if (distance <= range) bodies.Add(new Body { Prop = renderers, At = box.center, Distance = distance });
        }
        return $"{known.Count} of the map's own{(nearest < float.MaxValue ? $", nearest {nearest:0.#} m" : "")}";
    }

    private static Quaternion Level()
    {
        var copy = BodyCopy.Make("ParanormalRuler", false);
        var level = Quaternion.Inverse(copy.Root.transform.rotation) * copy.Head.rotation;
        UnityEngine.Object.Destroy(copy.Root);
        return level;
    }

    // ---- What it does ----

    /// <summary>As far towards the player as a neck allows. Only when nobody sees it.</summary>
    private float Turn(out float wanted)
    {
        var facing = _headWas * Quaternion.Inverse(_level.Value) * Vector3.forward;
        var toPlayer = Raid.Camera.transform.position - _head.position;
        wanted = Vector3.Angle(facing, toPlayer);
        var turn = Quaternion.RotateTowards(Quaternion.identity, Quaternion.FromToRotation(facing, toPlayer), Furthest);
        if (_neck) _neck.rotation = Quaternion.Slerp(Quaternion.identity, turn, 0.4f) * _neckWas;
        _head.rotation = _headNow = turn * _headWas;
        _turns++;
        _seen = false;
        _turnedAt = _onScreen = Raid.Clock;
        return Quaternion.Angle(Quaternion.identity, turn);
    }

    /// <summary>Well on screen, with nothing in front of it.</summary>
    private static bool Watched(Vector3 at)
    {
        var view = Raid.Camera.WorldToViewportPoint(at);
        return view.z > 0f && view.x is > 0.1f and < 0.9f && view.y is > 0.1f and < 0.9f && !Raid.Blocked(Raid.Camera.transform.position, at + Vector3.up * 0.15f);
    }

    protected override void Run()
    {
        // Whoever died here was most likely shot a moment ago. Nothing has been touched yet, so wait.
        if (Raid.InFight && _turns == 0 && !_gone)
        {
            _until = Raid.Clock + 120f;
            _onScreen = Raid.Clock;
            return;
        }
        if (_head) RunHead();
        else RunProp();
    }

    private void RunHead()
    {
        var at = _head.position;
        if (Raid.InView(at))
        {
            _onScreen = Raid.Clock;
            if (_seen || _turns == 0 || !Watched(at)) return;
            _seen = true;
            Plugin.Logger.LogInfo($"Dead bodies: seen {Vector3.Distance(at, Raid.Head):0.#} m away, turn {_turns}, the head {(Quaternion.Angle(_head.rotation, _headNow) < 2f ? "stayed as turned" : "was moved back by the game")}.");
            return;
        }
        float unseen = Raid.Clock - _onScreen;
        if (!_breathed && _turns >= 2 && (at - Raid.Head).sqrMagnitude < 5f * 5f && unseen > 1f)
        {
            _breathed = true;
            Audio.Play("breath", at, 0.6f, 1.2f, 15f, 0.85f, 1f);
        }
        if (unseen < 0.6f) return;
        if (Raid.InFight || Raid.Clock > _until || _seen && _turns >= 4 || (at - Raid.Head).sqrMagnitude > 30f * 30f)
        {
            string why = Raid.InFight ? "a fight started" : Raid.Clock > _until ? "its time is up" : _seen && _turns >= 4 ? "it is done" : "you went away";
            Plugin.Logger.LogInfo($"Dead bodies: lies as before, after {_turns} turns, {why}.");
            Reset();
            return;
        }
        if (_turns > 0 && (!_seen || Raid.Clock - _turnedAt < 1.5f)) return;
        float turned = Turn(out float wanted);
        Plugin.Logger.LogInfo($"Dead bodies: turn {_turns}, the head by {turned:0} of {wanted:0} degrees.");
        Audio.Play("creak", at, 0.25f, 1.5f, 18f, 0.7f, 1f);
    }

    private void RunProp()
    {
        if (Raid.InView(_propAt))
        {
            _onScreen = Raid.Clock;
            if (_seen || !Watched(_propAt)) return;
            _seen = true;
            Plugin.Logger.LogInfo($"Dead bodies: seen {(_gone ? "missing" : "lying there")}, {Vector3.Distance(_propAt, Raid.Head):0.#} m away.");
            return;
        }
        if (Raid.Clock - _onScreen < 0.6f) return;
        if (Raid.InFight || Raid.Clock > _until || _gone && Raid.Clock - _turnedAt > (_seen ? 6f : 40f))
        {
            if (_gone && !Raid.InFight) Audio.Play("splat", _propAt, 0.5f, 1.5f, 25f, 0.9f, 1f);
            Plugin.Logger.LogInfo($"Dead bodies: {(_gone ? "it is back" : "nothing happened, you did not look at it")}.");
            Reset();
            return;
        }
        if (_gone || !_seen) return;
        foreach (var renderer in _prop)
            if (renderer) renderer.forceRenderingOff = true;
        _gone = true;
        _seen = false;
        _turnedAt = Raid.Clock;
        Audio.Play("creak", _propAt, 0.35f, 1.5f, 20f, 0.7f, 1f);
        Audio.Play("step", _propAt, 0.5f, 2f, 30f, 0.8f, 1f);
        Plugin.Logger.LogInfo("Dead bodies: it is gone.");
    }

    protected override void Reset()
    {
        if (_neck && _turns > 0) _neck.rotation = _neckWas;
        if (_head && _turns > 0) _head.rotation = _headWas;
        _head = _neck = null;
        foreach (var renderer in _prop)
            if (renderer) renderer.forceRenderingOff = false;
        _prop.Clear();
        _gone = false;
    }
}

using System.Collections.Generic;
using EFT.Interactive;
using UnityEngine;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>
/// There is nothing behind a closed door: no room, no light, only black. Whoever looks into it long enough
/// is looked at from inside. The way is never blocked. Walking in means a moment of darkness, and then
/// the ordinary room.
/// </summary>
internal sealed class Void : Haunt
{
    private enum State { Off, Waiting, Open, Closing, Inside }

    internal override string Name => "Void";
    protected override string About => "Behind a closed door there is no room, only a black void, until you have looked into it or walked through. Locked doors are never used and nothing blocks the way.";
    protected override float MinDread => 0.35f;
    protected override float Weight => 1.2f;
    protected override float Cooldown => 400f;
    internal override float Relief => 0.08f;
    internal override bool Running => _state != State.Off;
    internal override bool Busy => _state is State.Open or State.Closing or State.Inside;

    private const float Closest = 2f, Range = 16f, Floor = 2f, Patience = 150f;
    private const float FadeTime = 1.2f, DarkTime = 1.5f, ClearTime = 1.8f;
    /// <summary>How deep in the black the eyes open, and where they stop.</summary>
    private const float Deep = 9f, Near = 1.1f;

    private State _state;
    private Door _door;
    private Doorway _way;
    private Hole _hole;
    private Disc _left, _right;
    private Murk _murk;
    private float _since, _until, _openAt, _nextCall, _seen, _unseen, _depth;
    private bool _eyes, _entered;

    protected override bool TryStart(float power)
    {
        if (Raid.InFight)
        {
            Detail = "Not during a fight.";
            return false;
        }
        var near = new List<(Door Door, Vector3 At, float Order)>();
        foreach (var (door, at) in Raid.Doors)
        {
            float distance = Vector3.Distance(at, Raid.Feet);
            if (door && distance is >= Closest and <= Range && door.DoorState == EDoorState.Shut)
                near.Add((door, at, distance + (Mathf.Abs(at.y - Raid.Feet.y) > Floor ? 100f : 0f)));
        }
        near.Sort((a, b) => a.Order.CompareTo(b.Order));
        var skipped = new List<string>();
        foreach (var (door, at, _) in near)
        {
            var way = default(Doorway);
            string problem = Doors.Problem(door, at) ?? (Doorway.Of(door, out way) ? null : "odd shape");
            if (problem != null)
            {
                skipped.Add($"{Vector3.Distance(at, Raid.Feet):0.#} m {problem}");
                continue;
            }
            _door = door;
            _way = way;
            _hole = new Hole(way);
            _hole.Draw(1f, Side());
            _until = Raid.Clock + Patience;
            _openAt = Raid.Clock + (Haunts.Testing ? 10f : Random.Range(20f, 40f));
            _nextCall = Raid.Clock + 1.5f;
            _seen = _unseen = 0f;
            _depth = Deep;
            _eyes = _entered = false;
            Enter(State.Waiting);
            Detail = $"Behind a closed door {Where()}. Open it. The doorway is {way.Wide * 2f:0.00} x {way.High * 2f:0.00} m.";
            return true;
        }
        Detail = near.Count == 0 ? $"No closed door between {Closest:0} and {Range:0} m away." : $"No closed door nearby will do: {string.Join(", ", skipped.GetRange(0, Mathf.Min(4, skipped.Count)))}.";
        return false;
    }

    internal override bool Poke()
    {
        if (_state != State.Waiting) return false;
        Detail = $"It is behind the closed door {Where()}. Open it.";
        return true;
    }

    private string Where()
    {
        var to = _way.Middle - Raid.Camera.transform.position;
        to.y = 0f;
        float angle = Vector3.SignedAngle(Raid.Direction(0f), to, Vector3.up);
        return $"{to.magnitude:0.#} m away, {(Mathf.Abs(angle) < 45f ? "in front of you" : Mathf.Abs(angle) > 135f ? "behind you" : angle < 0f ? "to your left" : "to your right")}";
    }

    private void Enter(State state)
    {
        _state = state;
        _since = Raid.Clock;
    }

    /// <summary>1 or -1: on which side of the door the player is.</summary>
    private float Side() => Vector3.Dot(Raid.Camera.transform.position - _way.Middle, _way.Through) >= 0f ? 1f : -1f;

    protected override void Run()
    {
        float time = Raid.Clock - _since;
        switch (_state)
        {
            case State.Waiting:
                Waiting();
                break;
            case State.Open:
                Open();
                break;
            case State.Closing:
                if (time >= FadeTime || !_door)
                {
                    Reset();
                    break;
                }
                _hole.Fade(1f - time / FadeTime);
                break;
            case State.Inside:
                if (Raid.InFight || time >= DarkTime + ClearTime)
                {
                    Reset();
                    break;
                }
                float left = 1f - Mathf.Clamp01((time - DarkTime) / ClearTime);
                _murk.Place(Mathf.Lerp(4f, 0.2f, left), left);
                break;
        }
    }

    private void Waiting()
    {
        var eye = Raid.Camera.transform.position;
        float distance = Vector3.Distance(eye, _way.Middle);
        if (!_door || Raid.InFight || Raid.Clock > _until || distance > Range + 14f || Raid.BotWithin(_way.Middle, 5f))
        {
            Plugin.Logger.LogInfo($"Void: gone before anyone opened it, {(Raid.InFight ? "a fight started" : distance > Range + 14f ? "you went away" : Raid.Clock > _until ? "its time is up" : "someone is near")}.");
            Reset();
            return;
        }
        if (_door.DoorState != EDoorState.Shut)
        {
            _hole.Draw(1f, Side());
            Plugin.Logger.LogInfo($"Void: the door is open, {Where()}.");
            Audio.Play("whoosh", Mouth, 0.5f, 3f, 30f, 0.55f, 2f);
            Director.Scare(0.02f);
            Enter(State.Open);
            return;
        }
        // Always beyond the door as seen from the player, who may walk round to the other side.
        _hole.Draw(1f, Side());
        if (Raid.Clock >= _nextCall)
        {
            _nextCall = Raid.Clock + Random.Range(7f, 12f);
            // From the near side, or the door would swallow it.
            Audio.Play("whisper", _way.Middle + _way.Through * (Side() * 0.4f), 0.55f, 2f, 22f, 0.8f, 1f);
        }
        // Nobody opens it: then it opens by itself, while the player looks that way.
        if (Raid.Clock < _openAt || Plugin.Fika || distance is < 2f or > 12f || !Raid.InView(_way.Middle)) return;
        if (Raid.Hidden(eye, _way.Middle + _way.Through * (Side() * 0.35f))) return;
        _openAt = Raid.Clock + 5f;
        if (Doors.Problem(_door, _way.Middle) != null || Doors.Unmovable(_door) != null) return;
        _door.Open();
        Audio.Play("creak", _way.Middle, 0.8f, 3f, 45f);
        Plugin.Logger.LogInfo("Void: the door opens by itself.");
    }

    private void Open()
    {
        var eye = Raid.Camera.transform.position;
        string end = !_door ? "the door is gone"
            : Raid.InFight ? "a fight started"
            : Vector3.Distance(eye, _way.Middle) > Range + 14f ? "you went away"
            : Raid.BotWithin(_way.Middle, 4f) ? "someone is near" : null;
        if (end != null)
        {
            Close(end);
            return;
        }
        if (Raid.Clock - _since > 1.5f && _door.DoorState == EDoorState.Shut)
        {
            // Shut it out. The next time there is a room again.
            Plugin.Logger.LogInfo("Void: you shut the door on it.");
            Reset();
            return;
        }

        var from = eye - _hole.Middle;
        float before = Vector3.Dot(from, _hole.Out);
        bool through = Mathf.Abs(Vector3.Dot(from, _way.Across)) < _way.Wide + 0.15f && Mathf.Abs(from.y) < _way.High + 0.3f;
        if (before < 0.22f)
        {
            if (through && before > -1.5f) Swallow();
            // Came round to the other side, where there is nothing to see.
            else Close("you are behind it");
            return;
        }

        var at = Raid.Camera.WorldToViewportPoint(_way.Middle);
        bool watched = before < 14f && at.z > 0f && at.x is > 0.05f and < 0.95f && at.y is > -0.1f and < 1.1f && !Raid.Hidden(eye, _hole.Middle + _hole.Out * 0.15f);
        if (watched) _seen += Raid.Dt;
        else _unseen += Raid.Dt;
        if (_unseen > 45f)
        {
            Close("nobody looked into it any more");
            return;
        }

        if (_seen > 2.6f && !_eyes)
        {
            _eyes = true;
            _left = new Disc("ParanormalEye", true);
            _right = new Disc("ParanormalEye", true);
            Audio.Play("whisper", Mouth, 0.7f, 3f, 30f, 0.65f, 2f);
            Plugin.Logger.LogInfo("Void: something looks back.");
        }
        if (!_eyes) return;
        if (watched)
        {
            float since = _seen - 2.6f;
            // Still at first, then it comes, faster and faster.
            if (Plugin.JumpScares.Value) _depth = Mathf.Lerp(Deep, Near, Mathf.Pow(Mathf.Clamp01((since - 1.6f) / 4.2f), 2.2f));
            if (_depth <= Near + 0.01f || !Plugin.JumpScares.Value && since > 4f)
            {
                if (Plugin.JumpScares.Value)
                {
                    Audio.Play("breath", _hole.Middle + _hole.Out * 0.3f, 1f, 2.5f, 20f, 0.7f, 1.5f);
                    Director.Scare(0.04f);
                }
                Close("it came to the door");
                return;
            }
        }
        DrawEyes(eye);
    }

    /// <summary>Just in front of the black: from behind it, the wall would muffle the sound.</summary>
    private Vector3 Mouth => _hole.Middle + _hole.Out * 0.2f;

    /// <summary>On the surface of the black, but where eyes deep behind it would be seen. That gives it its depth.</summary>
    private void DrawEyes(Vector3 eye)
    {
        float t = Raid.Clock;
        float opened = Mathf.Clamp01((_seen - 2.6f) / 0.7f);
        // It blinks now and then.
        if (Mathf.Repeat(t, 3.7f) < 0.13f) opened = 0f;
        var face = _hole.Middle - _hole.Out * _depth;
        face.y = _hole.Middle.y - _way.High + 1.72f + 0.03f * Mathf.Sin(t * 1.3f);
        face += _way.Across * (0.09f * Mathf.Sin(t * 0.7f));
        DrawEye(_left, eye, face - _way.Across * 0.045f, opened);
        DrawEye(_right, eye, face + _way.Across * 0.045f + Vector3.up * 0.008f, opened);
    }

    private void DrawEye(Disc disc, Vector3 eye, Vector3 behind, float opened)
    {
        float before = Vector3.Dot(eye - _hole.Middle, _hole.Out);
        float part = before / (before + Vector3.Dot(_hole.Middle - behind, _hole.Out));
        var at = Vector3.Lerp(eye, behind, part);
        var from = at - _hole.Middle;
        float radius = 0.03f * part;
        bool shows = Mathf.Abs(Vector3.Dot(from, _way.Across)) < _way.Wide - radius && Mathf.Abs(from.y) < _way.High - radius;
        disc.Draw(at + _hole.Out * 0.012f, _hole.Out, radius, shows ? opened : 0f);
    }

    private void Close(string why)
    {
        Plugin.Logger.LogInfo($"Void: gone, {why}. Looked into for {_seen:0.0} s, the eyes came to {_depth:0.0} m.");
        DropEyes();
        Audio.Play("gone", _hole.Middle + _hole.Out * 0.3f, 0.45f, 3f, 30f, 0.7f, 1.5f);
        Enter(State.Closing);
    }

    /// <summary>The player walks into it.</summary>
    private void Swallow()
    {
        if (_entered) return;
        _entered = true;
        Plugin.Logger.LogInfo($"Void: you walked into it after looking for {_seen:0.0} s.");
        DropEyes();
        _hole.Destroy();
        _hole = null;
        _murk = new Murk();
        _murk.Place(0.2f, 1f);
        Audio.Play("whoosh", Raid.Head, 0.6f, 2f, 20f, 0.5f, 1f);
        Audio.Play("whisper", Raid.Head + Raid.Behind(30f) * 0.5f, 0.9f, 1.5f, 15f, 0.75f, 1f);
        Director.Scare(0.04f);
        Enter(State.Inside);
    }

    private void DropEyes()
    {
        _left?.Destroy();
        _right?.Destroy();
        _left = _right = null;
        _eyes = false;
    }

    protected override void Reset()
    {
        _state = State.Off;
        _door = null;
        DropEyes();
        _hole?.Destroy();
        _hole = null;
        _murk?.Destroy();
        _murk = null;
    }
}

/// <summary>The space that a shut door fills. Half measures, from its middle.</summary>
internal struct Doorway
{
    internal Vector3 Middle, Across, Through;
    internal float Wide, High, Thick;

    /// <summary>Measured along the door itself, as it may stand at any angle.</summary>
    internal static bool Of(Door door, out Doorway way)
    {
        way = default;
        var body = door.transform;
        var box = new Bounds();
        bool any = false;
        foreach (var filter in door.GetComponentsInChildren<MeshFilter>())
        {
            if (!filter || !filter.sharedMesh) continue;
            var part = filter.sharedMesh.bounds;
            if (part.size.sqrMagnitude < 0.0001f) continue;
            for (int i = 0; i < 8; i++)
            {
                var corner = part.center + Vector3.Scale(part.extents, new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                corner = body.InverseTransformPoint(filter.transform.TransformPoint(corner));
                if (any) box.Encapsulate(corner);
                else box = new Bounds(corner, Vector3.zero);
                any = true;
            }
        }
        if (!any) return false;

        var axes = new[] { body.TransformVector(Vector3.right * box.extents.x), body.TransformVector(Vector3.up * box.extents.y), body.TransformVector(Vector3.forward * box.extents.z) };
        int up = 0;
        for (int i = 1; i < 3; i++)
            if (Mathf.Abs(axes[i].normalized.y) > Mathf.Abs(axes[up].normalized.y)) up = i;
        var one = axes[(up + 1) % 3];
        var two = axes[(up + 2) % 3];
        if (one.sqrMagnitude < two.sqrMagnitude) (one, two) = (two, one);
        way = new Doorway
        {
            Middle = body.TransformPoint(box.center),
            Across = one.normalized,
            Through = two.normalized,
            Wide = one.magnitude,
            High = axes[up].magnitude,
            Thick = two.magnitude,
        };
        return Mathf.Abs(axes[up].normalized.y) > 0.98f && way.Wide is > 0.3f and < 1.6f && way.High is > 0.8f and < 1.8f && way.Thick < 0.3f;
    }
}

/// <summary>A doorway full of black, just beyond the door.</summary>
internal sealed class Hole
{
    private readonly GameObject _object;
    private readonly Mesh _mesh;
    private readonly Material _material;
    private readonly Doorway _way;

    internal Vector3 Middle { get; private set; }
    /// <summary>Towards the player's side.</summary>
    internal Vector3 Out { get; private set; }

    internal Hole(Doorway way)
    {
        _way = way;
        // After everything solid, before the eyes and anything that glows.
        _material = Disc.Glowing(2985);
        // A little into the wall on all sides, so that no light shows round it.
        float wide = way.Wide + 0.05f, high = way.High + 0.04f;
        var points = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(4);
        var colors = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Color>(4);
        for (int i = 0; i < 4; i++)
        {
            points[i] = new Vector3(i is 0 or 3 ? -wide : wide, i < 2 ? -high : high, 0f);
            colors[i] = Color.white;
        }
        var triangles = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<int>(6);
        int t = 0;
        foreach (int i in new[] { 0, 1, 2, 0, 2, 3 }) triangles[t++] = i;
        _mesh = new Mesh { name = "ParanormalVoid" };
        _mesh.vertices = points;
        _mesh.colors = colors;
        _mesh.triangles = triangles;
        _mesh.bounds = new Bounds(Vector3.zero, new Vector3(wide * 2f, high * 2f, 0.1f));
        _object = Disc.Make("ParanormalVoid", _mesh, _material);
    }

    internal void Draw(float black, float side)
    {
        Out = _way.Through * side;
        Middle = _way.Middle - Out * (_way.Thick + 0.02f);
        _object.transform.SetPositionAndRotation(Middle, Quaternion.LookRotation(Out, Vector3.up));
        Fade(black);
    }

    internal void Fade(float black) => _material.color = new Color(0f, 0f, 0f, black);

    internal void Destroy()
    {
        if (_object) Object.Destroy(_object);
        if (_mesh) Object.Destroy(_mesh);
        if (_material) Object.Destroy(_material);
    }
}

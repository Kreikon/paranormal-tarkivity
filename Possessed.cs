using System;
using System.Collections.Generic;
using System.Reflection;
using EFT;
using UnityEngine;
using FirearmController = EFT.Player.FirearmController;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>
/// The player's hands stop obeying and slowly turn their own gun round. It never fires: pulling the
/// trigger breaks the spell, and at the end the hands obey again. Only the picture is changed, after the
/// camera is placed, and it is put back before the game goes on, so for the game the gun never moved.
/// </summary>
internal sealed class Possessed : Haunt
{
    private enum State { Off, Trembling, Turning, Holding, Released }

    internal override string Name => "Own hands";
    protected override string About => "Your hands stop obeying you and slowly lift the muzzle of your own gun towards your head. It never fires. Pull the trigger to break free at once, or wait until it lets go of you.";
    protected override float MinDread => 0.6f;
    protected override float Weight => 0.8f;
    protected override float Cooldown => 900f;
    internal override float Relief => 0.12f;
    internal override bool Running => _state != State.Off;

    private const float TrembleTime = 1.6f, TurnTime = 7.5f, HoldTime = 2.6f, ReleaseTime = 0.4f;
    /// <summary>Metres from the grip to the muzzle. Nothing longer can be turned round.</summary>
    private const float Longest = 0.95f;
    private const float Alone = 12f;

    /// <summary>The trigger could be watched. Without that the event stays off.</summary>
    internal static bool Works;
    private static Possessed _live;

    private State _state;
    private Hands _hands;
    private Murk _murk;
    private IntPtr _controller;
    private float _since, _way, _wayAtRelease;
    private bool _breathed;

    protected override bool TryStart(float power)
    {
        if (!Works)
        {
            Detail = "Switched off, because the trigger cannot be watched. See the log.";
            return false;
        }
        if (Raid.InFight || Raid.NearestBot < Alone)
        {
            Detail = Raid.InFight ? "Not during a fight." : $"Someone is only {Raid.NearestBot:0} m away.";
            return false;
        }
        var gun = Gun();
        if ((gun == null ? "You need a gun in your hands." : Occupied(gun)) is { } busy)
        {
            Detail = busy;
            return false;
        }
        if (gun.IsTriggerPressed)
        {
            Detail = "Your finger is on the trigger.";
            return false;
        }
        if (Hands.TwoGuns())
        {
            Detail = "Not with a gun in each hand.";
            return false;
        }
        _hands = Hands.Of(Raid.Player, gun, out string problem);
        if (_hands == null)
        {
            Detail = problem;
            return false;
        }
        if (_hands.Length > Longest)
        {
            Detail = $"This gun is too long to turn round ({_hands.Length:0.00} m from grip to muzzle).";
            return false;
        }
        _controller = gun.Pointer;
        _murk = new Murk();
        _way = 0f;
        _breathed = false;
        _live = this;
        Enter(State.Trembling);
        Audio.Play("breath", Raid.Head + Raid.Behind(20f) * 0.6f, 0.8f, 1.5f, 15f, 0.75f, 1f);
        Detail = $"It has your hands. Pull the trigger to break free. {_hands.Length:0.00} m from grip to muzzle.";
        return true;
    }

    private static FirearmController Gun() => Raid.Player.HandsController?.TryCast<FirearmController>();

    /// <summary>Why the hands are not free for this, or null.</summary>
    private static string Occupied(FirearmController gun)
    {
        if (Raid.Player.PointOfView != EPointOfView.FirstPerson) return "Only in first person.";
        if (gun.IsStationaryWeapon) return "Not at a mounted gun.";
        if (Raid.Player.IsInventoryOpened) return "Your inventory is open.";
        if (gun.IsInReloadOperation()) return "You are reloading.";
        return null;
    }

    private void Enter(State state)
    {
        _state = state;
        _since = Raid.Clock;
    }

    protected override void Run()
    {
        float time = Raid.Clock - _since;
        if (_state != State.Released)
        {
            var gun = Gun();
            if (Raid.InFight) Release("a fight started");
            else if (Raid.NearestBot < Alone * 0.6f) Release("someone is near");
            else if (gun == null || gun.Pointer != _controller) Release("the gun was put away");
            else if (Occupied(gun) is { } busy) Release(busy);
        }
        switch (_state)
        {
            case State.Trembling:
                _way = 0f;
                if (time > TrembleTime) Enter(State.Turning);
                break;
            case State.Turning:
                // In jerks, as if the player were holding against it.
                float even = Mathf.Clamp01(time / TurnTime);
                float jerky = even + 0.035f * Mathf.Sin(even * Mathf.PI * 9f) * (1f - even);
                _way = Mathf.Max(_way, Mathf.SmoothStep(0f, 1f, jerky));
                if (!_breathed && even > 0.5f)
                {
                    _breathed = true;
                    Audio.Play("breath", Raid.Head + Raid.Behind(30f) * 0.5f, 0.7f, 1.5f, 15f, 0.7f, 1f);
                }
                if (time > TurnTime) Enter(State.Holding);
                break;
            case State.Holding:
                _way = 1f;
                if (time > HoldTime) Release("it let go");
                break;
            case State.Released:
                // Torn away, quickly at first.
                float left = 1f - Mathf.Clamp01(time / ReleaseTime);
                _way = _wayAtRelease * left * left;
                if (time < ReleaseTime) break;
                Reset();
                return;
        }
        _murk.Place(Mathf.Lerp(9f, 1.7f, _way), Mathf.Clamp01(_way * 1.5f) * 0.8f);
    }

    private void Release(string why)
    {
        if (_state is State.Released or State.Off) return;
        _wayAtRelease = _way;
        Plugin.Logger.LogInfo($"Own hands: free again, {why}. The gun was {_way * 100f:0}% turned. {_hands.Report}");
        if (_way > 0.25f)
        {
            Audio.Play("gone", Raid.Head + Raid.Direction(0f) * 0.7f, 0.5f, 2f, 20f, 1f, 1f);
            Director.Scare(0.04f);
        }
        Enter(State.Released);
    }

    /// <summary>After the camera is placed.</summary>
    internal static void Pose(Player player)
    {
        var live = _live;
        if (live is not { _hands: not null } || live._state == State.Off || !Raid.Ready || player == null || player.Pointer != Raid.Player.Pointer) return;
        try
        {
            float shake = live._state switch
            {
                State.Trembling => Mathf.Clamp01((Raid.Clock - live._since) / TrembleTime),
                State.Released => 0f,
                _ => 1f,
            };
            live._hands.Pose(live._way, shake);
        }
        catch (Exception e) { live.Break(e); }
    }

    private void Break(Exception e)
    {
        Plugin.Logger.LogError("Own hands: let go after an error: " + e);
        Works = false;
        Reset();
    }

    /// <summary>First thing in every frame: the hands are where the game left them.</summary>
    internal static void PutBack() => _live?._hands?.PutBack();

    /// <summary>The gun whose trigger is still held down from breaking free. It stays dead until it is let go.</summary>
    private static IntPtr _held;

    /// <summary>The trigger breaks the spell and does nothing else.</summary>
    internal static bool Swallows(FirearmController gun, bool pressed)
    {
        if (!pressed)
        {
            if (gun.Pointer == _held) _held = IntPtr.Zero;
            return false;
        }
        if (gun.Pointer == _held) return true;
        var live = _live;
        if (live == null || live._state == State.Off || gun.Pointer != live._controller) return false;
        // Nothing has moved yet: this is an ordinary shot.
        if (live._state == State.Trembling)
        {
            live.Release("you fired");
            return false;
        }
        live.Release("you pulled the trigger");
        _held = gun.Pointer;
        return true;
    }

    /// <summary>The gun is turned round, so nothing may leave it, whatever the reason.</summary>
    internal static bool Forbids(FirearmController gun) =>
        _live is { _state: not State.Off, _way: > 0.005f } live && gun.Pointer == live._controller;

    protected override void Reset()
    {
        _state = State.Off;
        _live = null;
        try { _hands?.PutBack(); }
        finally
        {
            _hands = null;
            _murk?.Destroy();
            _murk = null;
        }
    }
}

/// <summary>The player's arms and the gun in them, which can be drawn as if they were elsewhere.</summary>
internal sealed class Hands
{
    private sealed class Arm
    {
        internal Transform Upper, Fore, Palm;
        /// <summary>Between elbow and palm. They only twist.</summary>
        internal readonly List<Transform> Twist = new();
        internal float UpperLength, ForeLength;
        internal float Side;
    }

    private readonly Player _player;
    private readonly FirearmController _gun;
    private readonly Transform _root;
    /// <summary>What the game flattens to fit a wide field of view: the arms and the gun, along the view.</summary>
    private readonly List<Transform> _flat;
    private readonly Arm _right, _left;
    private readonly List<(Transform Bone, Vector3 At, Quaternion Turn, Vector3 Size)> _moved = new();
    private float _tilt = -1f, _worst, _gap;
    private string _scales = "";
    private int _frame;

    internal float Length { get; private set; }
    internal string Report => $"Lifted by {_tilt:0} degrees, arms stretched by up to {_worst * 100f:0} cm, {(_left == null ? "one hand" : "both hands")}, hands off the gun by up to {_gap * 1000f:0} mm. {_scales}";

    private Hands(Player player, FirearmController gun, Transform root, List<Transform> flat, Arm right, Arm left)
    {
        _player = player;
        _gun = gun;
        _root = root;
        _flat = flat;
        _right = right;
        _left = left;
    }

    internal static Hands Of(Player player, FirearmController gun, out string problem)
    {
        var bones = player.PlayerBones;
        var root = player.ProceduralWeaponAnimation?.HandsContainer?.WeaponRootAnim;
        var right = Find(bones, bones?.RightPalm, 1f);
        var left = Find(bones, bones?.LeftPalm, -1f);
        var port = gun.CurrentFireport?.Original;
        if (!root || right == null || !port)
        {
            problem = $"The arms or the gun were not found (weapon {(bool)root}, arm {right != null}, muzzle {(bool)port}).";
            return null;
        }
        var flat = new List<Transform>();
        Flattened(root, player.transform, flat);
        Flattened(right.Palm, player.transform, flat);
        if (left != null) Flattened(left.Palm, player.transform, flat);
        // In the gun's own measure, which the flattening does not change.
        var hands = new Hands(player, gun, root, flat, right, left)
        {
            Length = Vector3.Distance(root.InverseTransformPoint(right.Palm.position), root.InverseTransformPoint(port.position)),
        };
        hands._scales = $"Scale of the gun {root.lossyScale}, of the hand {right.Palm.lossyScale}, flattened: {(flat.Count == 0 ? "nothing" : string.Join(", ", flat.ConvertAll(bone => $"{bone.name} {bone.localScale}")))}.";
        problem = null;
        return hands;
    }

    /// <summary>Everything from here up to the player that is scaled unevenly.</summary>
    private static void Flattened(Transform from, Transform to, List<Transform> found)
    {
        for (var bone = from; bone && bone.Pointer != to.Pointer; bone = bone.parent)
        {
            var size = bone.localScale;
            if (Mathf.Max(Mathf.Abs(size.x - size.y), Mathf.Abs(size.y - size.z)) < 0.01f) continue;
            if (!found.Exists(known => known.Pointer == bone.Pointer)) found.Add(bone);
        }
    }

    private static Arm Find(PlayerBones bones, Transform palm, float side)
    {
        if (!palm || bones.Upperarms == null || bones.Forearms == null) return null;
        var arm = new Arm { Palm = palm, Side = side };
        foreach (var bone in bones.Upperarms)
            if (bone && palm.IsChildOf(bone)) arm.Upper = bone;
        foreach (var bone in bones.Forearms)
            if (bone && palm.IsChildOf(bone) && arm.Upper && bone.IsChildOf(arm.Upper) && bone.Pointer != arm.Upper.Pointer) arm.Fore = bone;
        if (!arm.Upper || !arm.Fore || arm.Fore.Pointer == palm.Pointer) return null;
        for (var bone = palm.parent; bone && bone.Pointer != arm.Fore.Pointer; bone = bone.parent)
        {
            arm.Twist.Insert(0, bone);
            arm.ForeLength += bone.localPosition.magnitude;
        }
        arm.ForeLength += palm.localPosition.magnitude;
        for (var bone = arm.Fore; bone && bone.Pointer != arm.Upper.Pointer; bone = bone.parent) arm.UpperLength += bone.localPosition.magnitude;
        return arm;
    }

    /// <summary>Dual Wield poses the left arm itself, after this.</summary>
    internal static bool TwoGuns()
    {
        try
        {
            const BindingFlags any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.GetName().Name != "DualWield") continue;
                var type = assembly.GetType("DualWield.DualWielder");
                var instance = type?.GetField("Instance", any)?.GetValue(null);
                return instance != null && type.GetField("_dual", any)?.GetValue(instance) is true;
            }
        }
        catch (Exception e) { Plugin.Logger.LogWarning("Own hands: cannot tell whether there are two guns: " + e.Message); }
        return false;
    }

    private void Remember(Transform bone) => _moved.Add((bone, bone.localPosition, bone.localRotation, bone.localScale));

    internal void PutBack()
    {
        for (int i = _moved.Count - 1; i >= 0; i--)
        {
            var (bone, at, turn, size) = _moved[i];
            if (!bone) continue;
            bone.localPosition = at;
            bone.localRotation = turn;
            bone.localScale = size;
        }
        _moved.Clear();
    }

    /// <summary>0 = as the game holds it, 1 = the muzzle before the player's face.</summary>
    internal void Pose(float way, float shake)
    {
        if (_frame == Time.frameCount) return;
        _frame = Time.frameCount;
        PutBack();
        if (!_root || !_right.Palm || way <= 0f && shake <= 0f) return;
        var port = _gun.CurrentFireport?.Original;
        if (!port) return;

        var camera = Raid.Camera.transform;
        Vector3 eye = camera.position, cameraAt = eye;
        Quaternion view = camera.rotation, cameraTurn = view;

        // ---- where the gun is, and where it should be ----
        // All of it in the gun's own measure: distances in the world are flattened along the view, and would
        // no longer be right once the gun is turned.
        var palm = _right.Palm.position;
        var barrel = _gun.WeaponDirection.normalized;
        Vector3 grip = _root.InverseTransformPoint(palm), mouth = _root.InverseTransformPoint(port.position);
        var muzzle = _root.rotation * (mouth - grip);
        var start = Quaternion.LookRotation(barrel, view * Vector3.up);
        if (_tilt < 0f) _tilt = FindTilt(eye, view, start, muzzle);

        // The muzzle comes straight up, past upright, and leans back towards the head, while the hands sink to the chest.
        var level = Quaternion.Inverse(view) * barrel;
        float yaw = Mathf.Atan2(level.x, level.z) * Mathf.Rad2Deg, pitch = Mathf.Asin(Mathf.Clamp(level.y, -1f, 1f)) * Mathf.Rad2Deg;
        var aim = view * Quaternion.Euler(-Mathf.Lerp(pitch, _tilt, way), Mathf.Lerp(yaw, 0f, Mathf.Clamp01(way * 2f)), 0f);
        var turn = aim * Quaternion.Inverse(start);
        var target = End(eye, view, start, muzzle, _tilt);
        // A little away from the face on the way, so that nothing passes through the view.
        var hand = Vector3.Lerp(palm, target, way) + view * new Vector3(0f, -0.02f, 0.05f) * Mathf.Sin(way * Mathf.PI);

        float t = Raid.Clock;
        float strength = shake * (0.35f + 0.65f * way);
        hand += view * new Vector3(Mathf.PerlinNoise(t * 11f, 0.2f) - 0.5f, Mathf.PerlinNoise(0.6f, t * 13f) - 0.5f, Mathf.PerlinNoise(t * 9f, 3.3f) - 0.5f) * (0.016f * strength);
        turn = Quaternion.AngleAxis((Mathf.PerlinNoise(t * 10f, 7.7f) - 0.5f) * 5f * strength, view * Vector3.up) *
               Quaternion.AngleAxis((Mathf.PerlinNoise(8.8f, t * 12f) - 0.5f) * 5f * strength, view * Vector3.right) * turn;

        // ---- everything that is held keeps its place on the gun ----
        var rootTurn = turn * _root.rotation;
        var rightTurn = turn * _right.Palm.rotation;
        // A left hand that is far from the gun, on a flashlight or at rest, stays where it is.
        var support = _left != null && _left.Palm ? _root.InverseTransformPoint(_left.Palm.position) : default;
        bool both = _left != null && _left.Palm && FromLine(support, grip, mouth) < 0.2f;
        var leftTurn = both ? turn * _left.Palm.rotation : default;

        Remember(_root);
        // Turned round, arms and gun need their real length. Both get it back at the same pace, or they would not fit.
        // Looked up each time, as aiming changes the field of view.
        _flat.Clear();
        var body = _player.transform;
        Flattened(_root, body, _flat);
        Flattened(_right.Palm, body, _flat);
        if (_left != null && _left.Palm) Flattened(_left.Palm, body, _flat);
        foreach (var bone in _flat)
        {
            if (bone.Pointer != _root.Pointer) Remember(bone);
            var size = bone.localScale;
            bone.localScale = Vector3.Lerp(size, Vector3.one * Mathf.Max(size.x, Mathf.Max(size.y, size.z)), way);
        }
        _root.rotation = rootTurn;
        var rootAt = _root.position + hand - _root.TransformPoint(grip);
        _root.position = rootAt;
        var leftAt = both ? _root.TransformPoint(support) : default;
        Reach(_right, hand, rightTurn, view, way);
        if (both) Reach(_left, leftAt, leftTurn, view, way);

        // If the gun hangs from an arm after all, it has just been moved a second time.
        _root.SetPositionAndRotation(rootAt, rootTurn);
        _gap = Mathf.Max(_gap, Vector3.Distance(_right.Palm.position, _root.TransformPoint(grip)));
        if (both) _gap = Mathf.Max(_gap, Vector3.Distance(_left.Palm.position, _root.TransformPoint(support)));
        if (camera.position != cameraAt || camera.rotation != cameraTurn) camera.SetPositionAndRotation(cameraAt, cameraTurn);
    }

    /// <summary>How far the muzzle is lifted at the end: 90 is upright, more leans back at the player.</summary>
    private const float Leaning = 128f, Steepest = 116f;
    private const float MuzzleAway = 0.16f;

    /// <summary>Where the right hand is at the end, for a barrel lifted by so many degrees. The muzzle stays in the lower part of the view.</summary>
    private static Vector3 End(Vector3 eye, Quaternion view, Quaternion start, Vector3 muzzle, float tilt)
    {
        var aim = view * Quaternion.Euler(-tilt, 0f, 0f);
        float below = Mathf.Min(34f, Raid.Camera.fieldOfView * 0.5f * 0.75f);
        var mouth = eye + view * Quaternion.Euler(below, 0f, 0f) * Vector3.forward * MuzzleAway;
        return mouth - aim * Quaternion.Inverse(start) * muzzle;
    }

    /// <summary>Leaning back as far as the arms allow. A long gun has to stand more upright.</summary>
    private float FindTilt(Vector3 eye, Quaternion view, Quaternion start, Vector3 muzzle)
    {
        float reach = (_right.UpperLength + _right.ForeLength) * 0.97f, best = Leaning, least = float.MaxValue;
        for (float tilt = Leaning; tilt >= Steepest; tilt -= 4f)
        {
            float missing = Vector3.Distance(_right.Upper.position, End(eye, view, start, muzzle, tilt)) - reach;
            if (missing < 0.02f) return tilt;
            if (missing >= least) continue;
            least = missing;
            best = tilt;
        }
        return best;
    }

    private static float FromLine(Vector3 point, Vector3 from, Vector3 to)
    {
        var line = to - from;
        float along = Mathf.Clamp01(Vector3.Dot(point - from, line) / Mathf.Max(0.0001f, line.sqrMagnitude));
        return Vector3.Distance(point, from + line * along);
    }

    /// <summary>Puts a palm somewhere, with the elbow low and a little out to the side.</summary>
    private void Reach(Arm arm, Vector3 at, Quaternion turned, Quaternion view, float way)
    {
        Remember(arm.Upper);
        Remember(arm.Fore);
        foreach (var bone in arm.Twist) Remember(bone);
        Remember(arm.Palm);

        // Too far away: the whole arm comes along, below the edge of the view.
        var shoulder = arm.Upper.position;
        float upper = Vector3.Distance(shoulder, arm.Fore.position), fore = Vector3.Distance(arm.Fore.position, arm.Palm.position);
        float missing = Vector3.Distance(shoulder, at) - (upper + fore) * 0.97f;
        if (missing > 0f)
        {
            _worst = Mathf.Max(_worst, missing);
            arm.Upper.position = shoulder += (at - shoulder).normalized * missing;
        }

        // The elbow goes from where the game had it down to the ribs, or the wrist would have to bend even more.
        var had = arm.Fore.position - shoulder;
        var pole = Vector3.Slerp(had.normalized, view * new Vector3(arm.Side * 0.5f, -0.85f, 0.15f).normalized, way);
        // Uneven scaling changes lengths as the bones turn, so it takes a few rounds.
        for (int i = 0; i < 4; i++)
        {
            upper = Vector3.Distance(arm.Upper.position, arm.Fore.position);
            fore = Vector3.Distance(arm.Fore.position, arm.Palm.position);
            var to = at - arm.Upper.position;
            float far = Mathf.Clamp(to.magnitude, Mathf.Abs(upper - fore) + 0.005f, upper + fore - 0.002f);
            var line = to.normalized;
            var side = pole - line * Vector3.Dot(pole, line);
            side = side.sqrMagnitude > 0.0001f ? side.normalized : view * Vector3.down;
            float along = (upper * upper - fore * fore + far * far) / (2f * far);
            var elbow = arm.Upper.position + line * along + side * Mathf.Sqrt(Mathf.Max(0f, upper * upper - along * along));
            arm.Upper.rotation = Quaternion.FromToRotation(arm.Fore.position - arm.Upper.position, elbow - arm.Upper.position) * arm.Upper.rotation;
            arm.Fore.rotation = Quaternion.FromToRotation(arm.Palm.position - arm.Fore.position, at - arm.Fore.position) * arm.Fore.rotation;
            if ((arm.Palm.position - at).sqrMagnitude < 0.000004f) break;
        }

        // Spread the turn of the wrist along the forearm, or the sleeve would be wrung at one point.
        var axis = (arm.Palm.position - arm.Fore.position).normalized;
        var rest = turned * Quaternion.Inverse(arm.Palm.rotation);
        float twist = 2f * Mathf.Atan2(rest.x * axis.x + rest.y * axis.y + rest.z * axis.z, rest.w) * Mathf.Rad2Deg;
        twist = Mathf.DeltaAngle(0f, twist);
        for (int i = 0; i < arm.Twist.Count; i++)
            arm.Twist[i].rotation = Quaternion.AngleAxis(twist / (arm.Twist.Count + 1), axis) * arm.Twist[i].rotation;
        arm.Palm.rotation = turned;
    }
}

/// <summary>The camera script runs after all characters, so by then the arms are final.</summary>
public static class HandsPatch
{
    public static void Postfix(EFT.CameraControl.PlayerCameraController __instance) => Possessed.Pose(__instance.Player);
}

/// <summary>Not even a gun so hot that it goes off by itself.</summary>
public static class GuardPatch
{
    public static bool Prefix(FirearmController __instance) => !Possessed.Forbids(__instance);
}

public static class TriggerPatch
{
    public static void Prefix(FirearmController __instance, ref bool __0)
    {
        if (Possessed.Swallows(__instance, __0)) __0 = false;
    }
}

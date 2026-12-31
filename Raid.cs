using System;
using System.Collections.Generic;
using Comfort.Common;
using EFT;
using EFT.CameraControl;
using EFT.HealthSystem;
using EFT.Interactive;
using Il2CppInterop.Runtime;
using Il2CppSystems.Effects;
using UnityEngine;

namespace Paranormal;

/// <summary>What is going on around the player right now.</summary>
internal static class Raid
{
    private const float SettleTime = 8f;
    private const float FightTime = 20f, ShotRange = 35f;

    internal static bool Ready;
    internal static GameWorld World;
    internal static Player Player;
    internal static Camera Camera;
    /// <summary>Seconds in raid. Follows slow motion.</summary>
    internal static float Clock;
    internal static float Dt;
    internal static Vector3 Feet, Head;
    internal static bool Night, Indoors, NearCorpse;
    /// <summary>Distance to the closest living bot.</summary>
    internal static float NearestBot = float.MaxValue;

    internal static readonly List<(LampController Lamp, Vector3 At)> Lamps = new();
    internal static readonly List<(Door Door, Vector3 At)> Doors = new();
    /// <summary>The space that each pane of breakable glass takes up.</summary>
    internal static readonly List<Bounds> Windows = new();
    private static readonly Dictionary<IntPtr, bool> Glass = new();
    internal static Effects Effects;
    /// <summary>Visible walls, floors and ground.</summary>
    internal static int Solid;

    private static readonly List<Vector3> Bots = new();
    private static readonly List<Vector3> Corpses = new();
    private static readonly Dictionary<IntPtr, Vector3> LastSeen = new();

    private static IntPtr _world;
    private static float _nextSense, _fightUntil, _attackedUntil, _health;
    private static int _scanStep;
    private static bool _healthFailed, _timeFailed;

    /// <summary>Standing in an extract.</summary>
    internal static bool Leaving => Player.ExfiltrationPoint;
    internal static bool InFight => Clock < _fightUntil;
    /// <summary>Others are shooting nearby, or the player was hurt. Their own shots alone do not count.</summary>
    internal static bool Attacked => Clock < _attackedUntil;

    /// <summary>False while there is no raid to haunt.</summary>
    internal static bool Update()
    {
        Ready = false;
        World = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
        Player = World != null ? World.MainPlayer : null;
        if (Player == null || World.TryCast<HideoutGameWorld>() != null)
        {
            if (_world != IntPtr.Zero) Clear(IntPtr.Zero);
            return false;
        }
        if (World.Pointer != _world)
        {
            Clear(World.Pointer);
            FalseDeath.Last = null;
        }

        if (Player.HealthController == null || !Player.HealthController.IsAlive) return false;
        Camera = CameraManager.Instance?.Camera;
        if (!Camera) return false;

        Dt = Mathf.Min(Time.deltaTime, 0.1f);
        Clock += Dt;
        Feet = Player.Position;
        Head = Feet + Vector3.up * 1.5f;
        if (Clock < SettleTime || !Scan()) return false;

        if (Clock >= _nextSense)
        {
            _nextSense = Clock + 1f;
            Sense();
        }
        return Ready = true;
    }

    private static void Clear(IntPtr world)
    {
        // The old raid's objects are gone, so there is nothing left to put back.
        Haunts.ForgetAll();
        Director.NewRaid();
        _world = world;
        Clock = _nextSense = _fightUntil = _attackedUntil = _health = 0f;
        _scanStep = 0;
        NearestBot = float.MaxValue;
        Night = Indoors = NearCorpse = false;
        Lamps.Clear();
        Doors.Clear();
        Windows.Clear();
        Glass.Clear();
        Bots.Clear();
        Corpses.Clear();
        LastSeen.Clear();
        Effects = null;
    }

    /// <summary>Finds the map's lamps and doors once, one kind per frame.</summary>
    private static bool Scan()
    {
        switch (_scanStep)
        {
            case 0:
                foreach (var found in UnityEngine.Object.FindObjectsByType(Il2CppType.Of<LampController>(), FindObjectsInactive.Exclude))
                    if (found.TryCast<LampController>() is { } lamp) Lamps.Add((lamp, lamp.transform.position));
                break;
            case 1:
                foreach (var found in UnityEngine.Object.FindObjectsByType(Il2CppType.Of<Door>(), FindObjectsInactive.Exclude))
                    if (found.TryCast<Door>() is { } door && door.TryCast<KeycardDoor>() == null) Doors.Add((door, door.transform.position));
                break;
            case 2:
                foreach (var found in UnityEngine.Object.FindObjectsByType(Il2CppType.Of<WindowBreaker>(), FindObjectsInactive.Exclude))
                {
                    if (found.TryCast<WindowBreaker>() is not { } window || !window.Renderer) continue;
                    var pane = window.Renderer.bounds;
                    // On some maps these are neither named after glass nor below the pane.
                    foreach (var collider in new[] { window._collider, window.ObstructiveCollider, window.GlassBallisticCollider ? window.GlassBallisticCollider.GetComponent<Collider>() : null })
                        if (collider) Glass[collider.Pointer] = true;
                    if (pane.size.y >= 0.4f && pane.size.magnitude is > 0.6f and < 9f) Windows.Add(pane);
                }
                break;
            case 3:
                Effects = UnityEngine.Object.FindFirstObjectByType(Il2CppType.Of<Effects>())?.TryCast<Effects>();
                Solid = LayersMaskController.HighPolyWithTerrainMask;
                Plugin.Logger.LogInfo($"Raid on {World.LocationId}: {Lamps.Count} lamps, {Doors.Count} doors, {Windows.Count} windows, blood {(Effects ? "available" : "missing")}, surfaces {Solid:X}");
                if (Solid == 0) Plugin.Logger.LogWarning("The game's wall and ground layers were not found, so blood cannot be placed.");
                break;
            default:
                return true;
        }
        _scanStep++;
        return false;
    }

    private static void Sense()
    {
        Indoors = Player.Environment == EnvironmentType.Indoor;
        ReadTime();
        ReadHealth();

        Bots.Clear();
        NearestBot = float.MaxValue;
        var alive = World.AllAlivePlayersList;
        var now = new Dictionary<IntPtr, Vector3>();
        for (int i = 0; alive != null && i < alive.Count; i++)
        {
            var other = alive[i];
            if (other == null || other.Pointer == Player.Pointer) continue;
            if (other.HealthController == null || !other.HealthController.IsAlive) continue;
            var at = other.Position;
            now[other.Pointer] = at;
            Bots.Add(at);
            NearestBot = Mathf.Min(NearestBot, Vector3.Distance(at, Feet));
        }

        // Whoever was alive a second ago and no longer is died there.
        foreach (var (pointer, at) in LastSeen)
            if (!now.ContainsKey(pointer)) Corpses.Add(at);
        LastSeen.Clear();
        foreach (var (pointer, at) in now) LastSeen[pointer] = at;

        NearCorpse = false;
        foreach (var at in Corpses)
            if ((at - Feet).sqrMagnitude < 15f * 15f) NearCorpse = true;
    }

    private static void ReadTime()
    {
        if (_timeFailed || World.GameDateTime == null) return;
        try
        {
            int hour = World.GameDateTime.Calculate().Hour;
            Night = hour >= 21 || hour < 6;
        }
        catch (Exception e)
        {
            _timeFailed = true;
            Plugin.Logger.LogWarning("The time of day is unknown, so night does not raise dread: " + e.Message);
        }
    }

    private static void ReadHealth()
    {
        if (_healthFailed) return;
        try
        {
            float health = Player.HealthController.GetBodyPartHealth(EBodyPart.Common, false).Current;
            // Bleeding takes a little at a time. A sudden drop means someone is hurting the player.
            float lost = _health - health;
            if (lost >= 8f) _fightUntil = _attackedUntil = Clock + FightTime;
            if (lost > 0f) Director.Hurt(lost);
            _health = health;
        }
        catch (Exception e)
        {
            _healthFailed = true;
            Plugin.Logger.LogWarning("Injuries are not noticed, so they do not raise dread: " + e.Message);
        }
    }

    internal static void HeardShot(Vector3 from, bool own)
    {
        if (!Ready || (from - Feet).sqrMagnitude >= ShotRange * ShotRange) return;
        _fightUntil = Clock + FightTime;
        if (!own) _attackedUntil = _fightUntil;
    }

    internal static bool BotWithin(Vector3 point, float range)
    {
        foreach (var bot in Bots)
            if ((bot - point).sqrMagnitude < range * range) return true;
        return false;
    }

    /// <summary>Somebody alive is in the line of fire, or nearly.</summary>
    internal static bool BotAhead(Vector3 from, Vector3 way)
    {
        foreach (var bot in Bots)
        {
            // Bots are listed by their feet.
            var to = bot + Vector3.up - from;
            float along = Vector3.Dot(to, way);
            if (along is > 0f and < 100f && (to - way * along).magnitude < 1.5f + along * 0.04f) return true;
        }
        return false;
    }

    /// <summary>Somebody alive is within so many degrees of a direction, however far off.</summary>
    internal static bool BotToward(Vector3 from, Vector3 way, float degrees)
    {
        foreach (var bot in Bots)
            if (Vector3.Angle(way, bot + Vector3.up - from) < degrees) return true;
        return false;
    }

    /// <summary>Where someone died in this raid.</summary>
    internal static bool NearestCorpse(float range, out Vector3 at)
    {
        at = default;
        float best = range * range;
        foreach (var corpse in Corpses)
        {
            float distance = (corpse - Feet).sqrMagnitude;
            if (distance >= best) continue;
            best = distance;
            at = corpse;
        }
        return best < range * range;
    }

    /// <summary>Is the point on screen, or close to its edge? Walls in between do not count.</summary>
    internal static bool InView(Vector3 point)
    {
        var at = Camera.WorldToViewportPoint(point);
        return at.z > 0f && at.x > -0.15f && at.x < 1.15f && at.y > -0.15f && at.y < 1.15f;
    }

    internal static bool Blocked(Vector3 from, Vector3 to) =>
        Solid != 0 && Physics.Linecast(from, to, Solid, QueryTriggerInteraction.Ignore);

    /// <summary>Like Blocked, but glass does not count.</summary>
    internal static bool Hidden(Vector3 from, Vector3 to) => Strike(from, to, out _);

    /// <summary>The first thing on the way that is not glass.</summary>
    internal static bool Strike(Vector3 from, Vector3 to, out RaycastHit hit)
    {
        hit = default;
        if (Solid == 0) return false;
        var step = (to - from).normalized * 0.02f;
        for (int i = 0; i < 8; i++)
        {
            if (!Physics.Linecast(from, to, out hit, Solid, QueryTriggerInteraction.Ignore)) return false;
            if (!IsGlass(hit.collider)) return true;
            from = hit.point + step;
            if (Vector3.Dot(to - from, step) <= 0f) return false;
        }
        return true;
    }

    internal static bool IsGlass(Collider collider)
    {
        if (!collider) return false;
        if (!Glass.TryGetValue(collider.Pointer, out bool glass))
            Glass[collider.Pointer] = glass = collider.name.Contains("glass", StringComparison.OrdinalIgnoreCase) || collider.GetComponentInParent(Il2CppType.Of<WindowBreaker>());
        return glass;
    }

    /// <summary>Which way to turn to look at the player from there.</summary>
    internal static float Facing(Vector3 feet)
    {
        var to = Camera.transform.position - feet;
        return Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
    }

    /// <summary>A lamp is on nearby.</summary>
    internal static bool Lit(Vector3 feet)
    {
        foreach (var (lamp, at) in Lamps)
            if ((at - feet).sqrMagnitude < 8f * 8f && lamp && lamp.Enabled && lamp.LampState == Turnable.EState.On) return true;
        return false;
    }

    /// <summary>A level direction, turned from where the camera looks. 180 = straight behind.</summary>
    internal static Vector3 Direction(float degrees)
    {
        var forward = Camera.transform.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 0.001f) forward = Vector3.forward;
        return Quaternion.AngleAxis(degrees, Vector3.up) * forward.normalized;
    }

    internal static Vector3 Behind(float spread) => Direction(180f + UnityEngine.Random.Range(-spread, spread));
}

using System.Collections.Generic;
using EFT.Interactive;
using UnityEngine;

namespace Paranormal;

/// <summary>
/// A shut door creaks open, or an open one slams. Only plain, unlocked doors that need no key
/// and set nothing off, with nobody near them. Always the closest such door. Never locks anything.
/// </summary>
internal sealed class Doors : Haunt
{
    internal override string Name => "Doors";
    protected override string About => "The closest door creaks open or slams shut. Locked doors are never touched, and nothing is ever locked.";
    protected override float MinDread => 0.08f;
    protected override float Weight => 1.2f;
    internal override float Relief => 0.05f;

    private const float Range = 18f;
    /// <summary>Closer than this, the door would swing into the player.</summary>
    private const float Clearance = 1.7f;
    /// <summary>Doors further up or down than this are on another floor.</summary>
    private const float Floor = 2f;

    private Door _door;
    private Vector3 _at;
    private bool _slamming;
    private float _slamAt, _giveUpAt;

    internal override bool Running => _door != null;

    protected override bool TryStart(float power)
    {
        if (Plugin.Fika)
        {
            Detail = "Off, because Fika is installed.";
            return false;
        }

        // The closest door first, but one on this floor before one above or below.
        var near = new List<(Door Door, Vector3 At, float Distance, bool OtherFloor)>();
        foreach (var (door, at) in Raid.Doors)
        {
            float distance = Vector3.Distance(at, Raid.Feet);
            if (distance <= Range && door) near.Add((door, at, distance, Mathf.Abs(at.y - Raid.Feet.y) > Floor));
        }
        near.Sort((a, b) => a.OtherFloor != b.OtherFloor ? a.OtherFloor.CompareTo(b.OtherFloor) : a.Distance.CompareTo(b.Distance));

        float closest = Plugin.JumpScares.Value ? Clearance : 8f;
        var skipped = new List<string>();
        foreach (var entry in near)
        {
            string problem = entry.Distance < closest ? "too close" : Problem(entry.Door, entry.At) ?? Unmovable(entry.Door);
            if (problem != null)
            {
                skipped.Add($"{entry.Distance:0.#} m {problem}");
                continue;
            }
            Move(entry.Door, entry.At, power);
            Detail += $" {entry.Distance:0.#} m away{(entry.OtherFloor ? ", on another floor" : "")}.{(_slamAt > 0f ? " It will slam." : "")}{Skipped(skipped)}";
            return true;
        }
        Detail = near.Count == 0 ? $"No door within {Range:0} m." : "No door nearby may be moved." + Skipped(skipped);
        return false;
    }

    private static string Skipped(List<string> doors) =>
        doors.Count == 0 ? "" : $" Skipped: {string.Join(", ", doors.GetRange(0, Mathf.Min(3, doors.Count)))}{(doors.Count > 3 ? $" and {doors.Count - 3} more" : "")}.";

    private void Move(Door door, Vector3 at, float power)
    {
        _door = door;
        _at = at + Vector3.up;
        _slamAt = 0f;
        if (door.DoorState == EDoorState.Open)
        {
            Slam();
            Detail = "Slammed a door";
            return;
        }
        door.Open();
        Audio.Play("creak", _at, 0.8f, 3f, 45f);
        _slamming = false;
        // Worse: it opens, and a little later slams again by itself.
        if (Random.value < power) _slamAt = Raid.Clock + Random.Range(4f, 9f);
        _giveUpAt = Raid.Clock + 20f;
        Detail = "Opened a door";
    }

    /// <summary>Why this door must be left alone, or null.</summary>
    internal static string Problem(Door door, Vector3 at)
    {
        if (door.DoorState == EDoorState.Locked) return "locked";
        if (!door.isActiveAndEnabled || !door.Operatable || door.IsBroken || door.NoInteractionsAllowed) return "out of use";
        // A key door may have been opened by the player: leave it as they left it.
        if (!string.IsNullOrEmpty(door.KeyId)) return "needs a key";
        // Doors wired to alarms, power and the like.
        if (door.TriggersMap != null && door.TriggersMap.Length > 0) return "wired to something";
        // Whoever used it last stays noted there, so that alone says nothing.
        if (door.InteractingPlayer != null && door.DoorState is not (EDoorState.Shut or EDoorState.Open)) return "in use";
        return Raid.BotWithin(at, 10f) ? "bot near" : null;
    }

    internal static string Unmovable(Door door) => door.DoorState switch
    {
        EDoorState.Shut => door.CanStartInteraction(EDoorState.Open, false) ? null : "cannot open",
        EDoorState.Open => door.CanStartInteraction(EDoorState.Shut, false) ? null : "cannot shut",
        _ => "moving",
    };

    protected override void Run()
    {
        if (!_door || Raid.Clock > _giveUpAt)
        {
            Reset();
            return;
        }
        if (_slamming)
        {
            if (_door.DoorState != EDoorState.Shut) return;
            Audio.Play("slam", _at, 1f, 5f, 90f);
            Reset();
            return;
        }
        if (_slamAt <= 0f)
        {
            if (_door.DoorState == EDoorState.Open) Reset();
            return;
        }
        if (Raid.Clock < _slamAt) return;
        // Someone stepped into the doorway, or used it meanwhile.
        if (_door.DoorState != EDoorState.Open || Problem(_door, _at) != null || Vector3.Distance(_at - Vector3.up, Raid.Feet) < Clearance) Reset();
        else Slam();
    }

    private void Slam()
    {
        _door.Close();
        _slamming = true;
        _giveUpAt = Raid.Clock + 5f;
    }

    protected override void Reset()
    {
        // A door in motion finishes its swing by itself.
        _door = null;
        _slamming = false;
        _slamAt = 0f;
    }
}

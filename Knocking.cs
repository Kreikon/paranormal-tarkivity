using System.Collections.Generic;
using EFT.Interactive;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>
/// Somebody knocks on the closest closed door, waits, and knocks again, harder. Whoever opens it finds
/// nobody. The door itself is never touched, so locked ones will do as well.
/// </summary>
internal sealed class Knocking : Haunt
{
    internal override string Name => "Knocking";
    protected override string About => "Someone knocks on a closed door near you, again and again. Open it and nobody is there. Only closed doors are used, and the door itself is never moved or locked.";
    protected override float MinDread => 0.1f;
    protected override float Weight => 1.3f;
    protected override float Cooldown => 200f;
    internal override bool Running => _door != null;
    internal override bool Busy => false;

    private const float Range = 20f, Closest = 1.5f, Floor = 2f;

    private Door _door;
    private Vector3 _at;
    private int _knocks, _done;
    private float _next, _answerAt;

    protected override bool TryStart(float power)
    {
        if (Raid.InFight)
        {
            Detail = "Not during a fight.";
            return false;
        }
        int open = 0, guarded = 0, close = 0;
        Door best = null;
        Vector3 bestAt = default;
        float bestScore = float.MaxValue;
        foreach (var (door, at) in Raid.Doors)
        {
            float distance = Vector3.Distance(at, Raid.Feet);
            if (distance > Range || !door || !door.isActiveAndEnabled) continue;
            if (!Closed(door)) open++;
            else if (distance < Closest) close++;
            else if (Raid.BotWithin(at, 6f)) guarded++;
            else
            {
                // The closest one, but this floor before any other.
                float score = distance + (Mathf.Abs(at.y - Raid.Feet.y) > Floor ? 100f : 0f);
                if (score >= bestScore) continue;
                bestScore = score;
                best = door;
                bestAt = at;
            }
        }
        if (best == null)
        {
            Detail = open + guarded + close == 0
                ? $"No door within {Range:0} m."
                : $"No closed door it can use within {Range:0} m: {open} open, {guarded} with someone near, {close} too close to you.";
            return false;
        }
        _door = best;
        _at = Middle(best, bestAt);
        _knocks = 2 + Mathf.RoundToInt(power * 2f) + Random.Range(0, 2);
        _done = 0;
        _answerAt = 0f;
        _next = Raid.Clock;
        Detail = $"On a {(best.DoorState == EDoorState.Locked ? "locked" : "closed")} door {Vector3.Distance(bestAt, Raid.Feet):0.#} m away, up to {_knocks} times.";
        return true;
    }

    private static bool Closed(Door door) => !door.IsBroken && door.DoorState is EDoorState.Shut or EDoorState.Locked;

    /// <summary>The door hangs from its edge, which is where its own position is.</summary>
    private static Vector3 Middle(Door door, Vector3 at)
    {
        var box = new Bounds();
        bool any = false;
        foreach (var renderer in door.GetComponentsInChildren<Renderer>())
        {
            if (!renderer || renderer.bounds.size.sqrMagnitude < 0.01f) continue;
            if (any) box.Encapsulate(renderer.bounds);
            else box = renderer.bounds;
            any = true;
        }
        return any && box.size.magnitude < 5f && (box.center - at).sqrMagnitude < 9f ? box.center + Vector3.up * 0.25f : at + Vector3.up * 1.3f;
    }

    protected override void Run()
    {
        if (_answerAt > 0f)
        {
            if (Raid.Clock < _answerAt) return;
            if (Plugin.JumpScares.Value) Audio.Play("breath", Raid.Head + Raid.Behind(20f) * 0.8f, 0.8f, 1.5f, 15f, 0.85f, 1f);
            Reset();
            return;
        }
        float distance = Vector3.Distance(_at, Raid.Head);
        if (!_door || Raid.InFight || distance > Range + 12f || Raid.BotWithin(_at, 4f))
        {
            Plugin.Logger.LogInfo($"Knocking: stopped after {_done}, {(Raid.InFight ? "a fight started" : distance > Range + 12f ? "you went away" : "someone is at the door")}.");
            Reset();
            return;
        }
        if (!Closed(_door))
        {
            Plugin.Logger.LogInfo($"Knocking: the door was opened after {_done}. Nobody is there.");
            Director.Scare(0.03f);
            // A moment to look at the empty doorway.
            _answerAt = Raid.Clock + 1.6f;
            return;
        }
        if (Raid.Clock < _next) return;
        if (_done >= _knocks)
        {
            Plugin.Logger.LogInfo($"Knocking: nobody answered, {_done} times.");
            Reset();
            return;
        }
        bool last = ++_done == _knocks;
        // Harder each time, and the last one is meant.
        float hard = (float)_done / _knocks;
        Audio.Play("knock", _at, last ? 1f : Mathf.Lerp(0.55f, 0.85f, hard), Mathf.Lerp(2.5f, 5f, hard), 50f, last ? 0.88f : 1f, 1.4f);
        _next = Raid.Clock + 1.4f + (last ? 0f : Random.Range(1.6f, 5f) * (1.2f - 0.7f * hard));
    }

    protected override void Reset()
    {
        _door = null;
        _answerAt = 0f;
    }
}

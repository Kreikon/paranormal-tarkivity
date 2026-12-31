using System;
using System.Collections.Generic;
using EFT.Interactive;
using UnityEngine;

namespace Paranormal;

/// <summary>
/// The next door the player opens has somebody standing right behind it. The door is only watched, never
/// touched, and the figure blocks nothing.
/// </summary>
internal sealed class Threshold : Creature
{
    internal override string Name => "Behind the door";
    protected override string About => "A black figure stands right behind the next closed door you open. With Jump scares on it lunges at you before it fades out. It cannot hurt you or block the way.";
    protected override float MinDread => 0.25f;
    protected override float Weight => 1.3f;
    protected override float Cooldown => 300f;
    internal override float Relief => 0.09f;
    /// <summary>While it waits nobody can notice it.</summary>
    internal override bool Busy => Running && _open;

    private const float Patience = 240f, Reach = 3.4f;

    private readonly HashSet<IntPtr> _shut = new();
    private bool _open, _lunging, _heard;
    private float _until, _seen, _turn;
    private Vector3 _at;

    protected override bool TryStart(float power)
    {
        if (Raid.InFight)
        {
            Detail = "Not during a fight.";
            return false;
        }
        if (Haunts.Now<Void>())
        {
            Detail = "The void is already behind a door.";
            return false;
        }
        int near = 0;
        foreach (var (door, at) in Raid.Doors)
            if ((at - Raid.Feet).sqrMagnitude < 30f * 30f && door && door.DoorState == EDoorState.Shut) near++;
        if (near == 0)
        {
            Detail = "No closed door within 30 m.";
            return false;
        }
        Make("ParanormalThreshold", 1f);
        _shut.Clear();
        _open = _lunging = _heard = false;
        _seen = 0f;
        _until = Raid.Clock + Patience;
        Detail = $"It is behind the next closed door you open. {near} within 30 m.";
        return true;
    }

    internal override bool Poke()
    {
        if (!Running || _open) return false;
        Detail = "It is waiting. Open any closed door.";
        return true;
    }

    protected override void Move()
    {
        if (!_open)
        {
            Wait();
            return;
        }
        float time = Raid.Clock - _since;
        if (_lunging)
        {
            var to = Raid.Camera.transform.position - _at;
            to.y = 0f;
            float left = to.magnitude;
            if (left > 0.85f) _at += to / left * Mathf.Min(9f * Raid.Dt, left - 0.85f);
            _body.Place(_at, Raid.Facing(_at), 4);
            if (left <= 0.95f || time > 0.6f)
            {
                Director.Scare(0.05f);
                Dissolve("it lunged at you", 0.22f);
            }
            return;
        }

        bool watched = _body.Watched();
        if (watched) _seen += Raid.Dt;
        _turn = Mathf.LerpAngle(_turn, Raid.Facing(_at), Mathf.Clamp01(Raid.Dt * 6f));
        _body.Place(_at, _turn, 6);
        // Its head drops to one side while it is looked at.
        _body.Nod(Mathf.Lerp(2f, 34f, Mathf.Clamp01(_seen / 0.9f)));
        if (watched && !_heard)
        {
            _heard = true;
            Audio.Play("appear", _body.Top, 0.6f, 3f, 40f, 0.9f, 1.5f);
        }
        if (_body.Distance() < 0.75f) Dissolve("you walked into it", 0.3f);
        else if (_seen > 0.85f && Plugin.JumpScares.Value)
        {
            _lunging = true;
            _since = Raid.Clock;
            Audio.Play("scream", _body.Top, 0.85f, 4f, 60f, 0.9f, 1.5f);
        }
        else if (_seen > 1.6f) Dissolve("you have seen it", 1.2f);
        else if (time > 15f) Dissolve("you did not look", 0.3f);
    }

    private void Wait()
    {
        if (Raid.Clock > _until)
        {
            Plugin.Logger.LogInfo("Behind the door: gone, no door was opened.");
            Reset();
            return;
        }
        foreach (var (door, at) in Raid.Doors)
        {
            if ((at - Raid.Feet).sqrMagnitude > 7f * 7f || !door) continue;
            var state = door.DoorState;
            // A locked one is shut once more after it is unlocked, and only then opened.
            if (state == EDoorState.Locked) continue;
            if (state == EDoorState.Shut)
            {
                _shut.Add(door.Pointer);
                continue;
            }
            // Only the moment it leaves its frame counts, and only right in front of the player.
            if (!_shut.Remove(door.Pointer) || (at - Raid.Feet).sqrMagnitude > Reach * Reach || Mathf.Abs(at.y - Raid.Feet.y) > 2f || Haunts.Now<Void>() || Raid.BotWithin(at, 5f)) continue;
            string problem = Stand(door);
            if (problem == null) return;
            Plugin.Logger.LogInfo($"Behind the door: a door {Vector3.Distance(at, Raid.Feet):0.#} m away was opened, but {problem}.");
        }
    }

    /// <summary>On the other side of this door. Says why not, or null.</summary>
    private string Stand(Door door)
    {
        if (!Doorway.Of(door, out var way)) return "it has an odd shape";
        var eye = Raid.Camera.transform.position;
        var beyond = way.Through * (Vector3.Dot(eye - way.Middle, way.Through) >= 0f ? -1f : 1f);
        beyond.y = 0f;
        beyond.Normalize();
        float floor = way.Middle.y - way.High;
        foreach (float distance in new[] { 1.2f, 1.5f, 0.95f, 1.9f, 0.75f })
        {
            var over = way.Middle + beyond * distance;
            if (!Physics.Raycast(over, Vector3.down, out var ground, way.High + 0.6f, Raid.Solid, QueryTriggerInteraction.Ignore) || ground.normal.y < 0.8f || Mathf.Abs(ground.point.y - floor) > 0.45f) continue;
            _at = ground.point;
            _turn = Raid.Facing(_at);
            _body.Place(_at, _turn, 6);
            if (Physics.CheckCapsule(_at + Vector3.up * 0.5f, _at + Vector3.up * 1.6f, 0.16f, Raid.Solid, QueryTriggerInteraction.Ignore)) continue;
            _open = true;
            _since = Raid.Clock;
            _body.Eyes(true);
            _body.Show();
            Plugin.Logger.LogInfo($"Behind the door: the door is opened, it stands {distance:0.##} m beyond, {_body.Where()}.");
            return null;
        }
        return "there is no room behind it";
    }
}

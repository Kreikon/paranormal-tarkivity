using System;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>
/// The player looks through a scope, and now and then someone stands in it and looks back. Lower the gun and
/// nobody is there. Nothing announces it. It is not one of the events the director picks: aiming through a
/// scope is the draw.
/// </summary>
internal sealed class ScopeFigure : Haunt
{
    internal override bool ShowsFigure => true;
    internal override string Name => "Scope figure";
    protected override string About => "Each time you look through a scope that magnifies, there is a small chance that a figure stands in it and looks back at you, without any crackle or flicker before it. It is gone after a moment, or as soon as you lower the gun. The chance is set under 18. Scope figure. It cannot hurt you.";
    /// <summary>More than there can be, so the director leaves it alone.</summary>
    protected override float MinDread => 2f;
    internal override bool Running => _state != State.Off;

    private enum State { Off, Coming, Standing, Fading }

    /// <summary>Seconds after one figure before there is a chance of the next.</summary>
    private const float Pause = 180f;
    /// <summary>Aiming again within so many seconds is still the same look, and no new draw.</summary>
    private const float SameLook = 8f;
    /// <summary>The gun needs a moment to come up. After the second time a figure would pop up before the player's eyes.</summary>
    private const float Raised = 0.2f, TooLate = 1.2f;
    /// <summary>How much of the height of the picture it takes up, if there is room at that distance.</summary>
    private const float Share = 0.55f;
    private static readonly float[] Distances = { 1f, 0.85f, 1.2f, 0.7f, 1.5f, 0.6f, 1.9f, 2.4f };
    /// <summary>Beside the crosshair, in parts of the way to the edge.</summary>
    private static readonly float[] Sides = { 0.3f, -0.3f, 0.5f, -0.5f, 0.1f, -0.1f, 0.65f, -0.65f };

    private static ScopeFigure _self;

    private State _state;
    private Dummy _body;
    private bool _dark, _looking, _met;
    private float _since, _endedAt = float.MinValue, _nextTry, _seen, _unseen, _stay, _fade, _roll, _pauseUntil;
    private string _why;
    /// <summary>Which way the scope pointed at the last try, as seen from the player's eyes.</summary>
    private Vector3 _pointed;
    /// <summary>The test key was pressed: the next look brings it for certain.</summary>
    private bool _armed, _broken;
    /// <summary>One was to come and found no place, so the next look brings it.</summary>
    private bool _owed;

    public ScopeFigure() => _self = this;

    protected override bool TryStart(float power)
    {
        _armed = true;
        Detail = _looking ? "Lower the gun, then look through the scope again, at open ground." : "Look through a scope that magnifies, at open ground.";
        return true;
    }

    internal override bool Poke()
    {
        if (_state == State.Off) return false;
        Detail = _state == State.Coming ? "It is about to come." : $"It is {_body.Where()}.";
        return true;
    }

    /// <summary>The camera of the scope the player looks through. Red dots and iron sights have none.</summary>
    private static Camera Lens()
    {
        var animation = Raid.Player.ProceduralWeaponAnimation;
        if (!animation || !animation.IsAiming) return null;
        var scopes = EFT.CameraControl.CameraManager.Instance?.OpticCameraManager;
        if (scopes == null || !scopes.CurrentOpticSight) return null;
        var camera = scopes.Camera;
        return camera && camera.gameObject.activeInHierarchy ? camera : null;
    }

    /// <summary>Every frame in a raid, whether it is running or not.</summary>
    internal static void Always()
    {
        var self = _self;
        if (self == null || self._broken) return;
        try
        {
            bool now = self.Enabled && Lens();
            if (now == self._looking) return;
            self._looking = now;
            if (now) self.Draw();
            else self._endedAt = Raid.Clock;
        }
        catch (Exception e)
        {
            self._broken = true;
            Plugin.Logger.LogError("Scope figure is off until the game restarts: " + e);
            try { self.Reset(); }
            catch (Exception inner) { Plugin.Logger.LogError(inner); }
        }
    }

    private void Draw()
    {
        if (Running) return;
        bool test = _armed;
        if (Raid.InFight)
        {
            if (test) Director.Tell("Scope figure: not during a fight. Try again 20 seconds after the last shot near you.");
            return;
        }
        if (!test)
        {
            if (Raid.Clock < _pauseUntil || Raid.NearestBot < 12f || Raid.Leaving || Omen.Pending || Haunts.Busy) return;
            float chance = Plugin.ScopeChance.Value / 100f;
            if (chance <= 0f) _owed = false;
            // More often for someone who is afraid.
            if (chance < 1f) chance *= 0.6f + 0.8f * Director.Dread;
            if (!_owed)
            {
                if (Raid.Clock - _endedAt < SameLook) return;
                if (Random.value >= chance)
                {
                    Plugin.Logger.LogInfo($"Scope figure: looking through a scope, nobody there. The chance was {chance * 100f:0.#}%.");
                    return;
                }
            }
        }
        // In the dark a black one still shows by its eyes, one in the player's clothes by nothing.
        _dark = Raid.Night && !Devices.On || Random.value < 0.65f;
        _body = Dummy.Make("ParanormalScopeFigure", !_dark, _dark);
        _body.Hide();
        _seen = _unseen = 0f;
        _met = false;
        _stay = Random.Range(1.3f, 2.4f);
        _roll = Random.Range(20f, 34f) * (Random.value < 0.5f ? -1f : 1f);
        _why = "the gun was not up yet";
        _pointed = Vector3.zero;
        _nextTry = Raid.Clock + Raised;
        Enter(State.Coming);
    }

    private void Enter(State state)
    {
        _state = state;
        _since = Raid.Clock;
    }

    protected override void Run()
    {
        if (!_body.Alive)
        {
            Reset();
            return;
        }
        var lens = Lens();
        float time = Raid.Clock - _since;
        switch (_state)
        {
            case State.Coming:
                Come(lens, time);
                break;
            case State.Standing:
                Stand(lens, time);
                break;
            case State.Fading:
                float gone = lens ? Mathf.Clamp01(time / _fade) : 1f;
                // One in the player's clothes turns black first.
                if (_dark) _body.Darken(1f, gone);
                else _body.Darken(Mathf.Clamp01(gone * 2.5f), Mathf.Clamp01((gone - 0.4f) / 0.6f));
                if (gone >= 1f) Reset();
                break;
        }
    }

    private void Come(Camera lens, float time)
    {
        if (Raid.Attacked)
        {
            Gone("someone shot near you or you were hurt");
            return;
        }
        if (lens && time <= TooLate)
        {
            if (Raid.Clock < _nextTry) return;
            _nextTry = Raid.Clock + 0.1f;
            if (!Put(lens)) return;
            bool test = _armed, late = _owed && !test;
            _armed = _owed = false;
            _pauseUntil = Raid.Clock + Pause;
            Enter(State.Standing);
            Plugin.Logger.LogInfo($"Scope figure: {(_dark ? "a black one" : "a copy of you")}, {_body.Where()}, the scope shows {lens.fieldOfView:0.0} degrees, dread {Director.Dread:0.00}{(test ? ", test" : late ? ", put off from an earlier look" : "")}.");
            return;
        }
        if (!lens) _why = "you lowered the gun too soon";
        // A test stays armed by itself.
        if (_armed) Director.Tell($"Scope figure: {_why}. Look through the scope again, at open ground.");
        else _owed = true;
        Gone($"{_why}{(_owed ? ", so it comes the next time you look" : "")}");
    }

    private void Stand(Camera lens, float time)
    {
        // Whoever lowers the gun must not see it with the naked eye.
        if (!lens)
        {
            Gone("you lowered the gun");
            return;
        }
        if (Watched(lens))
        {
            if (!_met)
            {
                _met = true;
                if (Plugin.JumpScares.Value) Audio.Play("appear", Raid.Head + lens.transform.forward * 4f, 0.45f, 4f, 50f, 0.85f, 1f);
                Director.Scare(0.04f);
            }
            _seen += Raid.Dt;
            _unseen = 0f;
        }
        else _unseen += Raid.Dt;
        // Its head tips over to one side, slowly.
        _body.Nod(Mathf.SmoothStep(4f, _roll, _seen / 1.8f), Down());

        if (Raid.Attacked) Fade(0.2f, "someone shot near you or you were hurt");
        else if (_met && _unseen > 0.35f) Gone("you looked away");
        else if (_seen > _stay) Fade(0.4f, "its time is up");
        else if (!_met && time > 3f) Gone("you never had it in the scope");
    }

    private float Down()
    {
        float up = _body.Top.y - Raid.Camera.transform.position.y;
        return Mathf.Clamp(up / Mathf.Max(1f, _body.Distance()), -0.6f, 0.6f);
    }

    /// <summary>From the middle of the picture to its upper edge, in degrees.</summary>
    private static float Half(Camera lens) => Mathf.Clamp(lens.fieldOfView * 0.5f, 0.3f, 30f);

    private bool Watched(Camera lens)
    {
        var eye = lens.transform;
        foreach (var point in new[] { _body.Top, _body.Middle })
            if (Vector3.Angle(eye.forward, point - eye.position) < Half(lens) && !Raid.Hidden(eye.position, point + Vector3.up * 0.1f)) return true;
        return false;
    }

    /// <summary>On the ground in the picture of the scope, as far off as suits how much it magnifies.</summary>
    private bool Put(Camera lens)
    {
        var eye = lens.transform.position;
        var forward = lens.transform.forward;
        float half = Half(lens), slope = Mathf.Tan(half * Mathf.Deg2Rad);
        // Placed while the gun still comes up, it would end up beside the picture.
        var before = _pointed;
        _pointed = Quaternion.Inverse(Raid.Camera.transform.rotation) * forward;
        if (before == Vector3.zero || Vector3.Angle(before, _pointed) > 0.3f + half * 0.2f || Vector3.Angle(Vector3.forward, _pointed) > 12f)
        {
            _why = "the gun was not up yet";
            return false;
        }
        // It must not be taken for somebody real, nor hide them.
        if (Raid.BotToward(eye, forward, half * 1.3f + 1f))
        {
            _why = "somebody real is there";
            return false;
        }
        _why = "there is no open ground in the scope";
        float best = Mathf.Clamp(2.1f / (Share * 2f * slope), 7f, 140f);
        float mirror = Random.value < 0.5f ? -1f : 1f;
        foreach (float part in Distances)
        {
            // Larger than it should be is a jump scare.
            if (!Plugin.JumpScares.Value && part < 1f) continue;
            float away = Mathf.Max(6f, best * part);
            foreach (float side in Sides)
            {
                var point = eye + Quaternion.AngleAxis(side * mirror * half, Vector3.up) * forward * away;
                float rise = Mathf.Min(away * slope, 12f) + 1f;
                if (!Physics.Raycast(point + Vector3.up * rise, Vector3.down, out var ground, rise * 2f + 1f, Raid.Solid, QueryTriggerInteraction.Ignore) || ground.normal.y < 0.8f) continue;
                var feet = ground.point;
                Vector3 chest = feet + Vector3.up * 1.3f, top = feet + Vector3.up * 1.95f;
                if (Vector3.Angle(forward, chest - eye) > half * 0.8f || Vector3.Angle(forward, top - eye) > half * 0.9f) continue;
                if (Raid.BotWithin(feet, 6f) || Raid.Hidden(eye, top) || Raid.Hidden(eye, chest) || Raid.Hidden(eye, feet + Vector3.up * 0.7f)) continue;
                bool free = true;
                foreach (float high in new[] { 0.42f, 0.8f, 1.2f, 1.6f })
                    free &= !Physics.CheckSphere(feet + Vector3.up * high, 0.26f, Raid.Solid, QueryTriggerInteraction.Ignore);
                if (!free) continue;
                _body.Place(feet, Raid.Facing(feet), 6);
                if (!_body.Fits()) continue;
                _body.Nod(4f, Down());
                _body.Eyes(_dark);
                _body.Show();
                return true;
            }
        }
        return false;
    }

    private void Gone(string why)
    {
        Plugin.Logger.LogInfo($"Scope figure: gone, {why}. Seen for {_seen:0.0} s.");
        Reset();
    }

    private void Fade(float seconds, string why)
    {
        Plugin.Logger.LogInfo($"Scope figure: fades, {why}. Seen for {_seen:0.0} s.");
        _fade = seconds;
        _body.Eyes(false);
        Enter(State.Fading);
    }

    /// <summary>True if the shot was meant for it, which is no fight. Any shot of the player's drives it away.</summary>
    internal static bool HeardShot(Vector3 from, Vector3 way)
    {
        var self = _self;
        if (self is not { _state: State.Standing } || !Raid.Ready || self._body is not { Alive: true }) return false;
        if ((from - Raid.Head).sqrMagnitude > 9f || way.sqrMagnitude < 0.0001f) return false;
        way = way.normalized;
        // The barrel points a little higher than the crosshair.
        var lens = Lens();
        bool hit = self._body.Hit(from, way) || lens && self._body.Hit(lens.transform.position, lens.transform.forward);
        self.Fade(0.2f, hit ? "shot at" : "you fired");
        return hit && !Raid.BotAhead(from, way) && !Raid.BotToward(from, way, 1.5f);
    }

    internal static void NewRaid()
    {
        if (_self == null) return;
        _self._armed = _self._owed = _self._looking = false;
        _self._pauseUntil = 0f;
        _self._endedAt = float.MinValue;
    }

    protected override void Reset()
    {
        _state = State.Off;
        _body?.Destroy();
        _body = null;
    }
}

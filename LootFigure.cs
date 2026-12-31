using System;
using EFT.UI;
using EFT.UI.Screens;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>
/// While the player goes through a container or a body, now and then somebody comes to stand right behind them,
/// and is there when they turn round. Nothing announces it. It is not one of the events the director picks:
/// starting to loot is the draw.
/// </summary>
internal sealed class LootFigure : Haunt
{
    internal override bool ShowsFigure => true;
    internal override string Name => "Looting figure";
    protected override string About => "Each time you loot a container or a body, there is a small chance that a figure stands behind you when you turn round, without any crackle or flicker before it. It is gone a moment after you see it. The chance is set under 17. Looting figure. It cannot hurt you.";
    /// <summary>More than there can be, so the director leaves it alone.</summary>
    protected override float MinDread => 2f;
    internal override bool Running => _state != State.Off;

    private enum State { Off, Coming, Standing, Fading }

    /// <summary>Seconds after one figure before there is a chance of the next.</summary>
    private const float Pause = 240f;
    /// <summary>How long it waits to be found once the player has stopped looting.</summary>
    private const float Patience = 14f;
    private static readonly float[] Distances = { 1.35f, 1.6f, 1.15f, 1.9f, 2.3f, 2.8f, 3.4f };

    private static LootFigure _self;

    private State _state;
    private Dummy _body;
    private bool _dark, _looting, _met;
    private float _since, _comesAt, _nextLook, _nextTry, _nextTurn, _closedAt, _seen, _stay, _fade, _roll, _pauseUntil;
    /// <summary>The test key was pressed: the next loot brings it for certain.</summary>
    private bool _armed, _broken;
    /// <summary>One was to come and found no room, so the next loot brings it.</summary>
    private bool _owed;

    public LootFigure() => _self = this;

    protected override bool TryStart(float power)
    {
        _armed = true;
        Detail = _looting ? "Close this and loot something, then turn round." : "Loot a container or a body, then turn round.";
        return true;
    }

    internal override bool Poke()
    {
        if (_state == State.Off) return false;
        Detail = _state == State.Coming ? "It is about to come." : $"It is {_body.Where()}.";
        return true;
    }

    /// <summary>Is a container or a body open on the screen? The player's own inventory alone does not count.</summary>
    private static bool Looting() =>
        EftScreenManager.Instance?.CurrentBaseScreenController?.TryCast<InventoryScreen.InventoryScreenController>()?.LootItem != null;

    /// <summary>Every frame in a raid, whether it is running or not.</summary>
    internal static void Always()
    {
        var self = _self;
        if (self == null || self._broken || Raid.Clock < self._nextLook) return;
        self._nextLook = Raid.Clock + 0.1f;
        try
        {
            bool now = self.Enabled && Looting();
            if (now == self._looting) return;
            self._looting = now;
            if (now) self.Draw();
            else self._closedAt = Raid.Clock;
        }
        catch (Exception e)
        {
            self._broken = true;
            Plugin.Logger.LogError("Looting figure is off until the game restarts: " + e);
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
            if (test) Director.Tell("Looting figure: not during a fight. Try again 20 seconds after the last shot near you.");
            return;
        }
        if (!test)
        {
            if (Raid.Clock < _pauseUntil || Raid.NearestBot < 12f || Raid.Leaving || Omen.Pending || Haunts.Busy) return;
            float chance = Plugin.LootChance.Value / 100f;
            if (chance <= 0f) _owed = false;
            // More often for someone who is afraid.
            if (chance < 1f) chance *= 0.6f + 0.8f * Director.Dread;
            if (!_owed && Random.value >= chance)
            {
                Plugin.Logger.LogInfo($"Looting figure: looting, nobody comes. The chance was {chance * 100f:0.#}%.");
                return;
            }
        }
        _dark = Random.value < 0.65f;
        _body = Dummy.Make("ParanormalLootFigure", !_dark, _dark);
        _body.Hide();
        _seen = 0f;
        _met = false;
        _stay = Random.Range(0.8f, 1.5f);
        _roll = Random.Range(20f, 34f) * (Random.value < 0.5f ? -1f : 1f);
        _comesAt = Raid.Clock + Random.Range(0.8f, 2.5f);
        _nextTry = 0f;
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
        if (Raid.Attacked && _state != State.Fading)
        {
            if (_state == State.Standing && _body.Watched()) Fade(0.2f, "someone shot near you or you were hurt");
            else Gone("someone shot near you or you were hurt");
            if (_state == State.Off) return;
        }
        switch (_state)
        {
            case State.Coming:
                Come();
                break;
            case State.Standing:
                Stand();
                break;
            case State.Fading:
                float gone = Mathf.Clamp01((Raid.Clock - _since) / _fade);
                // One in the player's clothes turns black first.
                if (_dark) _body.Darken(1f, gone);
                else _body.Darken(Mathf.Clamp01(gone * 2.5f), Mathf.Clamp01((gone - 0.4f) / 0.6f));
                if (gone >= 1f) Reset();
                break;
        }
    }

    private void Come()
    {
        // Whoever only takes a quick look must not turn round to nobody.
        if (_looting && Raid.Clock < _comesAt || Raid.Clock < _nextTry) return;
        _nextTry = Raid.Clock + 0.4f;
        if (Put())
        {
            bool test = _armed, late = _owed && !test;
            _armed = _owed = false;
            _pauseUntil = Raid.Clock + Pause;
            _nextTurn = Raid.Clock + 0.5f;
            Enter(State.Standing);
            Plugin.Logger.LogInfo($"Looting figure: {(_dark ? "a black one" : "a copy of you")}, {_body.Where()}, dread {Director.Dread:0.00}{(test ? ", test" : late ? ", put off from an earlier loot" : "")}.");
            // Sometimes there is something to hear.
            if (Random.value < 0.5f) Audio.Play("step", _body.Feet, 0.3f, 1.5f, 12f, 0.8f, 1f);
            return;
        }
        if (_looting ? Raid.Clock - _comesAt < 6f : Raid.Clock - _closedAt < 0.5f) return;
        if (_armed) Director.Tell("Looting figure: there is no room behind you. Loot something with open floor behind you.");
        // A test stays armed by itself.
        else _owed = true;
        Gone($"there was no room behind you{(_owed ? ", so it comes at your next loot" : "")}");
    }

    private void Stand()
    {
        if (_body.Watched())
        {
            if (!_met)
            {
                _met = true;
                Plugin.Logger.LogInfo($"Looting figure: seen, {_body.Distance():0.0} m away.");
                if (Plugin.JumpScares.Value) Audio.Play("appear", _body.Top, 0.6f, 3f, 40f, 0.9f, 1f);
                Director.Scare(0.05f);
            }
            _seen += Raid.Dt;
        }
        else if (!_met && Raid.Clock >= _nextTurn && _body.OffScreen())
        {
            // It keeps its face to the player.
            _nextTurn = Raid.Clock + 0.5f;
            _body.Place(_body.Feet, Raid.Facing(_body.Feet), 6);
        }
        // Its head tips over to one side while it is looked at.
        _body.Nod(Mathf.SmoothStep(4f, _roll, _seen / 1.1f), Down());

        float away = _body.Distance();
        if (_met)
        {
            if (_seen > _stay) Fade(0.35f, "you have seen it");
            else if (away < 0.7f) Fade(0.15f, "you walked into it");
            else if (_body.OffScreen()) Gone("you looked away");
        }
        else if (away > 7f) Gone("you walked off without seeing it");
        else if (!_looting && Raid.Clock - Mathf.Max(_closedAt, _since) > Patience && _body.OffScreen()) Gone("you never turned round");
    }

    /// <summary>It looks down at whoever crouches.</summary>
    private float Down()
    {
        float up = _body.Top.y - Raid.Camera.transform.position.y;
        return Mathf.Clamp(up / Mathf.Max(0.6f, _body.Distance()), -0.6f, 0.8f);
    }

    /// <summary>On free floor behind the player, as close as there is room.</summary>
    private bool Put()
    {
        var chest = Raid.Feet + Vector3.up * 1.1f;
        foreach (float away in Distances)
        {
            // Closer than this is a jump scare.
            if (!Plugin.JumpScares.Value && away < 2.2f) continue;
            foreach (float side in new[] { 0f, 14f, -14f, 28f, -28f, 45f, -45f })
            {
                var over = chest + Raid.Direction(180f + side) * away;
                if (Raid.InView(over) || Raid.Hidden(chest, over)) continue;
                if (!Puddles.Floor(over, out var feet) || Mathf.Abs(feet.y - Raid.Feet.y) > 0.9f || Raid.BotWithin(feet, 3f)) continue;
                _body.Place(feet, Raid.Facing(feet), 6);
                if (!_body.OffScreen() || !_body.Fits() || Raid.Hidden(chest, _body.Top)) continue;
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
        Plugin.Logger.LogInfo($"Looting figure: gone, {why}. Seen for {_seen:0.0} s.");
        Reset();
    }

    private void Fade(float seconds, string why)
    {
        Plugin.Logger.LogInfo($"Looting figure: fades, {why}. Seen for {_seen:0.0} s.");
        _fade = seconds;
        _body.Eyes(false);
        Enter(State.Fading);
    }

    /// <summary>True if the shot was meant for it, which is no fight.</summary>
    internal static bool HeardShot(Vector3 from, Vector3 way)
    {
        var self = _self;
        if (self is not { _state: State.Standing } || !Raid.Ready || self._body is not { Alive: true }) return false;
        if ((from - Raid.Head).sqrMagnitude > 9f || way.sqrMagnitude < 0.0001f) return false;
        way = way.normalized;
        if (!self._body.Hit(from, way) || Raid.BotAhead(from, way)) return false;
        self.Fade(0.2f, "shot at");
        return true;
    }

    internal static void NewRaid()
    {
        if (_self == null) return;
        _self._armed = _self._owed = _self._looting = false;
        _self._pauseUntil = _self._nextLook = 0f;
    }

    protected override void Reset()
    {
        _state = State.Off;
        _body?.Destroy();
        _body = null;
    }
}

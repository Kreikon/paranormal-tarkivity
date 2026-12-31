using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>
/// The player switches on their flashlight, and now and then someone is already standing in the light. Nothing
/// announces it. It is not one of the events the director picks: switching the light on is the draw.
/// </summary>
internal sealed class BeamFigure : Haunt
{
    internal override bool ShowsFigure => true;
    internal override string Name => "Flashlight figure";
    protected override string About => "Each time you switch on a flashlight at night or indoors, there is a small chance that a figure stands in the light, without any crackle or flicker before it. It is gone after a moment. The chance is set under 15. Flashlight figure. It cannot hurt you.";
    /// <summary>More than there can be, so the director leaves it alone.</summary>
    protected override float MinDread => 2f;
    internal override bool Running => _state != State.Off;

    private enum State { Off, Standing, Fading }

    /// <summary>Seconds after the switch in which the light has to come on.</summary>
    private const float Reaction = 1.5f;
    /// <summary>Seconds after one figure before there is a chance of the next.</summary>
    private const float Pause = 150f;
    private const float Longest = 9f, Nearest = 4.2f;

    private static BeamFigure _self;
    private static float _pressedAt = float.MinValue;
    private static bool _wasLit;
    /// <summary>The device that has just come on, until the next frame.</summary>
    private static TacticalComboVisualController _cameOn;

    private State _state;
    private Dummy _body;
    private TacticalComboVisualController _device;
    private float _since, _seen, _unseen, _unlit, _stay, _fade, _roll, _pauseUntil;
    /// <summary>The test key was pressed: the next light brings it for certain.</summary>
    private bool _armed, _broken;

    public BeamFigure() => _self = this;

    protected override bool TryStart(float power)
    {
        if (!BeamPatches.Works)
        {
            Detail = "This version of the game does not say when a flashlight is switched on, see the log.";
            return false;
        }
        _armed = true;
        var lights = new List<Light>();
        DeadLight.FindLights(lights, new List<Renderer>(), false);
        Detail = lights.Count > 0
            ? "Switch your flashlight off and on again, with some open floor in front of you."
            : "Switch on your flashlight, with some open floor in front of you.";
        return true;
    }

    internal override bool Poke()
    {
        if (_state == State.Off) return false;
        Detail = $"It is {_body.Where()}.";
        return true;
    }

    // ---- The switch ----

    /// <summary>Someone switches a weapon light or a headlamp, on or off.</summary>
    internal static void Pressed(EFT.Player who)
    {
        if (Raid.Ready && who != null && who.Pointer == Raid.Player.Pointer) _pressedAt = Raid.Clock;
    }

    private static bool Expected => Raid.Ready && Raid.Clock - _pressedAt is >= 0f and < Reaction;

    internal static void Before(TacticalComboVisualController device) => _wasLit = Expected && Lit(device);

    internal static void After(TacticalComboVisualController device)
    {
        if (!Expected || _wasLit) return;
        if (!Lit(device))
        {
            if (_self is not { _armed: true } || !device) return;
            var found = new List<string>();
            foreach (var light in device.GetComponentsInChildren<Light>(true))
                if (light) found.Add($"{light.name} {light.type} {(light.isActiveAndEnabled ? "on" : "off")} {light.intensity:0.##}");
            Plugin.Logger.LogInfo($"Flashlight figure: {device.name} was switched, but does not count as a light. {string.Join("; ", found)}");
            return;
        }
        // Bots switch theirs too.
        var at = device.transform.position;
        if ((at - Raid.Head).sqrMagnitude < 2.5f * 2.5f || (at - Raid.Camera.transform.position).sqrMagnitude < 2.5f * 2.5f) _cameOn = device;
    }

    /// <summary>Does it shine? Lasers do not count, and infrared only for someone who can see it.</summary>
    private static bool Lit(TacticalComboVisualController device)
    {
        if (!device) return false;
        foreach (var light in device.GetComponentsInChildren<Light>())
        {
            if (!light || !light.isActiveAndEnabled || light.intensity <= 0f || light.type != LightType.Spot) continue;
            if (light.GetComponentInParent(Il2CppType.Of<LaserBeam>())) continue;
            if (Devices.Goggles != Sight.Night && light.GetComponentInParent(Il2CppType.Of<EFT.Visual.IkLight>())) continue;
            return true;
        }
        return false;
    }

    /// <summary>Every frame in a raid, whether it is running or not.</summary>
    internal static void Always()
    {
        var device = _cameOn;
        _cameOn = null;
        var self = _self;
        if (!device || self == null || self._broken || !self.Enabled || self.Running) return;
        try { self.Draw(device); }
        catch (Exception e)
        {
            self._broken = true;
            Plugin.Logger.LogError("Flashlight figure is off until the game restarts: " + e);
            try { self.Reset(); }
            catch (Exception inner) { Plugin.Logger.LogError(inner); }
        }
    }

    private void Draw(TacticalComboVisualController device)
    {
        bool test = _armed;
        if (Raid.InFight)
        {
            if (test) Director.Tell("Flashlight figure: not during a fight. Try the light again 20 seconds after the last shot near you.");
            return;
        }
        if (!test)
        {
            if (!Raid.Night && !Raid.Indoors || Raid.Clock < _pauseUntil || Raid.NearestBot < 12f || Raid.Leaving || Omen.Pending || Haunts.Busy) return;
            float chance = Plugin.BeamChance.Value / 100f;
            // More often for someone who is afraid.
            if (chance < 1f) chance *= 0.6f + 0.8f * Director.Dread;
            if (Random.value >= chance)
            {
                Plugin.Logger.LogInfo($"Flashlight figure: light on, nobody there. The chance was {chance * 100f:0.#}%.");
                return;
            }
        }
        if (!Put(out string why))
        {
            Reset();
            if (test) Director.Tell("Flashlight figure: " + why + " Try the light again somewhere else.");
            else Plugin.Logger.LogInfo("Flashlight figure: " + why);
            return;
        }
        _armed = false;
        _device = device;
        _pauseUntil = Raid.Clock + Pause;
        _seen = _unseen = _unlit = 0f;
        _stay = Random.Range(1.1f, 2f);
        Enter(State.Standing);
        Plugin.Logger.LogInfo($"Flashlight figure: {(_dark ? "a black one" : "a copy of you")} in the light, {_body.Where()}, dread {Director.Dread:0.00}{(test ? ", test" : "")}.");
        if (Plugin.JumpScares.Value) Audio.Play("appear", _body.Top, 0.45f, 4f, 50f, 0.85f, 1f);
        Director.Scare(0.04f);
    }

    // ---- The figure ----

    private bool _dark;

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
        float time = Raid.Clock - _since;
        if (_state == State.Fading)
        {
            float gone = Mathf.Clamp01(time / _fade);
            // One in the player's clothes turns black first.
            if (_dark) _body.Darken(1f, gone);
            else _body.Darken(Mathf.Clamp01(gone * 2.5f), Mathf.Clamp01((gone - 0.4f) / 0.6f));
            if (gone >= 1f) Reset();
            return;
        }

        // A flickering light is not one that is switched off.
        _unlit = Lit(_device) ? 0f : _unlit + Raid.Dt;
        if (_unlit > 0.2f)
        {
            // Nobody sees it go.
            Gone("the light went out");
            return;
        }
        if (_body.Watched())
        {
            _seen += Raid.Dt;
            _unseen = 0f;
        }
        else _unseen += Raid.Dt;
        // Its head tips over to one side, slowly.
        _body.Nod(Mathf.SmoothStep(4f, _roll, _seen / 1.8f), Down());

        if (Raid.Attacked) Fade(0.2f, "someone shot near you or you were hurt");
        else if (_unseen > 0.4f && _body.OffScreen()) Gone("you looked away");
        else if (_body.Distance() < 2.6f) Fade(0.2f, "you came close");
        else if (_seen > _stay) Fade(0.4f, "its time is up");
        else if (time > Longest) Fade(0.6f, "you lost sight of it");
    }

    private float Down()
    {
        float up = _body.Top.y - Raid.Camera.transform.position.y;
        return Mathf.Clamp(up / Mathf.Max(1f, _body.Distance()), -0.6f, 0.6f);
    }

    private void Gone(string why)
    {
        Plugin.Logger.LogInfo($"Flashlight figure: gone, {why}. Seen for {_seen:0.0} s.");
        Reset();
    }

    private void Fade(float seconds, string why)
    {
        Plugin.Logger.LogInfo($"Flashlight figure: fades, {why}. Seen for {_seen:0.0} s.");
        _fade = seconds;
        _body.Eyes(false);
        Enter(State.Fading);
    }

    /// <summary>On the floor in the middle of the view, where the light falls.</summary>
    private bool Put(out string why)
    {
        var eye = Raid.Camera.transform.position;
        // Closer than this is a jump scare.
        float least = Plugin.JumpScares.Value ? Nearest : 5.5f, wish = Random.Range(least + 0.5f, 8.5f);
        var spots = new List<(Vector3 Feet, bool Backed, float Order)>();
        foreach (float side in new[] { 0f, -5f, 5f, -10f, 10f, -15f, 15f })
        {
            var way = Raid.Direction(side);
            for (float away = least; away <= 12f; away += 0.6f)
            {
                var over = Raid.Feet + Vector3.up * 1.3f + way * away;
                if (!Puddles.Floor(over, out var feet) || Mathf.Abs(feet.y - Raid.Feet.y) > 1.8f) continue;
                if (Raid.BotWithin(feet, 4f) || Raid.Hidden(eye, feet + Vector3.up * 1.7f) || Raid.Hidden(eye, feet + Vector3.up)) continue;
                bool free = true;
                foreach (float high in new[] { 0.42f, 0.8f, 1.2f, 1.6f })
                    free &= !Physics.CheckSphere(feet + Vector3.up * high, 0.26f, Raid.Solid, QueryTriggerInteraction.Ignore);
                if (!free) continue;
                var chest = feet + Vector3.up * 1.4f;
                bool backed = Raid.Hidden(chest, chest + (chest - eye).normalized * 6f);
                spots.Add((feet, backed, Mathf.Abs(away - wish) + Mathf.Abs(side) * 0.12f));
            }
        }
        if (spots.Count == 0)
        {
            why = "there is no free floor in front of you.";
            return false;
        }
        spots.Sort((a, b) => a.Order.CompareTo(b.Order));
        // A black one shows only against something the light falls on.
        _dark = spots[0].Backed && Random.value < 0.65f;
        _body = Dummy.Make("ParanormalBeamFigure", !_dark, _dark);
        _body.Hide();
        foreach (var (feet, backed, _) in spots)
        {
            if (_dark && !backed) continue;
            _body.Place(feet, Raid.Facing(feet), 6);
            if (!_body.Fits() || !_body.Watched()) continue;
            _roll = Random.Range(22f, 36f) * (Random.value < 0.5f ? -1f : 1f);
            _body.Nod(4f, Down());
            _body.Eyes(_dark);
            _body.Show();
            why = "";
            return true;
        }
        why = $"none of {spots.Count} places in front of you has room for it, or you are not looking there.";
        return false;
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

    /// <summary>A new raid.</summary>
    internal static void NewRaid()
    {
        _cameOn = null;
        _pressedAt = float.MinValue;
        if (_self == null) return;
        _self._armed = false;
        _self._pauseUntil = 0f;
    }

    protected override void Reset()
    {
        _state = State.Off;
        _device = null;
        _body?.Destroy();
        _body = null;
    }
}

/// <summary>What the game does when a flashlight is switched. None of these may ever stop it from doing so.</summary>
public static class BeamPatches
{
    internal static bool Works;
    private static bool _failed;

    public static void Weapon(EFT.Player.FirearmController __instance) => Try(() => BeamFigure.Pressed(__instance._player));

    public static void Helmet(EFT.Player __instance) => Try(() => BeamFigure.Pressed(__instance));

    public static void Before(TacticalComboVisualController __instance) => Try(() => BeamFigure.Before(__instance));

    public static void After(TacticalComboVisualController __instance) => Try(() => BeamFigure.After(__instance));

    private static void Try(Action what)
    {
        if (_failed) return;
        try { what(); }
        catch (Exception e)
        {
            _failed = true;
            Works = false;
            Plugin.Logger.LogError("Flashlight figure no longer notices the flashlight: " + e);
        }
    }
}

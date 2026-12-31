using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;

namespace Paranormal;

/// <summary>One kind of event. If it breaks, only this one is switched off.</summary>
internal abstract class Haunt
{
    internal abstract string Name { get; }
    protected abstract string About { get; }
    /// <summary>The dread it needs.</summary>
    protected virtual float MinDread => 0f;
    protected virtual float Weight => 1f;
    protected virtual float Cooldown => 90f;
    /// <summary>How much dread it uses up. 0.1 or more also earns a quiet spell.</summary>
    internal virtual float Relief => 0.03f;
    internal virtual bool Running => false;
    /// <summary>Running, and nothing else should start.</summary>
    internal virtual bool Busy => Running;

    /// <summary>It shows somebody, so nothing announces it: no crackle and no flicker, not even for the test key.</summary>
    internal virtual bool ShowsFigure => false;

    /// <summary>What it did, or why it could not.</summary>
    internal string Detail = "";

    private ConfigEntry<bool> _enabled;
    private bool _failed;
    private float _readyAt;

    internal void Bind(ConfigFile config) => _enabled = config.Bind("2. Events", Name, true, About);

    internal bool Enabled => _enabled.Value && !_failed;

    internal bool CanStart(float dread) =>
        _enabled.Value && !_failed && !Running && dread >= MinDread && Raid.Clock >= _readyAt;

    internal float Chance => Weight;

    internal bool Start(float power)
    {
        if (_failed)
        {
            Detail = "Switched off after an error, see the log.";
            return false;
        }
        if (Running)
        {
            Detail = "Still running from before.";
            return false;
        }
        try
        {
            Detail = "";
            if (!TryStart(power)) return false;
            _readyAt = Raid.Clock + Cooldown;
            return true;
        }
        catch (Exception e)
        {
            Fail(e);
            return false;
        }
    }

    internal void Tick()
    {
        if (_failed || !Running) return;
        try { Run(); }
        catch (Exception e) { Fail(e); }
    }

    private void Fail(Exception e)
    {
        _failed = true;
        Detail = "Switched off after an error, see the log.";
        Plugin.Logger.LogError($"{Name} is off until the game restarts: {e}");
        try { Stop(); }
        catch (Exception inner) { Plugin.Logger.LogError(inner); }
    }

    /// <summary>The raid is over: drop everything without touching it.</summary>
    internal void Forget()
    {
        _readyAt = 0f;
        Reset();
    }

    /// <summary>The test key while it runs. True if that meant something to it.</summary>
    internal virtual bool Poke() => false;

    protected abstract bool TryStart(float power);
    protected virtual void Run() { }
    /// <summary>End early and put things back.</summary>
    internal virtual void Stop() => Reset();
    protected virtual void Reset() { }
}

internal static class Haunts
{
    // Same order as TestChoice.
    internal static readonly Haunt[] All =
    {
        new Lights(), new Doors(), new Footsteps(), new Whispers(), new Screams(), new Blood(), new BloodTrail(),
        new Unseen(), new Paranoia(), new FalseDeath(), new WeepingCorpse(),
        new BlackFog(), new DeadLight(), new DeadRadio(), new DeadBodies(), new Speech(), new Visitor(), new Watcher(), new Laser(), new Backlight(), new Puddles(), new Burning(), new Possessed(), new Knocking(), new RedVision(), new Void(), new Leaner(), new Runner(), new Crawler(), new CeilingCrawler(), new Censor(), new Threshold(), new Surrounded(), new Surprise(), new BlackSky(), new BlackHands(), new Dripping(), new Floating(), new RedWater(), new BloodRain(), new CornerFigure(), new Treasure(), new Mannequins(), new BeamFigure(), new Peeper(), new LootFigure(), new ScopeFigure(),
    };

    private static Haunt _last;

    /// <summary>The test key is starting an event.</summary>
    internal static bool Testing;

    internal static bool Busy
    {
        get
        {
            foreach (var haunt in All)
                if (haunt.Busy) return true;
            return false;
        }
    }

    /// <summary>One of this kind is under way.</summary>
    internal static bool Now<T>() where T : Haunt => Array.Exists(All, haunt => haunt is T && haunt.Running);

    internal static bool OthersBusy(Haunt self) => Array.Exists(All, haunt => haunt != self && haunt.Busy);

    internal static void Bind(ConfigFile config)
    {
        foreach (var haunt in All) haunt.Bind(config);
    }

    internal static bool Allows<T>() where T : Haunt => Array.Exists(All, haunt => haunt is T && haunt.Enabled);

    /// <summary>One event as part of another, unless the player has switched it off.</summary>
    internal static void Also<T>(float power) where T : Haunt
    {
        foreach (var haunt in All)
            if (haunt is T && haunt.Enabled) haunt.Start(power);
    }

    internal static void Tick()
    {
        foreach (var haunt in All) haunt.Tick();
    }

    internal static void StopAll()
    {
        foreach (var haunt in All)
            if (haunt.Running) haunt.Stop();
    }

    internal static void ForgetAll()
    {
        foreach (var haunt in All) haunt.Forget();
        _last = null;
    }

    internal static bool AnyReady(float dread) => Array.Exists(All, haunt => haunt != _last && haunt.CanStart(dread));

    private static List<Haunt> Ready(float dread, bool figures = true)
    {
        var options = new List<Haunt>();
        foreach (var haunt in All)
            if (haunt != _last && (figures || !haunt.ShowsFigure) && haunt.CanStart(dread)) options.Add(haunt);
        return options;
    }

    private static int Draw(List<Haunt> options)
    {
        float total = 0f;
        foreach (var option in options) total += option.Chance;
        float roll = UnityEngine.Random.value * total;
        int index = 0;
        while (index < options.Count - 1 && (roll -= options[index].Chance) > 0f) index++;
        return index;
    }

    /// <summary>
    /// Picks an event at random. A figure starts at once, or another is picked if there is no place for it.
    /// Anything else is only returned as the next one, as it has to be announced first.
    /// </summary>
    internal static Haunt StartFigure(float dread, out Haunt next)
    {
        next = null;
        var options = Ready(dread);
        while (options.Count > 0)
        {
            int index = Draw(options);
            var pick = options[index];
            if (!pick.ShowsFigure)
            {
                next = pick;
                return null;
            }
            if (Begin(pick, dread)) return pick;
            options.RemoveAt(index);
        }
        return null;
    }

    private static bool Begin(Haunt pick, float dread)
    {
        if (!pick.Start(dread)) return false;
        _last = pick;
        Plugin.Logger.LogInfo($"{pick.Name} at dread {dread:0.00}. {pick.Detail}");
        return true;
    }

    /// <summary>Starts what was announced, or another at random if it finds nothing to work with. Never a figure.</summary>
    internal static Haunt StartOne(float dread, Haunt first)
    {
        var options = Ready(dread, false);
        while (options.Count > 0)
        {
            int index = first == null ? -1 : options.IndexOf(first);
            first = null;
            if (index < 0) index = Draw(options);

            var pick = options[index];
            if (Begin(pick, dread)) return pick;
            options.RemoveAt(index);
        }
        return null;
    }
}

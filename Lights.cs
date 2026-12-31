using System.Collections.Generic;
using EFT.Interactive;
using UnityEngine;
using State = EFT.Interactive.Turnable.EState;

namespace Paranormal;

/// <summary>
/// Lamps near the player stutter and buzz, and at higher dread some go out for a while with a pop.
/// The game's own flicker state is not used, because lamps that were never meant to flicker
/// have no flicker speed set. A switched lamp takes at least 0.1 s to fade: it is first
/// TurningOff or TurningOn, and only then Off or On.
/// </summary>
internal sealed class Lights : Haunt
{
    internal override string Name => "Lights";
    protected override string About => "Lamps near you flicker and buzz, and sometimes go out for a while.";
    protected override float Weight => 1.4f;
    protected override float Cooldown => 60f;

    private const float Range = 22f;

    /// <summary>Only the closest few are heard, or a row of lamps would be one big noise.</summary>
    private const int Heard = 2;

    private enum Phase { Waiting, Flicker, Dark, Returning }

    private sealed class Victim
    {
        internal LampController Lamp;
        internal Phase Phase;
        internal float PhaseEnds, DarkFor;
        /// <summary>What the mod last switched it to.</summary>
        internal bool Lit = true;
        internal float SwitchedAt, Hold;
        internal Vector3 At;
        internal bool Heard;
        internal AudioSource Buzz;
        internal float NextFlick;
    }

    private readonly List<Victim> _victims = new();
    private int _restored, _lost;

    internal override bool Running => _victims.Count > 0;
    /// <summary>Other things may happen while the lamps are merely out.</summary>
    internal override bool Busy => _victims.Exists(v => v.Phase != Phase.Dark);

    protected override bool TryStart(float power)
    {
        // Lamps in the player's line of sight first, then hidden ones. Among those, the ones they are walking towards.
        var focus = Raid.Head + Raid.Direction(0f) * 6f;
        var near = new List<(LampController Lamp, Vector3 Bulb, bool Hidden, float Distance)>();
        foreach (var (lamp, at) in Raid.Lamps)
        {
            if ((at - Raid.Head).sqrMagnitude > Range * Range) continue;
            if (!lamp || !lamp.isActiveAndEnabled || !lamp.Enabled || lamp.LampState != State.On) continue;
            var bulb = Bulb(lamp, at);
            bool hidden = Raid.Blocked(Raid.Head, Vector3.MoveTowards(bulb, Raid.Head, Housing));
            near.Add((lamp, bulb, hidden, Vector3.Distance(bulb, focus)));
        }
        if (near.Count == 0)
        {
            Detail = $"No lit lamp within {Range:0} m.";
            return false;
        }
        _restored = _lost = 0;
        near.Sort((a, b) => a.Hidden != b.Hidden ? a.Hidden.CompareTo(b.Hidden) : a.Distance.CompareTo(b.Distance));

        int count = Mathf.Min(near.Count, 1 + Mathf.RoundToInt(power * 7f));
        bool goOut = power > 0.3f && Random.value < 0.35f + power * 0.4f;
        float dark = Random.Range(15f, 30f) + power * 30f;
        int seen = 0;
        for (int i = 0; i < count; i++)
        {
            if (!near[i].Hidden) seen++;
            _victims.Add(new Victim
            {
                Lamp = near[i].Lamp,
                At = near[i].Bulb,
                Heard = i < Heard,
                // Spreads outwards from the first lamp.
                PhaseEnds = Raid.Clock + i * Random.Range(0.1f, 0.35f),
                DarkFor = goOut ? dark + Random.Range(0f, 4f) : 0f,
            });
        }
        Detail = $"{count} of {near.Count} lamps, {seen} in sight" + (goOut ? $", then dark for {dark:0} s." : ".");
        return true;
    }

    protected override void Run()
    {
        for (int i = _victims.Count - 1; i >= 0; i--)
        {
            var victim = _victims[i];
            // Shot out, blown up or switched by something else: no longer ours.
            if (!Ours(victim))
            {
                Quiet(victim);
                _victims.RemoveAt(i);
                _lost++;
                Report();
                continue;
            }
            bool over = Raid.Clock >= victim.PhaseEnds;
            switch (victim.Phase)
            {
                case Phase.Waiting:
                    if (over) Enter(victim, Phase.Flicker, Random.Range(1.5f, 4f));
                    break;
                case Phase.Flicker:
                    if (!over) Flicker(victim);
                    else if (victim.DarkFor > 0f)
                    {
                        Switch(victim, false, 0f);
                        if (victim.Heard) Audio.Play("pop", victim.At, 0.75f, 3.5f, 60f, 1f, Housing);
                        Enter(victim, Phase.Dark, victim.DarkFor);
                    }
                    else Restore(i);
                    break;
                case Phase.Dark:
                    if (over) Enter(victim, Phase.Returning, Random.Range(0.6f, 1.5f));
                    break;
                case Phase.Returning:
                    if (over) Restore(i);
                    else Flicker(victim);
                    break;
            }
        }
    }

    private static void Enter(Victim victim, Phase phase, float seconds)
    {
        victim.Phase = phase;
        victim.PhaseEnds = Raid.Clock + seconds;
        victim.Hold = 0f;
        Quiet(victim);
        if (victim.Heard && phase is Phase.Flicker or Phase.Returning) victim.Buzz = Audio.Loop("buzz", victim.At, 0.5f, 2.5f, 30f, Housing);
    }

    private static void Flicker(Victim victim)
    {
        // Let the last switch take effect first. Slow lamps are cut short and only dim.
        float since = Raid.Clock - victim.SwitchedAt;
        bool settled = victim.Lamp.LampState == (victim.Lit ? State.On : State.Off);
        if (!settled && since < 0.5f) return;
        if (since < victim.Hold) return;
        bool lit = victim.Lit;
        // Short blackouts, uneven spells of light. Counted from the switch, fade included.
        Switch(victim, !lit, lit ? Random.Range(0.1f, 0.22f) : Random.Range(0.1f, 0.5f));
        // The click of the tube catching again, but not on every one of the quick flips.
        if (!lit && victim.Heard && Raid.Clock >= victim.NextFlick)
        {
            victim.NextFlick = Raid.Clock + Random.Range(0.2f, 0.5f);
            Audio.Play("flick", victim.At, 0.5f, 2.5f, 30f, 1f, Housing);
        }
    }

    private static void Switch(Victim victim, bool lit, float hold)
    {
        victim.Lamp.Switch(lit ? State.On : State.Off);
        victim.Lit = lit;
        victim.SwitchedAt = Raid.Clock;
        victim.Hold = hold;
    }

    /// <summary>Is the lamp still doing what the mod told it to?</summary>
    private static bool Ours(Victim victim)
    {
        if (!victim.Lamp) return false;
        var state = victim.Lamp.LampState;
        return victim.Lit ? state is State.On or State.TurningOn : state is State.Off or State.TurningOff;
    }

    /// <summary>How far a lamp's housing may reach around its bulb without counting as a wall.</summary>
    private const float Housing = 1.2f;

    /// <summary>Where the light comes from. The lamp itself may be pinned inside the ceiling.</summary>
    private static Vector3 Bulb(LampController lamp, Vector3 fallback)
    {
        var lights = lamp.Lights;
        if (lights != null)
            foreach (var light in lights)
                if (light) return light.transform.position;
        return fallback;
    }

    private void Report()
    {
        if (_victims.Count == 0)
            Plugin.Logger.LogInfo($"Lights are over: {_restored} lamps back on{(_lost > 0 ? $", {_lost} left alone because something else switched or broke them" : "")}.");
    }

    private static void Quiet(Victim victim)
    {
        Audio.FadeOut(victim.Buzz);
        victim.Buzz = null;
    }

    private void Restore(int index)
    {
        var victim = _victims[index];
        _victims.RemoveAt(index);
        Quiet(victim);
        if (Ours(victim))
        {
            if (!victim.Lit) victim.Lamp.Switch(State.On);
            _restored++;
        }
        else _lost++;
        Report();
    }

    internal override void Stop()
    {
        for (int i = _victims.Count - 1; i >= 0; i--) Restore(i);
    }

    protected override void Reset()
    {
        foreach (var victim in _victims) Quiet(victim);
        _victims.Clear();
    }
}

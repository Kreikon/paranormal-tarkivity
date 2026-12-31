using UnityEngine;

namespace Paranormal;

/// <summary>Raises and lowers dread, and decides when something happens.</summary>
internal static class Director
{
    /// <summary>0 = calm, 1 = terrified.</summary>
    internal static float Dread;

    // Dread from damage is DamageBase * (e^(damage / DamageScale) - 1): 20 = 0.02, 50 = 0.08, 100 = 0.26, 170 = 0.96.
    private const float DamageBase = 0.06f, DamageScale = 60f;
    /// <summary>Seconds until about a third of the damage taken still counts towards the next hit.</summary>
    private const float DamageMemory = 120f;

    private static float _nextEvent;
    private static float _wounds, _woundsAt;
    private static int _testIndex;
    private static bool _ready;
    /// <summary>When an event was announced that has not come yet.</summary>
    private static float _announced = float.MinValue;
    /// <summary>What was announced.</summary>
    private static Haunt _chosen;

    internal static void NewRaid()
    {
        Dread = _wounds = _woundsAt = 0f;
        _announced = float.MinValue;
        Omen.Stop();
        Smoking.NewRaid();
        Eating.NewRaid();
        Thermals.NewRaid();
        BeamFigure.NewRaid();
        LootFigure.NewRaid();
        ScopeFigure.NewRaid();
        _nextEvent = Random.Range(100f, 220f) / Plugin.Frequency.Value;
    }

    internal static void Tick()
    {
        Audio.Tick();
        if (!Raid.Update())
        {
            // The player died or left: put things back and let nothing play on.
            if (_ready)
            {
                Omen.Stop();
                Haunts.StopAll();
            }
            _ready = false;
            return;
        }
        _ready = true;

        Devices.Update();
        Unseen.Always();
        Haunts.Tick();
        Thermals.Tick();
        if (!Plugin.Enabled.Value)
        {
            Omen.Stop();
            Haunts.StopAll();
            return;
        }

        RedVision.Always();
        BeamFigure.Always();
        LootFigure.Always();
        ScopeFigure.Always();
        UpdateDread();
        Omen.Tick();
        if (Omen.Pending) return;
        if (TestPressed()) Test();

        if (Omen.Pending || Raid.Clock < _nextEvent) return;
        // Leave fights alone, and let one event finish before the next.
        if (Raid.InFight || Haunts.Busy)
        {
            _nextEvent = Raid.Clock + 10f;
            return;
        }

        if (!Haunts.AnyReady(Dread))
        {
            _nextEvent = Raid.Clock + 12f;
            return;
        }
        // One announcement is enough if the event needs a few more tries.
        if (Raid.Clock - _announced < 20f)
        {
            StartNext();
            return;
        }
        // Figures come without any warning.
        var figure = Haunts.StartFigure(Dread, out _chosen);
        if (figure != null)
        {
            Begun(figure);
            return;
        }
        if (_chosen == null)
        {
            _nextEvent = Raid.Clock + 12f;
            return;
        }
        _announced = Raid.Clock;
        Omen.Begin(StartNext);
    }

    private static void StartNext()
    {
        if (Raid.InFight || Haunts.Busy)
        {
            _nextEvent = Raid.Clock + 10f;
            return;
        }
        var haunt = Haunts.StartOne(Dread, _chosen);
        _chosen = null;
        if (haunt == null)
        {
            // Nothing suitable here, such as no lamps or doors nearby. Soon again, then after a while.
            _nextEvent = Raid.Clock + (Raid.Clock - _announced < 12f ? 2f : 40f);
            return;
        }
        Begun(haunt);
    }

    /// <summary>When the next one comes, and how much dread this one uses up.</summary>
    private static void Begun(Haunt haunt)
    {
        _announced = float.MinValue;
        float gap = Gap();
        if (haunt.Relief >= 0.1f) gap += Random.Range(40f, 100f) / Plugin.Frequency.Value;
        _nextEvent = Raid.Clock + gap;
        Dread = Mathf.Max(Floor, Dread - haunt.Relief);
    }

    private static float Gap() => Mathf.Lerp(200f, 55f, Dread) * Random.Range(0.6f, 1.6f) / Plugin.Frequency.Value;

    /// <summary>
    /// The player lost health. Every hit adds to the recent ones, so the more they have already
    /// taken, the more the next one is worth.
    /// </summary>
    internal static void Hurt(float damage)
    {
        if (!Plugin.Enabled.Value) return;
        float before = _wounds * Mathf.Exp((_woundsAt - Raid.Clock) / DamageMemory);
        _wounds = Mathf.Min(before + damage, 500f);
        _woundsAt = Raid.Clock;
        float gain = DamageBase * (Mathf.Exp(_wounds / DamageScale) - Mathf.Exp(before / DamageScale)) * Plugin.DamageDread.Value;
        float old = Dread;
        Dread = Mathf.Min(1f, Dread + gain);
        // The time to the next event was drawn for a calmer player.
        if (Dread - old >= 0.05f) _nextEvent = Mathf.Min(_nextEvent, Raid.Clock + Gap());
        // Not for every drop of a bleeding wound.
        if (damage >= 8f) Plugin.Logger.LogInfo($"Hurt: {damage:0} damage, {_wounds:0} recently. Dread {old:0.00} to {Dread:0.00}.");
    }

    /// <summary>Something frightening happened.</summary>
    internal static void Scare(float amount) => Dread = Mathf.Min(1f, Dread + amount);

    /// <summary>Even a calm daylight raid slowly becomes a little uneasy.</summary>
    private static float Floor => Mathf.Min(0.35f, Raid.Clock / 60f * 0.012f * Plugin.DreadSpeed.Value);

    private static void UpdateDread()
    {
        float perMinute = 0.01f;
        if (Raid.Night) perMinute += 0.02f;
        else if (!Raid.Indoors) perMinute -= 0.035f;
        if (Raid.Indoors) perMinute += 0.02f;
        if (Raid.NearestBot > 60f) perMinute += 0.01f;
        if (Raid.NearCorpse) perMinute += 0.02f;
        // Nothing eerie about a firefight, but it does not calm anyone down either.
        if (Raid.InFight) perMinute = 0f;
        // A cigarette calms, and nothing but wounds and frights adds to dread while it burns.
        float calm = Smoking.Calm();
        if (calm > 0f) perMinute = Mathf.Min(perMinute, 0f);
        Dread = Mathf.Clamp(Dread + (perMinute / 60f * Plugin.DreadSpeed.Value - calm) * Raid.Dt - Eating.Calm(), Floor, 1f);
    }

    private static bool TestPressed()
    {
        var key = Plugin.TestKey.Value;
        if (key.MainKey == KeyCode.None || !Input.GetKeyDown(key.MainKey)) return false;
        foreach (var modifier in key.Modifiers)
            if (!Input.GetKey(modifier)) return false;
        return true;
    }

    private static void Test()
    {
        Haunt haunt;
        if (Plugin.TestEvent.Value == TestChoice.Next) haunt = Haunts.All[_testIndex++ % Haunts.All.Length];
        else haunt = Haunts.All[(int)Plugin.TestEvent.Value - 1];
        bool poked;
        Haunts.Testing = true;
        try { poked = haunt.Poke(); }
        finally { Haunts.Testing = false; }
        // What is already running needs no announcement.
        if (poked) Tell(haunt.Name + ": " + haunt.Detail);
        else if (haunt.Running || haunt.ShowsFigure) TestStart(haunt);
        else Omen.Begin(() => TestStart(haunt));
    }

    private static void TestStart(Haunt haunt)
    {
        bool started;
        Haunts.Testing = true;
        try { started = haunt.Start(Plugin.TestDread.Value); }
        finally { Haunts.Testing = false; }
        Tell($"{haunt.Name}: {(started ? "started. " : "not started. ")}{haunt.Detail}");
    }

    internal static void Tell(string message)
    {
        Plugin.Logger.LogInfo("Test. " + message);
        if (Plugin.ShowMessages.Value) EFT.Communications.NotificationManager.DisplayWarningNotification(message, EFT.Communications.ENotificationDurationType.Default);
    }

    internal static string Status() =>
        $"Dread {Dread:0.00}  next event {Mathf.Max(0f, _nextEvent - Raid.Clock):0} s  " +
        (Raid.Night ? "night " : "day ") + (Raid.Indoors ? "indoors " : "outdoors ") +
        (Raid.NearCorpse ? "corpse " : "") + (Smoking.Lit ? "smoking " : "") + (Eating.Now ? "eating " : "") + (Raid.InFight ? "FIGHT" : "");
}

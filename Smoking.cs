using System;
using System.Reflection;
using BepInEx.Configuration;
using BepInEx.Unity.IL2CPP;
using Object = UnityEngine.Object;

namespace Paranormal;

/// <summary>
/// With the Smoker mod installed, a cigarette calms the player for as long as it burns. Smoker offers no
/// interface for this, so its own fields are read. If they ever change, only this stops working.
/// </summary>
internal static class Smoking
{
    private const string Guid = "com.mybutthasarash.smoker";
    private const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    /// <summary>It may change over between the hand and the lips, which takes a moment.</summary>
    private const float Grace = 2f;

    private static bool _looked, _works;
    private static FieldInfo _armed, _lowered, _loweredLit;
    private static PropertyInfo _armedLit, _loweredSmoking;
    private static ConfigEntry<float> _seconds;
    private static float _nextLook, _litAt, _since, _dreadBefore;

    /// <summary>The player's own cigarette burns.</summary>
    internal static bool Lit { get; private set; }

    internal static void NewRaid()
    {
        Lit = false;
        _nextLook = 0f;
        _litAt = float.MinValue;
    }

    /// <summary>How much dread it takes away each second. 0 = no cigarette.</summary>
    internal static float Calm()
    {
        if (Plugin.SmokingCalm.Value <= 0f)
        {
            Lit = false;
            return 0f;
        }
        if (Raid.Clock >= _nextLook)
        {
            _nextLook = Raid.Clock + 0.25f;
            if (Burns()) _litAt = Raid.Clock;
            bool lit = Raid.Clock - _litAt < Grace;
            if (lit != Lit)
            {
                Lit = lit;
                if (lit)
                {
                    _since = Raid.Clock;
                    _dreadBefore = Director.Dread;
                    Plugin.Logger.LogInfo($"Smoking: lit at dread {Director.Dread:0.00}. A whole one takes {Plugin.SmokingCalm.Value:0.00} away in {Seconds:0} s.");
                }
                else Plugin.Logger.LogInfo($"Smoking: over after {Raid.Clock - _since:0} s, dread {_dreadBefore:0.00} to {Director.Dread:0.00}.");
            }
        }
        return Lit ? Plugin.SmokingCalm.Value / Seconds : 0f;
    }

    /// <summary>How long a cigarette burns. At 0, Smoker uses the few seconds that the pack takes.</summary>
    private static float Seconds => _seconds == null ? 300f : _seconds.Value <= 0f ? 7.4f : Math.Max(5f, _seconds.Value);

    private static bool Burns()
    {
        if (!_looked) Look();
        if (!_works) return false;
        try
        {
            // Weapon up: in the lips. Weapon away: in the hand.
            var armed = _armed.GetValue(null);
            if (Exists(armed) && (bool)_armedLit.GetValue(armed)) return true;
            var lowered = _lowered.GetValue(null);
            return Exists(lowered) && (bool)_loweredSmoking.GetValue(lowered) && (bool)_loweredLit.GetValue(lowered);
        }
        catch (Exception e)
        {
            _works = false;
            Plugin.Logger.LogWarning("Smoking no longer calms you, as Smoker cannot be read: " + e.GetBaseException().Message);
            return false;
        }
    }

    private static bool Exists(object found) => found is Object thing && thing;

    private static void Look()
    {
        _looked = true;
        if (!IL2CPPChainloader.Instance.Plugins.TryGetValue(Guid, out var other) || other.Instance == null)
        {
            Plugin.Logger.LogInfo("Smoking: Smoker is not installed.");
            return;
        }
        try
        {
            var assembly = other.Instance.GetType().Assembly;
            var armed = assembly.GetType("Smoker.Client.ArmedSmoke");
            var lowered = assembly.GetType("Smoker.Client.SmokeEvents");
            _armed = armed?.GetField("Current", Any);
            _armedLit = armed?.GetProperty("PreviewLit", Any);
            _lowered = lowered?.GetField("Live", Any);
            _loweredSmoking = lowered?.GetProperty("SmokingNow", Any);
            _loweredLit = lowered?.GetField("_lit", Any);
            _works = _armed != null && _lowered != null && _armedLit?.PropertyType == typeof(bool) && _loweredSmoking?.PropertyType == typeof(bool) && _loweredLit?.FieldType == typeof(bool);
            if (other.Instance is BasePlugin plugin) plugin.Config.TryGetEntry("General", "Smoke duration (seconds)", out _seconds);
        }
        catch (Exception e) { Plugin.Logger.LogWarning("Smoking: " + e.GetBaseException().Message); }
        if (_works) Plugin.Logger.LogInfo($"Smoking: {other} found, a cigarette calms you.");
        else Plugin.Logger.LogWarning($"Smoking: {other} works differently, so a cigarette does not calm you.");
    }
}

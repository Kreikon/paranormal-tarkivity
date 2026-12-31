using System;
using EFT.InventoryLogic;

namespace Paranormal;

/// <summary>
/// Food and drink calm the player. The game takes what is eaten off the item bit by bit, so it is enough to
/// watch the one in the player's hands. How hungry or thirsty they are does not matter.
/// </summary>
internal static class Eating
{
    /// <summary>The last bit may be taken off just after the item has left the hands.</summary>
    private const float Grace = 1.5f;

    private static FoodDrinkComponent _meal;
    private static float _left, _whole, _eaten, _seenAt, _dreadBefore;
    private static bool _failed;

    /// <summary>Something is being eaten or drunk.</summary>
    internal static bool Now => _meal != null && _eaten > 0f;

    internal static void NewRaid() => _meal = null;

    /// <summary>How much dread was taken away since the last time.</summary>
    internal static float Calm()
    {
        if (_failed) return 0f;
        try { return Watch(); }
        catch (Exception e)
        {
            _failed = true;
            _meal = null;
            Plugin.Logger.LogWarning("Food and drink no longer calm you, as they cannot be read: " + e.Message);
            return 0f;
        }
    }

    private static float Watch()
    {
        if (Plugin.FoodCalm.Value <= 0f)
        {
            _meal = null;
            return 0f;
        }
        var hands = Raid.Player.HandsController;
        var held = hands ? hands.Item?.TryCast<FoodDrink>()?.FoodDrinkComponent : null;
        if (held != null)
        {
            if (_meal == null || _meal.Pointer != held.Pointer)
            {
                Finish();
                _meal = held;
                _left = held.HpPercent;
                _whole = Math.Max(1f, Math.Max(held.MaxResource, _left));
                _eaten = 0f;
                _dreadBefore = Director.Dread;
            }
            _seenAt = Raid.Clock;
        }
        if (_meal == null) return 0f;

        float left = _meal.HpPercent, bite = _left - left;
        _left = left;
        // It is rounded at the end, perhaps upwards. That is no meal.
        if (bite > 0f) _eaten += bite;
        if (Raid.Clock - _seenAt > Grace) Finish();
        return bite > 0f ? bite / _whole * Plugin.FoodCalm.Value : 0f;
    }

    private static void Finish()
    {
        if (_meal != null && _eaten > 0f) Plugin.Logger.LogInfo($"Food and drink: {_eaten:0.#} of {_whole:0.#} consumed, dread {_dreadBefore:0.00} to {Director.Dread:0.00}.");
        _meal = null;
    }
}

using System;
using System.Collections.Generic;
using EFT.UI;
using EFT.UI.SessionEnd;
using Il2CppInterop.Runtime;
using UnityEngine;

namespace Paranormal;

/// <summary>
/// The screen cuts to black, the player's death screen starts to appear, and then nothing has
/// happened. It shows a copy of that screen, so the game's own end of a raid is never involved.
/// </summary>
internal sealed class FalseDeath : Haunt
{
    internal override string Name => "False death";
    protected override string About => "You seem to die: black screen, silence, the death screen. A few seconds later you are back, unharmed. At most once per raid, never with enemies nearby.";
    protected override float MinDread => 0.75f;
    protected override float Weight => 0.7f;
    protected override float Cooldown => 100000f;
    internal override float Relief => 0.25f;
    internal override bool Running => _running;

    private const float Alone = 40f, TooClose = 20f;
    // Seconds: the panel starts to appear, is complete, and all is over.
    private const float Appears = 1.1f, Complete = 2.3f, Over = 3.7f;

    /// <summary>For the list of kills after the raid.</summary>
    internal sealed record Death(string Name, EFT.EPlayerSide Side, int Level, float Seconds, string Location);
    internal static Death Last;

    /// <summary>The screen is black, so nothing else should be drawn over it.</summary>
    internal static bool Dark;

    private bool _running;
    private float _start;
    private readonly List<AudioListener> _ears = new();
    private GameObject _panel;
    private CanvasGroup _fade;

    protected override bool TryStart(float power)
    {
        if (!Plugin.JumpScares.Value) return No("Jump scares are switched off.");
        if (Raid.InFight) return No("Not during a fight.");
        if (Raid.Leaving) return No("Not while you are at an extract.");
        if (Raid.NearestBot < Alone) return No($"Someone is {Raid.NearestBot:0} m away, and you could not see them.");
        var ui = MonoBehaviourSingleton<GameUI>.Instance;
        var model = ui ? ui.BattleUiPanelDeath : null;
        if (!model) return No("The death screen was not found.");

        var profile = Raid.Player.Profile;
        _panel = UnityEngine.Object.Instantiate(model.gameObject, Overlay.Root, false);
        _panel.name = "ParanormalDeath";
        var copy = _panel.GetComponent<BattleUIPanelDeath>();
        // Filled in by hand: the panel's own Show would also close the real extraction panel.
        copy._nickname.text = profile.Nickname;
        copy._time.text = $"{(int)Raid.Clock / 60 % 60:00}:{(int)Raid.Clock % 60:00}";
        copy._survivedPanel.SetActive(false);
        copy._leftPanel.SetActive(false);
        copy._missingPanel.SetActive(false);
        copy._runnerPanel.SetActive(false);
        copy._killedPanel.SetActive(true);
        _fade = copy._infoPanel;
        _fade.alpha = 0f;
        copy.enabled = false;
        _panel.SetActive(true);

        _running = true;
        _start = Time.unscaledTime;
        Overlay.Black(true);
        Dark = true;
        // Without ears there is no sound at all.
        foreach (var found in UnityEngine.Object.FindObjectsByType(Il2CppType.Of<AudioListener>(), FindObjectsInactive.Exclude))
        {
            var ear = found.TryCast<AudioListener>();
            if (!ear || !ear.enabled) continue;
            _ears.Add(ear);
            ear.enabled = false;
        }
        Last = new Death(profile.Nickname, profile.Side, profile.Info.Level, Raid.Clock, Raid.World.LocationId);
        Detail = $"You died, {_ears.Count} listener{(_ears.Count == 1 ? "" : "s")} silenced.";
        return true;
    }

    private bool No(string why)
    {
        Detail = why;
        return false;
    }

    protected override void Run()
    {
        // Give the player their eyes back at once if they need them.
        if (Raid.InFight || Raid.NearestBot < TooClose)
        {
            Plugin.Logger.LogInfo("False death: cut short, someone is near.");
            Stop();
            return;
        }
        float time = Time.unscaledTime - _start;
        if (_fade) _fade.alpha = Mathf.Clamp01((time - Appears) / (Complete - Appears));
        if (time < Over) return;

        Stop();
        Audio.Play("breath", Raid.Head + Raid.Behind(20f) * 0.8f, 0.9f, 2f, 20f, 0.88f);
        Haunts.Also<Blood>(0.7f);
    }

    protected override void Reset()
    {
        // Sight and sound first, whatever else may go wrong.
        Dark = _running = false;
        Overlay.Black(false);
        foreach (var ear in _ears)
            if (ear) ear.enabled = true;
        _ears.Clear();
        if (_panel) UnityEngine.Object.Destroy(_panel);
        _panel = null;
        _fade = null;
    }
}

/// <summary>After a false death, the list of kills at the end of the raid has the player on it too. Only on screen: nothing is saved.</summary>
public static class KillListPatch
{
    private static GameObject _row;

    public static void Postfix(SessionResultKillList __instance)
    {
        try
        {
            if (_row) UnityEngine.Object.Destroy(_row);
            _row = null;
            var death = FalseDeath.Last;
            if (death == null || !__instance._victimTemplate || !__instance._container) return;
            FalseDeath.Last = null;

            int number = __instance._container.GetComponentsInChildren<KillListVictim>().Length + 1;
            var row = UnityEngine.Object.Instantiate(__instance._victimTemplate, __instance._container);
            _row = row.gameObject;
            var time = new Il2CppSystem.TimeSpan((long)(death.Seconds * TimeSpan.TicksPerSecond));
            var victim = new EFT.VictimStats("", "", death.Name, death.Side, time, death.Level, EBodyPart.Head, "", default, 0f, EFT.WildSpawnType.assault, false)
            {
                Location = death.Location,
            };
            // Without a session it offers no profile or report buttons.
            row.Show(victim, true, number, null);
            _row.transform.SetAsLastSibling();
            if (__instance._noKillsObject) __instance._noKillsObject.SetActive(false);
            Plugin.Logger.LogInfo($"False death: added to the list of kills as number {number}.");
        }
        catch (Exception e)
        {
            Plugin.Logger.LogWarning("The list of kills stays as it is: " + e);
        }
    }
}

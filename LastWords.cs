using System;
using System.Text.RegularExpressions;
using EFT;
using EFT.UI;
using TMPro;
using UnityEngine;

namespace Paranormal;

/// <summary>
/// "Extraction in 5.3" reads "Dying in 5.3" in some raids. The number and the extract itself are
/// real. Not one of the other tricks, because those end when the player reaches an extract.
/// </summary>
internal static class LastWords
{
    private const float Chance = 0.5f;
    // Tags are passed over, so that only the words in front of the number are replaced.
    private static readonly Regex Words = new(@"(<[^>]*>)|(\p{L}[^<\d]*)"), Tags = new("<[^>]*>");

    internal static bool Armed;
    private static IntPtr _raid;
    private static string _start;
    private static bool _said, _failed;

    /// <summary>After the game has written its countdown, before it is drawn.</summary>
    internal static void Keep()
    {
        if (_failed || !Raid.Ready) return;
        try
        {
            if (_raid != Raid.World.Pointer)
            {
                _raid = Raid.World.Pointer;
                Armed = UnityEngine.Random.value < Chance;
                _said = false;
                _start = null;
            }
            if (!Armed || !Raid.Leaving || !Plugin.Enabled.Value || !Haunts.Allows<Paranoia>()) return;
            var ui = MonoBehaviourSingleton<GameUI>.Instance;
            if (!ui) return;

            // The same label also says what an extract asks for, which has to stay readable.
            _start ??= LocalizationExtensions.Localized(BattleUIPanelExitTrigger.EXTRACTION_TEXT_KEY, (string)null).Split('{')[0].Trim();
            if (_start.Length < 3) return;
            // The game has two panels that can count down to an extraction.
            if (ui.BattleUiPanelExitTrigger && ui.BattleUiPanelExitTrigger.isActiveAndEnabled) Twist(ui.BattleUiPanelExitTrigger._extractionLabel);
            if (ui.BattleUiPanelExtraction && ui.BattleUiPanelExtraction.isActiveAndEnabled) Twist(ui.BattleUiPanelExtraction._extractionLabel);
        }
        catch (Exception e)
        {
            _failed = true;
            Plugin.Logger.LogError($"Paranoia: \"Dying in\" is off until the game restarts: {e}");
        }
    }

    private static void Twist(TMP_Text label)
    {
        if (!label) return;
        string truth = label.text ?? "";
        if (!Tags.Replace(truth, "").TrimStart().StartsWith(_start, StringComparison.OrdinalIgnoreCase)) return;
        bool done = false;
        label.text = Words.Replace(truth, part =>
        {
            if (done || part.Groups[1].Success) return part.Value;
            done = true;
            return "Dying in ";
        });
        if (_said) return;
        _said = true;
        Plugin.Logger.LogInfo($"Paranoia: \"{Tags.Replace(truth, "")}\" reads \"{Tags.Replace(label.text, "")}\".");
    }
}

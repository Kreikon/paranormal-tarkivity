using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Paranormal;

/// <summary>
/// Changes what a label or picture of the game's own interface shows, and nothing behind it. The
/// game may redraw it at any time, so the lie is told again at the end of every frame, and the
/// latest true value is kept to put back.
/// </summary>
internal static class Lies
{
    private sealed class Words
    {
        internal TMP_Text Label;
        internal Func<string, string> Twist;
        internal string Told, True;
    }

    private sealed class Paint
    {
        internal Image Image;
        internal Color Told, True;
        internal bool Started;
    }

    private static readonly List<Words> Labels = new();
    private static readonly List<Paint> Images = new();

    /// <summary><paramref name="twist"/> gets the true text and returns what to show instead.</summary>
    internal static void Tell(TMP_Text label, Func<string, string> twist) => Labels.Add(new Words { Label = label, Twist = twist });

    internal static void Tell(Image image, Color colour) => Images.Add(new Paint { Image = image, Told = colour });

    /// <summary>After the game has updated its interface, before it is drawn.</summary>
    internal static void Keep()
    {
        for (int i = Labels.Count - 1; i >= 0; i--)
        {
            var lie = Labels[i];
            if (!lie.Label)
            {
                Labels.RemoveAt(i);
                continue;
            }
            string now = lie.Label.text ?? "";
            if (lie.Told == null || now != lie.Told) lie.True = now;
            lie.Told = lie.Twist(lie.True);
            if (lie.Told != now) lie.Label.text = lie.Told;
        }
        for (int i = Images.Count - 1; i >= 0; i--)
        {
            var lie = Images[i];
            if (!lie.Image)
            {
                Images.RemoveAt(i);
                continue;
            }
            var now = lie.Image.color;
            if (lie.Started && now == lie.Told) continue;
            lie.True = now;
            lie.Started = true;
            lie.Image.color = lie.Told;
        }
    }

    /// <summary>The truth again, unless the game has already put it back.</summary>
    internal static void End()
    {
        foreach (var lie in Labels)
            if (lie.Label && lie.Told != null && lie.Label.text == lie.Told) lie.Label.text = lie.True;
        foreach (var lie in Images)
            if (lie.Image && lie.Started && lie.Image.color == lie.Told) lie.Image.color = lie.True;
        Labels.Clear();
        Images.Clear();
    }
}

/// <summary>The mod's own layer over the whole screen: a subtitle, or complete darkness.</summary>
internal static class Overlay
{
    private static GameObject _object;
    private static Image _black;
    private static TextMeshProUGUI _subtitle;

    internal static Transform Root
    {
        get
        {
            if (!_object) Build();
            return _object.transform;
        }
    }

    internal static void Black(bool on)
    {
        if (!on && !_object) return;
        _ = Root;
        _black.enabled = on;
    }

    internal static void Subtitle(string text, float alpha)
    {
        if (text == null && !_object) return;
        _ = Root;
        _subtitle.enabled = text != null;
        if (text == null) return;
        if (_subtitle.text != text) _subtitle.text = text;
        _subtitle.alpha = alpha;
    }

    private static void Build()
    {
        _object = new GameObject("ParanormalOverlay");
        UnityEngine.Object.DontDestroyOnLoad(_object);
        var canvas = _object.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 30000;
        var scaler = _object.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 1f;
        var group = _object.AddComponent<CanvasGroup>();
        group.interactable = false;
        group.blocksRaycasts = false;

        var cover = new GameObject("Black");
        var area = cover.AddComponent<RectTransform>();
        area.SetParent(_object.transform, false);
        area.anchorMin = Vector2.zero;
        area.anchorMax = Vector2.one;
        area.offsetMin = area.offsetMax = Vector2.zero;
        _black = cover.AddComponent<Image>();
        _black.color = Color.black;
        _black.raycastTarget = false;
        _black.enabled = false;

        var line = new GameObject("Subtitle");
        var place = line.AddComponent<RectTransform>();
        place.SetParent(_object.transform, false);
        place.anchorMin = place.anchorMax = new Vector2(0.5f, 0f);
        place.pivot = new Vector2(0.5f, 0f);
        place.sizeDelta = new Vector2(1200f, 60f);
        place.anchoredPosition = new Vector2(0f, 150f);
        _subtitle = line.AddComponent<TextMeshProUGUI>();
        var font = FindFont();
        if (font) _subtitle.font = font;
        _subtitle.fontSize = 26f;
        _subtitle.color = new Color(0.9f, 0.89f, 0.84f);
        _subtitle.alignment = TextAlignmentOptions.Center;
        _subtitle.raycastTarget = false;
        _subtitle.enabled = false;
        Plugin.Logger.LogInfo($"Overlay built, typeface {(font ? font.name : "standard")}.");
    }

    /// <summary>The typeface of the game's own interface.</summary>
    internal static TMP_FontAsset FindFont()
    {
        // One of its labels knows best.
        var ui = MonoBehaviourSingleton<EFT.UI.GameUI>.Instance;
        var label = ui && ui.BattleUiPanelDeath ? ui.BattleUiPanelDeath._time : null;
        if (label && label.font) return label.font;
        TMP_FontAsset best = null;
        foreach (var font in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
        {
            if (!font || !font.name.StartsWith("Bender")) continue;
            if (font.name.Contains("Normal")) return font;
            if (!best || best.name.Contains("Italic")) best = font;
        }
        return best;
    }
}

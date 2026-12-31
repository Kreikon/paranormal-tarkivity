using System;
using System.Collections.Generic;
using System.Linq;
using EFT.UI;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>A radio crackles and the interface flickers just before an event, and as it begins. Not for figures.</summary>
internal static class Omen
{
    /// <summary>Seconds the interface goes on flickering once the event has begun.</summary>
    private const float After = 0.6f;

    private static Action _then;
    private static AudioSource _static;
    private static float _at, _until;

    /// <summary>Announced, but the event has not begun.</summary>
    internal static bool Pending => _then != null;

    /// <summary>Announces something, then does it.</summary>
    internal static void Begin(Action then)
    {
        Stop();
        if (!Plugin.Crackle.Value && !Plugin.Flicker.Value)
        {
            then();
            return;
        }
        float length = Random.Range(0.9f, 1.5f);
        _then = then;
        _at = Raid.Clock + length;
        _until = _at + After;
        if (Plugin.Crackle.Value)
        {
            // At the ear, as from the player's own radio.
            var ear = Raid.Head + Raid.Direction(Random.value < 0.5f ? 80f : -80f) * 0.3f;
            Audio.Play("glitch", ear, 0.3f, 2f, 10f);
            _static = Audio.Loop("static", ear, 0.35f, 2f, 10f);
        }
        if (Plugin.Flicker.Value) Hud.Begin();
    }

    internal static void Tick()
    {
        if (_until <= 0f) return;
        Hud.Flicker();
        if (_then != null && Raid.Clock >= _at)
        {
            var then = _then;
            _then = null;
            Hush();
            then();
        }
        if (Raid.Clock >= _until) Stop();
    }

    internal static void Stop()
    {
        _then = null;
        _until = 0f;
        Hush();
        Hud.End();
    }

    private static void Hush()
    {
        if (_static) Audio.FadeOut(_static);
        _static = null;
    }

    /// <summary>Dims parts of the game's interface, each on its own. Nothing on it is changed.</summary>
    private static class Hud
    {
        private sealed class Piece
        {
            internal CanvasRenderer Renderer;
            internal Color Told, True;
        }

        private sealed class Panel
        {
            internal readonly List<Piece> Pieces = new();
            internal float Next;
        }

        private static readonly List<Panel> Panels = new();
        private static bool _failed, _told;

        internal static void Begin()
        {
            if (_failed) return;
            try
            {
                var common = MonoBehaviourSingleton<CommonUI>.Instance;
                var battle = common ? common.EftBattleUIScreen : null;
                if (battle && battle.isActiveAndEnabled) Collect(battle.transform);
                var game = MonoBehaviourSingleton<GameUI>.Instance;
                if (game && game.isActiveAndEnabled) Collect(game.transform);
                if (_told) return;
                _told = true;
                Plugin.Logger.LogInfo($"The interface flickers in {Panels.Count} parts, {Panels.ConvertAll(panel => panel.Pieces.Count).Sum()} pieces.");
            }
            catch (Exception e) { Fail(e); }
        }

        /// <summary>One panel for each branch, starting where the first branches are.</summary>
        private static void Collect(Transform root)
        {
            var branches = new List<Transform>();
            while (true)
            {
                branches.Clear();
                for (int i = 0; i < root.childCount; i++)
                    if (root.GetChild(i) is { } child && child.gameObject.activeInHierarchy) branches.Add(child);
                if (branches.Count != 1) break;
                root = branches[0];
            }
            // A part without branches is a panel of its own.
            if (branches.Count == 0) branches.Add(root);
            foreach (var branch in branches)
            {
                var panel = new Panel();
                foreach (var renderer in branch.GetComponentsInChildren<CanvasRenderer>())
                {
                    var colour = renderer.GetColor();
                    panel.Pieces.Add(new Piece { Renderer = renderer, Told = colour, True = colour });
                }
                if (panel.Pieces.Count > 0) Panels.Add(panel);
            }
        }

        internal static void Flicker()
        {
            try
            {
                foreach (var panel in Panels)
                {
                    if (Raid.Clock < panel.Next) continue;
                    panel.Next = Raid.Clock + Random.Range(0.03f, 0.14f);
                    float roll = Random.value;
                    float strength = roll < 0.3f ? 0f : roll < 0.6f ? Random.Range(0.2f, 0.6f) : 1f;
                    foreach (var piece in panel.Pieces) Show(piece, strength);
                }
            }
            catch (Exception e) { Fail(e); }
        }

        private static void Show(Piece piece, float strength)
        {
            if (!piece.Renderer) return;
            // The game may be fading it at the same time.
            var now = piece.Renderer.GetColor();
            if (now != piece.Told) piece.True = now;
            piece.Told = piece.True;
            piece.Told.a *= strength;
            piece.Renderer.SetColor(piece.Told);
        }

        internal static void End()
        {
            try
            {
                foreach (var panel in Panels)
                foreach (var piece in panel.Pieces) Show(piece, 1f);
            }
            catch (Exception e) { Fail(e); }
            Panels.Clear();
        }

        private static void Fail(Exception e)
        {
            if (!_failed) Plugin.Logger.LogError($"The interface does not flicker until the game restarts: {e}");
            _failed = true;
            Panels.Clear();
        }
    }
}

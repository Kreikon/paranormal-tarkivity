using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace Paranormal;

/// <summary>
/// Makes figures white hot for every camera that looks through thermal vision, goggles or scope, and only for those.
/// Thermal vision reads the temperature that a material leaves next to the picture. Flat black leaves none, so each
/// figure has a second skin of the same kind as the player's clothes, and just before a camera draws one of the two
/// is switched off.
/// </summary>
internal static class Thermals
{
    /// <summary>One figure.</summary>
    internal sealed class Look
    {
        private readonly List<Renderer> _hot = new();
        private readonly List<Renderer>[] _usual;
        private readonly Material _skin;
        private bool _on;
        private float _set = -1f;

        /// <summary>From 0 = not there or gone cold, to 1 = white hot.</summary>
        internal float Warm;

        internal Look(Material skin, params List<Renderer>[] usual) => (_skin, _usual) = (skin, usual);

        /// <summary>The same shape as one of its usual renderers. Its materials are chosen here.</summary>
        internal void Add(Renderer renderer, Mesh mesh, int layer)
        {
            renderer.gameObject.layer = layer;
            var materials = new Il2CppReferenceArray<Material>(Mathf.Max(1, mesh.subMeshCount));
            for (int i = 0; i < materials.Length; i++) materials[i] = _skin;
            renderer.sharedMaterials = materials;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.enabled = false;
            _hot.Add(renderer);
        }

        /// <summary>Costs nothing while no thermal vision is on.</summary>
        internal void Refresh(bool wanted)
        {
            bool on = wanted && Warm > 0.02f;
            if (on != _on)
            {
                _on = on;
                foreach (var renderer in _hot)
                    if (renderer) renderer.enabled = on;
            }
            if (!on || Mathf.Abs(Warm - _set) < 0.004f) return;
            _set = Warm;
            var heat = Figure.Hot * Mathf.Clamp01(Warm);
            _skin.SetVector("_Temperature", heat);
            _skin.SetVector("_Temperature2", heat);
        }

        internal void Switch(bool thermal)
        {
            foreach (var renderer in _hot)
                if (renderer) renderer.forceRenderingOff = !thermal;
            foreach (var list in _usual)
                foreach (var renderer in list)
                    if (renderer) renderer.forceRenderingOff = thermal;
        }

        internal void Free()
        {
            if (_skin) UnityEngine.Object.Destroy(_skin);
        }
    }

    private static readonly List<Look> Looks = new();
    private static Material _pattern;
    private static bool _hooked, _failed, _missing, _thermal, _told;
    private static IntPtr _main, _scope;
    private static int _lastFrame = -100, _frames;

    /// <summary>Null if the game's clothes have no temperature. The figure then looks the same to every camera.</summary>
    internal static Look Make(params List<Renderer>[] usual)
    {
        if (_failed || _missing) return null;
        if (!_pattern) _pattern = Pattern();
        if (!_pattern)
        {
            _missing = true;
            Plugin.Logger.LogWarning("Thermal vision: the player's clothes have no temperature, so figures are not hot.");
            return null;
        }
        Hook();
        var skin = new Material(_pattern);
        if (skin.HasProperty("_MainTex")) skin.SetTexture("_MainTex", Texture2D.grayTexture);
        // The folds of someone else's clothes.
        if (skin.HasProperty("_BumpMap")) skin.SetTexture("_BumpMap", null);
        return new Look(skin, usual);
    }

    /// <summary>Once all of its renderers are there.</summary>
    internal static void Add(Look look)
    {
        if (look == null) return;
        Looks.Add(look);
        look.Switch(_thermal);
    }

    internal static void Remove(Look look)
    {
        if (look == null) return;
        Looks.Remove(look);
        look.Free();
    }

    private static Material Pattern()
    {
        foreach (var part in new[] { EFT.EBodyModelPart.Body, EFT.EBodyModelPart.Feet, EFT.EBodyModelPart.Head })
        {
            if (!Raid.Player.PlayerBody.BodySkins.TryGetValue(part, out var skin) || !skin || skin._lods == null) continue;
            foreach (var lod in skin._lods)
            {
                var renderer = lod ? lod.SkinnedMeshRenderer : null;
                if (!renderer) continue;
                foreach (var material in renderer.sharedMaterials)
                    if (material && material.HasProperty("_Temperature")) return material;
            }
        }
        return null;
    }

    /// <summary>Once per frame, after the figures have moved.</summary>
    internal static void Tick()
    {
        if (Looks.Count == 0 || _failed)
        {
            _frames = 0;
            return;
        }
        _main = Raid.Camera.Pointer;
        var scope = Devices.ScopeCamera;
        _scope = scope ? scope.Pointer : IntPtr.Zero;
        bool wanted = Devices.Goggles == Sight.Thermal || Devices.Scope == Sight.Thermal;
        foreach (var look in Looks) look.Refresh(wanted);

        // The game does not announce its cameras here: then only goggles count, as they cover the whole view.
        bool apart = Time.frameCount - _lastFrame <= 3;
        if (!apart) Switch(Devices.Goggles == Sight.Thermal);
        if (++_frames < 10 || _told || !wanted || !Looks.Exists(look => look.Warm > 0.5f)) return;
        _told = true;
        Plugin.Logger.LogInfo($"Thermal vision: figures are white hot in the {(Devices.Goggles == Sight.Thermal ? "goggles" : "scope")}, {_pattern.shader.name}, cameras {(apart ? "told apart" : "not told apart")}.");
    }

    internal static void NewRaid() => _told = false;

    private static void Hook()
    {
        if (_hooked) return;
        Camera.CameraCallback callback = (Action<Camera>)BeforeCamera;
        Camera.onPreCull = Camera.onPreCull == null
            ? callback
            : Il2CppSystem.Delegate.Combine(Camera.onPreCull, callback).Cast<Camera.CameraCallback>();
        _hooked = true;
    }

    /// <summary>Called for each camera, just before it decides what to draw.</summary>
    private static void BeforeCamera(Camera camera)
    {
        if (_failed || Looks.Count == 0) return;
        try
        {
            var pointer = camera.Pointer;
            bool main = pointer == _main;
            if (main) _lastFrame = Time.frameCount;
            Switch(main ? Devices.Goggles == Sight.Thermal : pointer == _scope && Devices.Scope == Sight.Thermal);
        }
        catch (Exception e)
        {
            _failed = true;
            Plugin.Logger.LogError("Figures are no longer hot in thermal vision: " + e);
            foreach (var look in Looks) look.Switch(false);
        }
    }

    private static void Switch(bool thermal)
    {
        if (thermal == _thermal) return;
        _thermal = thermal;
        foreach (var look in Looks) look.Switch(thermal);
    }
}

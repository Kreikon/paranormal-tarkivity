using System;
using System.Collections.Generic;
using System.Linq;
using EFT;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace Paranormal;

internal enum Sight { None, Night, Thermal }

/// <summary>Which night or thermal vision the player is looking through.</summary>
internal static class Devices
{
    /// <summary>Goggles cover the whole view, a scope only its own picture.</summary>
    internal static Sight Goggles, Scope;

    private static bool _failed;

    internal static bool On => Goggles != Sight.None || Scope != Sight.None;
    internal static Sight Best => Scope != Sight.None ? Scope : Goggles;

    internal static Camera ScopeCamera
    {
        get
        {
            var scopes = EFT.CameraControl.CameraManager.Instance?.OpticCameraManager;
            return scopes?.Camera;
        }
    }

    internal static void Update()
    {
        Goggles = Scope = Sight.None;
        if (_failed) return;
        try
        {
            var cameras = EFT.CameraControl.CameraManager.Instance;
            var effects = cameras?.EffectsController;
            if (effects != null)
            {
                if (effects.ThermalVision?.On == true) Goggles = Sight.Thermal;
                else if (effects.NightVision?.On == true) Goggles = Sight.Night;
            }

            var scopes = cameras?.OpticCameraManager;
            if (scopes == null || !scopes.CurrentOpticSight || !scopes.Camera || !scopes.Camera.isActiveAndEnabled) return;
            var animation = Raid.Player.ProceduralWeaponAnimation;
            if (!animation || !animation.IsAiming) return;
            if (scopes.ThermalVision?.On == true) Scope = Sight.Thermal;
            else if (scopes.NightVision?.On == true) Scope = Sight.Night;
        }
        catch (Exception e)
        {
            _failed = true;
            Goggles = Scope = Sight.None;
            Plugin.Logger.LogWarning("Night and thermal vision are not noticed, so the figure stays away: " + e);
        }
    }

    /// <summary>Thermal goggles, on the head or packed away.</summary>
    internal static bool CarriesThermalGoggles()
    {
        var items = EFT.InventoryLogic.ItemExtensions.GetAllItems(Raid.Player.Equipment);
        if (items == null) return false;
        var each = items.GetEnumerator();
        var step = each.Cast<Il2CppSystem.Collections.IEnumerator>();
        while (step.MoveNext())
            if (each.Current?.TryCast<EFT.InventoryLogic.ThermalVision>() != null) return true;
        return false;
    }

    /// <summary>Goggles, or a thermal or night scope, anywhere on the player.</summary>
    internal static bool Carried()
    {
        var items = EFT.InventoryLogic.ItemExtensions.GetAllItems(Raid.Player.Equipment);
        if (items == null) return false;
        var each = items.GetEnumerator();
        var step = each.Cast<Il2CppSystem.Collections.IEnumerator>();
        while (step.MoveNext())
            if (each.Current?.TryCast<EFT.InventoryLogic.SpecialScope>() != null) return true;
        return false;
    }
}

/// <summary>
/// A tall, thin, motionless body wearing the player's own clothes. It has no colliders, so nothing
/// in the game can touch or notice it. It sits on a layer of its own, which is hidden from every
/// camera except the ones looking through night or thermal vision.
/// </summary>
internal sealed class Figure
{
    internal static readonly Vector4 Hot = new(0.8f, 1f, 0.9f, 0f);

    private GameObject _root;
    private Transform _head;
    private Quaternion _headUpright;
    /// <summary>Where its eyes are, seen from its feet.</summary>
    private Vector3 _eyes;
    private readonly List<Renderer> _body = new(), _glow = new();
    private readonly List<Material> _skin = new(), _made = new();
    private Sight _shown = Sight.None;

    internal bool Alive => _root;
    internal Vector3 Feet => _root.transform.position;

    // ---- Who can see it ----

    private static int _layer = -1;
    private static bool _hooked, _hookFailed;
    private static IntPtr _mainCamera, _scopeCamera;
    private static int _lastFrame = -100;

    /// <summary>The cameras are being told apart. Until then it must not be drawn at all.</summary>
    internal static bool Guarded => Time.frameCount - _lastFrame <= 3;

    private static void Hook()
    {
        if (_hooked) return;
        foreach (int layer in new[] { 3, 6, 7, 31, 30, 29 })
        {
            if (!string.IsNullOrEmpty(LayerMask.LayerToName(layer))) continue;
            _layer = layer;
            break;
        }
        if (_layer < 0) throw new InvalidOperationException("Every layer is in use.");
        Camera.CameraCallback callback = (Action<Camera>)BeforeCamera;
        Camera.onPreCull = Camera.onPreCull == null
            ? callback
            : Il2CppSystem.Delegate.Combine(Camera.onPreCull, callback).Cast<Camera.CameraCallback>();
        _hooked = true;
    }

    /// <summary>Called for each camera, just before it decides what to draw.</summary>
    private static void BeforeCamera(Camera camera)
    {
        if (_hookFailed || _mainCamera == IntPtr.Zero) return;
        try
        {
            bool main = camera.Pointer == _mainCamera;
            bool sees = main ? Devices.Goggles != Sight.None : camera.Pointer == _scopeCamera && Devices.Scope != Sight.None;
            int mask = camera.cullingMask, wanted = sees ? mask | 1 << _layer : mask & ~(1 << _layer);
            if (mask != wanted) camera.cullingMask = wanted;
            if (main) _lastFrame = Time.frameCount;
        }
        catch (Exception e)
        {
            // Without this it could be seen by the naked eye, so Guarded now stays false.
            _hookFailed = true;
            Plugin.Logger.LogError("The figure is hidden for good: " + e);
        }
    }

    internal static void Watch()
    {
        _mainCamera = Raid.Camera.Pointer;
        var scope = Devices.ScopeCamera;
        _scopeCamera = scope ? scope.Pointer : IntPtr.Zero;
    }

    internal static void Unwatch() => _mainCamera = _scopeCamera = IntPtr.Zero;

    // ---- Making it ----

    internal static Figure Make(bool quiet = false)
    {
        Hook();
        var figure = new Figure { _quiet = quiet };
        try
        {
            figure.Build();
            return figure;
        }
        catch
        {
            figure.Destroy();
            throw;
        }
    }

    private void Build()
    {
        var body = BodyCopy.Make("ParanormalFigure", false);
        _root = body.Root;
        _head = body.Head;
        var (sources, bones, moves, copies, pelvis, space) = (body.Sources, body.RealBones, body.Moves, body.Bones, body.Pelvis, body.Space);
        Transform Bone(string name) => body.Bone(name);

        // The eyes sit a little below the crown and behind the nose, where the part's own size puts them.
        var eyes = _head.position + new Vector3(0f, 0.08f, 0.11f);
        int face = sources.FindIndex(s => s.Part == EBodyModelPart.Head);
        if (face >= 0)
        {
            var size = BodyCopy.Extent(sources[face].Renderer.sharedMesh, space.localToWorldMatrix * moves[face]);
            eyes.y = Mathf.Clamp(size.max.y - 0.12f, _head.position.y + 0.05f, _head.position.y + 0.12f);
            eyes.z = Mathf.Clamp(size.max.z - 0.012f, _head.position.z + 0.07f, _head.position.z + 0.16f);
        }
        eyes.x = _head.position.x;

        AddEyes(eyes);
        bool posed = Pose(copies, Bone);
        for (int i = 0; i < sources.Count; i++) AddPart(sources[i].Renderer, bones[i], copies, pelvis);

        // Taller and thinner than anyone.
        _root.transform.localScale = new Vector3(0.86f, 1.13f, 0.86f);
        _eyes = _root.transform.InverseTransformPoint(_eyeHolder.position);
        _eyes = Vector3.Scale(_eyes, _root.transform.localScale);
        _headUpright = _head.localRotation;
        Twitch();
        Apply(Sight.None);

        if (!_quiet) Plugin.Logger.LogInfo($"The figure is ready: {string.Join(", ", sources.Select(s => s.Renderer.sharedMesh.name))}; {copies.Count} bones, {body.Height:0.00} m before stretching, " +
                              $"arms {(posed ? "lowered" : "left as they were")}, eyes at {_eyes.y:0.00} m, layer {_layer}, shader {(_skin.Count > 0 ? _skin[0].shader.name : "none")}, body heat {_heat}.");
    }

    private string _heat = "unknown";
    /// <summary>One of many, which need not all be reported.</summary>
    private bool _quiet;
    private Transform _eyeHolder;

    /// <summary>Long arms hanging straight down, and a long neck.</summary>
    private bool Pose(Dictionary<string, Transform> bones, Func<string, Transform> bone)
    {
        _head.localPosition *= 1.2f;
        bool all = true;
        foreach (var (letter, way) in new[] { ("L", -1f), ("R", 1f) })
        {
            var upper = bone($"Base Human{letter}Upperarm");
            var fore = bone($"Base Human{letter}Forearm1") ?? bone($"Base Human{letter}Forearm");
            var palm = bone($"Base Human{letter}Palm");
            if (!upper || !fore || !palm)
            {
                all = false;
                continue;
            }
            foreach (var (name, part) in bones)
                if (name.StartsWith($"Base Human{letter}Forearm") || part == palm) part.localPosition *= 1.22f;
            upper.rotation = Quaternion.FromToRotation(fore.position - upper.position, new Vector3(way * 0.1f, -1f, 0.02f)) * upper.rotation;
            fore.rotation = Quaternion.FromToRotation(palm.position - fore.position, new Vector3(way * 0.02f, -1f, 0.1f)) * fore.rotation;
        }
        return all;
    }

    private void AddEyes(Vector3 at)
    {
        _eyeHolder = new GameObject("Eyes").transform;
        _eyeHolder.position = at;
        _eyeHolder.SetParent(_head, true);
        var shine = Flat(new Color(0.9f, 1f, 0.95f, 1f), 0.7f, 1f);
        foreach (float side in new[] { -0.032f, 0.032f })
        {
            var ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            var collider = ball.GetComponent<Collider>();
            if (collider) UnityEngine.Object.DestroyImmediate(collider);
            ball.transform.position = at + Vector3.right * side;
            ball.transform.localScale = Vector3.one * 0.02f;
            ball.transform.SetParent(_head, true);
            var renderer = ball.GetComponent<Renderer>();
            renderer.sharedMaterial = shine;
            Keep(renderer, _glow);
        }
    }

    private void AddPart(SkinnedMeshRenderer source, Il2CppReferenceArray<Transform> real, Dictionary<string, Transform> copies, Transform spare)
    {
        var bones = new Il2CppReferenceArray<Transform>(real.Length);
        for (int i = 0; i < real.Length; i++) bones[i] = real[i] ? copies[real[i].name] : spare;

        var originals = source.sharedMaterials;
        var skin = new Il2CppReferenceArray<Material>(originals.Length);
        for (int i = 0; i < originals.Length; i++)
        {
            if (!originals[i]) continue;
            var copy = new Material(originals[i]);
            if (copy.HasProperty("_Temperature")) _heat = copy.GetVector("_Temperature").ToString();
            if (copy.HasProperty("_MainTex")) copy.SetTexture("_MainTex", Texture2D.grayTexture);
            skin[i] = copy;
            _skin.Add(copy);
            _made.Add(copy);
        }
        _body.Add(Skinned(source.sharedMesh, bones, spare, skin));

        // A faint light of its own over the top, for when there is none to see it by.
        var glow = new Il2CppReferenceArray<Material>(Mathf.Max(1, source.sharedMesh.subMeshCount));
        var pale = Flat(new Color(0.9f, 1f, 0.95f, 1f), 0.06f, 0.5f);
        for (int i = 0; i < glow.Length; i++) glow[i] = pale;
        _glow.Add(Skinned(source.sharedMesh, bones, spare, glow));
        Heat();
    }

    private Renderer Skinned(Mesh mesh, Il2CppReferenceArray<Transform> bones, Transform root, Il2CppReferenceArray<Material> materials)
    {
        var holder = new GameObject(mesh.name);
        holder.transform.SetParent(_root.transform, false);
        var renderer = holder.AddComponent<SkinnedMeshRenderer>();
        renderer.sharedMesh = mesh;
        renderer.bones = bones;
        renderer.rootBone = root;
        renderer.sharedMaterials = materials;
        renderer.updateWhenOffscreen = true;
        Keep(renderer, null);
        return renderer;
    }

    private static void Keep(Renderer renderer, List<Renderer> list)
    {
        renderer.gameObject.layer = _layer;
        renderer.enabled = false;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.allowOcclusionWhenDynamic = false;
        list?.Add(renderer);
    }

    /// <summary>A plain colour that ignores the light around it.</summary>
    private Material Flat(Color colour, float strength, float cover)
    {
        var shader = Shader.Find("Sprites/Default");
        if (!shader) throw new InvalidOperationException("Shader Sprites/Default is missing.");
        var material = new Material(shader);
        colour *= Mathf.Min(strength * Plugin.FigureGlow.Value, 4f);
        colour.a = cover;
        material.color = colour;
        _made.Add(material);
        return material;
    }

    // ---- Using it ----

    internal void Place(Vector3 feet)
    {
        _root.transform.position = feet;
        Face();
    }

    /// <summary>Always turned to the player.</summary>
    internal void Face()
    {
        var to = Raid.Camera.transform.position - _root.transform.position;
        to.y = 0f;
        if (to.sqrMagnitude > 0.01f) _root.transform.rotation = Quaternion.LookRotation(to);
    }

    /// <summary>Eye to eye with the player, whatever they do.</summary>
    internal void Confront(float distance)
    {
        var eye = Raid.Camera.transform;
        var forward = eye.forward;
        forward.y = Mathf.Clamp(forward.y, -0.5f, 0.5f);
        var level = new Vector3(forward.x, 0f, forward.z);
        if (level.sqrMagnitude < 0.001f) return;
        var turned = Quaternion.LookRotation(-level);
        _root.transform.rotation = turned;
        _root.transform.position = eye.position + forward.normalized * distance - turned * _eyes;
    }

    /// <summary>The head jerks to another angle.</summary>
    internal void Twitch()
    {
        float tilt = UnityEngine.Random.Range(9f, 27f) * (UnityEngine.Random.value < 0.5f ? -1f : 1f);
        _head.localRotation = _headUpright;
        // Its own forward and right, wherever it is turned.
        _head.rotation = Quaternion.AngleAxis(tilt, _root.transform.forward) * Quaternion.AngleAxis(8f, _root.transform.right) * _head.rotation;
    }

    /// <summary>White in thermal vision.</summary>
    private void Heat()
    {
        foreach (var skin in _skin)
        {
            skin.SetVector("_Temperature", Hot);
            skin.SetVector("_Temperature2", Hot);
        }
    }

    internal void Show(Sight sight)
    {
        if (!Guarded) sight = Sight.None;
        if (sight != _shown) Apply(sight);
    }

    private void Apply(Sight sight)
    {
        _shown = sight;
        foreach (var renderer in _body) renderer.enabled = sight != Sight.None;
        foreach (var renderer in _glow) renderer.enabled = sight == Sight.Night;
    }

    internal void Destroy()
    {
        if (_root) UnityEngine.Object.Destroy(_root);
        foreach (var material in _made)
            if (material) UnityEngine.Object.Destroy(material);
        _made.Clear();
        _skin.Clear();
        _body.Clear();
        _glow.Clear();
        _root = null;
    }
}

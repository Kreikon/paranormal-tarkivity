using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using EFT;
using EFT.InventoryLogic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace Paranormal;

/// <summary>A piece of another body, and which of the player's bones it would hang on.</summary>
internal sealed record BodyPart(EBodyModelPart Part, SkinnedMeshRenderer Renderer, Il2CppReferenceArray<Transform> Bones);

/// <summary>
/// A second skeleton in the shape of the player's own, standing upright on its root and facing
/// along z, with the meshes that belong on it. What to draw them with is up to the user of it.
/// </summary>
internal sealed class BodyCopy
{
    private static readonly EBodyModelPart[] Parts = { EBodyModelPart.Body, EBodyModelPart.Feet, EBodyModelPart.Head };
    // Bones that two parts are likely to share, best first.
    private static readonly string[] Joints = { "Base HumanPelvis", "Base HumanSpine3", "Base HumanNeck", "Base HumanRibcage", "Base HumanHead" };

    // What is worn, but no weapons.
    private static readonly EquipmentSlot[] Worn =
    {
        EquipmentSlot.ArmorVest, EquipmentSlot.TacticalVest, EquipmentSlot.Backpack, EquipmentSlot.Headwear,
        EquipmentSlot.FaceCover, EquipmentSlot.Eyewear, EquipmentSlot.Earpiece, EquipmentSlot.ArmBand,
    };
    // Coarser versions for a distance, and things that are not solid.
    private static readonly Regex Unwanted = new("lod_?[1-9]|shadow|beam|flare|laser", RegexOptions.IgnoreCase);

    internal GameObject Root;
    internal Transform Space, Head, Pelvis;
    internal float Height;
    /// <summary>The one the player's body is on.</summary>
    internal int Layer;
    /// <summary>The body first, then clothing and gear that bends with it.</summary>
    internal readonly List<(EBodyModelPart Part, SkinnedMeshRenderer Renderer)> Sources = new();
    /// <summary>Gear that hangs on a single bone.</summary>
    internal readonly List<MeshRenderer> Stiff = new();
    internal readonly List<Il2CppReferenceArray<Transform>> RealBones = new();
    internal readonly List<Matrix4x4> Moves = new();
    internal readonly Dictionary<string, Transform> Bones = new(), Real = new();

    /// <summary>With other parts in place of the player's own, if there are any.</summary>
    internal static BodyCopy Make(string name, bool gear, List<BodyPart> instead = null)
    {
        var body = new BodyCopy();
        try
        {
            body.Build(name, gear, instead);
            return body;
        }
        catch
        {
            if (body.Root) UnityEngine.Object.Destroy(body.Root);
            foreach (var bone in body.Bones.Values)
                if (bone) UnityEngine.Object.Destroy(bone.gameObject);
            throw;
        }
    }

    /// <summary>By name, or the closest name that starts with it.</summary>
    internal Transform Bone(string name) => Bones.TryGetValue(name, out var bone)
        ? bone
        : Bones.Where(c => c.Key.StartsWith(name)).OrderBy(c => c.Key.Length).Select(c => c.Value).FirstOrDefault();

    private Transform Need(string name) => Bone(name) ?? throw new InvalidOperationException($"No bone {name} among {string.Join(", ", Bones.Keys)}");

    private void Build(string name, bool gear, List<BodyPart> instead)
    {
        var skins = Raid.Player.PlayerBody.BodySkins;
        var sources = Sources;
        foreach (var part in Parts)
        {
            if (!skins.TryGetValue(part, out var skin) || !skin || skin._lods == null) continue;
            foreach (var lod in skin._lods)
            {
                var renderer = lod ? lod.SkinnedMeshRenderer : null;
                if (!renderer || !renderer.sharedMesh || renderer.bones == null || renderer.bones.Length == 0) continue;
                sources.Add((part, renderer));
                break;
            }
        }
        if (sources.Count == 0) throw new InvalidOperationException("The player's body has no usable parts.");

        Layer = sources[0].Renderer.gameObject.layer;
        if (instead != null)
        {
            sources.Clear();
            foreach (var other in instead) sources.Add((other.Part, other.Renderer));
        }
        int own = sources.Count;
        if (gear && instead == null) AddWorn();

        // The pose each part was modelled in, brought into the space of the first part.
        var at = new Dictionary<string, Matrix4x4>();
        var real = Real;
        var bones = RealBones;
        var moves = Moves;
        for (int s = 0; s < sources.Count; s++)
        {
            var source = sources[s].Renderer;
            var list = instead != null ? instead[s].Bones : source.bones;
            var pose = ModelPose(source.sharedMesh, list);
            var move = Fit(at, real, list, pose);
            bones.Add(list);
            moves.Add(move);
            for (int i = 0; i < list.Length; i++)
            {
                if (!list[i] || at.ContainsKey(list[i].name)) continue;
                at[list[i].name] = move * pose[i];
                real[list[i].name] = list[i];
            }
        }

        Root = new GameObject(name);
        var space = Space = new GameObject("Space").transform;
        space.SetParent(Root.transform, false);

        var copies = Bones;
        foreach (var (bone, place) in at)
        {
            var copy = new GameObject(bone).transform;
            copy.position = place.GetPosition();
            copy.rotation = place.rotation;
            copy.localScale = place.lossyScale;
            copies[bone] = copy;
        }
        foreach (var (bone, copy) in copies)
        {
            var parent = real[bone].parent;
            while (parent && !copies.ContainsKey(parent.name)) parent = parent.parent;
            copy.SetParent(parent ? copies[parent.name] : space, true);
        }

        // Stand it upright on the origin, facing along z.
        Head = Need("Base HumanHead");
        var pelvis = Pelvis = Need("Base HumanPelvis");
        var up = (Head.position - pelvis.position).normalized;
        var side = Need("Base HumanRCalf").position - Need("Base HumanLCalf").position;
        side = (side - up * Vector3.Dot(side, up)).normalized;
        var turn = Quaternion.Inverse(Quaternion.LookRotation(Vector3.Cross(side, up), up));
        var toOrigin = Matrix4x4.Rotate(turn);
        var whole = Extent(sources[0].Renderer.sharedMesh, toOrigin * moves[0]);
        for (int i = 1; i < own; i++) whole.Encapsulate(Extent(sources[i].Renderer.sharedMesh, toOrigin * moves[i]));
        float scale = whole.size.y is > 1.3f and < 2.3f ? 1f : 1.8f / whole.size.y;
        var middle = turn * pelvis.position * scale;
        space.localRotation = turn;
        space.localScale = Vector3.one * scale;
        space.localPosition = new Vector3(-middle.x, -whole.min.y * scale, -middle.z);
        Height = whole.size.y * scale;
    }

    private void AddWorn()
    {
        var views = Raid.Player.PlayerBody.SlotViews;
        foreach (var slot in Worn)
        {
            try
            {
                if (views == null || !views.ContainsKey(slot)) continue;
                var model = views.GetByKey(slot)?.Model;
                if (!model) continue;
                foreach (var renderer in model.GetComponentsInChildren<Renderer>(false))
                {
                    if (!renderer || !renderer.enabled || Unwanted.IsMatch(renderer.name)) continue;
                    if (renderer.TryCast<SkinnedMeshRenderer>() is { } skin)
                    {
                        if (skin.sharedMesh && skin.bones != null && skin.bones.Length > 0) Sources.Add((EBodyModelPart.Body, skin));
                    }
                    else if (renderer.TryCast<MeshRenderer>() is { } stiff) Stiff.Add(stiff);
                }
            }
            catch (Exception e)
            {
                Plugin.Logger.LogWarning($"The copy of the player goes without {slot}: {e.Message}");
            }
        }
    }

    /// <summary>Each bone's place when the part was modelled, or now if the part does not say.</summary>
    private static Matrix4x4[] ModelPose(Mesh mesh, Il2CppReferenceArray<Transform> bones)
    {
        Il2CppStructArray<Matrix4x4> poses = null;
        try { poses = mesh.bindposes; }
        catch (Exception e) { Plugin.Logger.LogWarning($"{mesh.name} does not say how it was modelled, so the figure copies how you stand: {e.Message}"); }
        var result = new Matrix4x4[bones.Length];
        bool known = poses != null && poses.Length >= bones.Length;
        var toBody = Raid.Player.PlayerBody.transform.worldToLocalMatrix;
        for (int i = 0; i < result.Length; i++)
            result[i] = known ? poses[i].inverse : bones[i] ? toBody * bones[i].localToWorldMatrix : Matrix4x4.identity;
        return result;
    }

    /// <summary>How to move a part so it lines up with the ones before it.</summary>
    private static Matrix4x4 Fit(Dictionary<string, Matrix4x4> at, Dictionary<string, Transform> real, Il2CppReferenceArray<Transform> bones, Matrix4x4[] pose)
    {
        if (at.Count == 0) return Matrix4x4.identity;
        int best = -1, rank = int.MaxValue, any = -1;
        for (int i = 0; i < bones.Length; i++)
        {
            if (!bones[i]) continue;
            if (any < 0) any = i;
            if (!at.ContainsKey(bones[i].name)) continue;
            int place = Array.IndexOf(Joints, bones[i].name);
            if (place < 0) place = Joints.Length;
            if (place >= rank) continue;
            rank = place;
            best = i;
        }
        if (best >= 0) return at[bones[best].name] * pose[best].inverse;
        if (any < 0) return Matrix4x4.identity;
        // Nothing in common: use where the bones are on the player at this moment.
        string anchor = Joints.FirstOrDefault(at.ContainsKey) ?? at.Keys.First();
        return at[anchor] * real[anchor].worldToLocalMatrix * bones[any].localToWorldMatrix * pose[any].inverse;
    }

    internal static Bounds Extent(Mesh mesh, Matrix4x4 move)
    {
        var box = mesh.bounds;
        var result = new Bounds(move.MultiplyPoint3x4(box.center), Vector3.zero);
        for (int corner = 0; corner < 8; corner++)
            result.Encapsulate(move.MultiplyPoint3x4(box.center + Vector3.Scale(box.extents,
                new Vector3((corner & 1) == 0 ? -1f : 1f, (corner & 2) == 0 ? -1f : 1f, (corner & 4) == 0 ? -1f : 1f))));
        return result;
    }
}

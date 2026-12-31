using System;
using System.Collections.Generic;
using EFT.Communications;
using EFT.InventoryLogic;
using EFT.UI.DragAndDrop;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>
/// "Surprise." A corpse lies in the player's backpack, a different one each time if the map has several. It is only
/// drawn over free cells: the inventory never contains it, so nothing about it changes.
/// </summary>
internal sealed class Surprise : Haunt
{
    internal override string Name => "Surprise";
    protected override string About => "A message says only \"Surprise\". One of the map's corpses, picked at random, lies in your backpack, rig or pockets if there is room: 1x5 cells for a slim one, more for others. It is only drawn there: it takes up no space, weighs nothing and never touches your real inventory or your profile.";
    protected override float MinDread => 0.3f;
    protected override float Weight => 1f;
    protected override float Cooldown => 600f;
    internal override float Relief => 0.04f;
    internal override bool Running => _thing != null;
    internal override bool Busy => false;

    private const float Patience = 300f;
    private static readonly EquipmentSlot[] Places = { EquipmentSlot.Backpack, EquipmentSlot.TacticalVest, EquipmentSlot.Pockets };

    private sealed class Thing
    {
        /// <summary>In cells.</summary>
        internal int Long, Short;
        internal Portrait Portrait;
        internal Spot Spot;
        internal GameObject Object;
        internal RectTransform Area;
    }

    /// <summary>Free cells in one of the player's containers.</summary>
    private struct Spot
    {
        internal Grid Grid;
        internal int X, Y, Wide, High;
        internal string Where;
    }

    private Thing _thing;
    /// <summary>Not the same one twice in a row.</summary>
    private string _last;
    private bool _told, _open;
    private float _until, _seen, _nextLook;

    protected override bool TryStart(float power)
    {
        if (Raid.InFight)
        {
            Detail = "Not during a fight.";
            return false;
        }
        var kinds = Prop.Kinds();
        for (int i = kinds.Count - 1; i > 0; i--)
        {
            int k = Random.Range(0, i + 1);
            (kinds[i], kinds[k]) = (kinds[k], kinds[i]);
        }
        if (kinds.Count > 1 && kinds[0].Name == _last)
        {
            var again = kinds[0];
            kinds.RemoveAt(0);
            kinds.Add(again);
        }
        // The first one there is room for. Where the map has none, it is the player's own body.
        if (kinds.Count == 0) kinds.Add(null);
        foreach (var kind in kinds)
        {
            var (width, length) = Cells(kind);
            var thing = new Thing { Short = width, Long = length };
            if (!Find(thing, out thing.Spot)) continue;
            thing.Portrait = new Portrait(kind, width, length);
            _thing = thing;
            _last = kind?.Name;
            break;
        }
        if (_thing == null)
        {
            Detail = "There is no room for a corpse in your backpack, rig or pockets. The slimmest needs 1x5 free cells.";
            return false;
        }
        _told = _open = false;
        _seen = _nextLook = 0f;
        _until = Raid.Clock + Patience;
        Detail = $"A corpse, {_thing.Short}x{_thing.Long}, in your {_thing.Spot.Where}. Open your inventory.";
        return true;
    }

    /// <summary>The cells that come closest to its shape.</summary>
    private static (int Width, int Length) Cells(Prop.Kind kind)
    {
        if (kind == null || kind.Ratio < 0.32f) return (1, 5);
        var best = (Width: 2, Length: 5);
        foreach (var cells in new[] { (Width: 2, Length: 4), (Width: 3, Length: 5), (Width: 3, Length: 4) })
            if (Off(cells) < Off(best)) best = cells;
        return best;
        float Off((int Width, int Length) cells) => Mathf.Abs(Mathf.Log(kind.Ratio * cells.Length / cells.Width));
    }

    internal override bool Poke()
    {
        if (!Running) return false;
        Detail = "Open your inventory.";
        return true;
    }

    // ---- Where there is room ----

    private bool Find(Thing thing, out Spot spot)
    {
        foreach (var place in Places)
        {
            var bag = Raid.Player.Equipment?.GetSlot(place)?.ContainedItem?.TryCast<CompoundItem>();
            var grids = bag?.Grids;
            if (grids == null) continue;
            foreach (var grid in grids)
            {
                if (grid == null) continue;
                var taken = Taken(grid);
                string where = place == EquipmentSlot.Backpack ? "backpack" : place == EquipmentSlot.TacticalVest ? "rig" : "pockets";
                // Upright first, then lying.
                foreach (var (wide, high) in new[] { (thing.Short, thing.Long), (thing.Long, thing.Short) })
                    for (int y = 0; y + high <= taken.GetLength(1); y++)
                        for (int x = 0; x + wide <= taken.GetLength(0); x++)
                        {
                            spot = new Spot { Grid = grid, X = x, Y = y, Wide = wide, High = high, Where = where };
                            if (Free(taken, spot)) return true;
                        }
            }
        }
        spot = default;
        return false;
    }

    private static bool[,] Taken(Grid grid)
    {
        var taken = new bool[Mathf.Max(0, grid.GridWidth), Mathf.Max(0, grid.GridHeight)];
        var items = grid.ContainedItems;
        var list = items?.ItemsKeyList;
        for (int i = 0; list != null && i < list.Count; i++)
        {
            var item = list[i];
            var at = item == null ? null : items.GetLocation(item);
            if (at == null) continue;
            var size = item.CalculateCellSize();
            var (wide, high) = at.r == ItemRotation.Vertical ? (size.Y, size.X) : (size.X, size.Y);
            for (int x = Mathf.Max(0, at.x); x < at.x + wide && x < taken.GetLength(0); x++)
                for (int y = Mathf.Max(0, at.y); y < at.y + high && y < taken.GetLength(1); y++) taken[x, y] = true;
        }
        return taken;
    }

    private static bool Free(bool[,] taken, Spot spot)
    {
        if (spot.X + spot.Wide > taken.GetLength(0) || spot.Y + spot.High > taken.GetLength(1)) return false;
        for (int x = spot.X; x < spot.X + spot.Wide; x++)
            for (int y = spot.Y; y < spot.Y + spot.High; y++)
                if (taken[x, y]) return false;
        return true;
    }

    // ---- What happens ----

    protected override void Run()
    {
        if (!_told)
        {
            if (!_thing.Portrait.Ready()) return;
            _told = true;
            Announce();
            Plugin.Logger.LogInfo($"Surprise: the corpse is {_thing.Portrait.How}.");
            return;
        }
        // The pointer is there with the inventory, and with the menu, where there are no cells.
        bool pointer = Cursor.visible;
        if (!pointer)
        {
            if (!_open)
            {
                if (Raid.Clock > _until) Finish("you never looked", false);
                return;
            }
            _open = false;
            PutAway(_thing);
            if (_seen > 0.8f) Finish("you have seen it", true);
            return;
        }
        if (Time.unscaledTime >= _nextLook)
        {
            _nextLook = Time.unscaledTime + 0.25f;
            Arrange();
        }
        if (!_thing.Object || !_thing.Object.activeInHierarchy) return;
        if (Input.GetMouseButtonDown(0) && RectTransformUtility.RectangleContainsScreenPoint(_thing.Area, Input.mousePosition, null))
        {
            // Whoever wants to pick it up.
            Audio.Play("laugh", Raid.Head + Raid.Behind(20f) * 0.6f, 0.8f, 2f, 20f, 0.8f, 1f);
            Finish("you reached for it", false);
            return;
        }
        if (!_open)
        {
            _open = true;
            if (_seen <= 0f) Audio.Play("splat", Raid.Head + Raid.Direction(0f) * 0.5f, 0.35f, 1.5f, 12f, 0.8f, 1f);
        }
        _seen += Time.unscaledDeltaTime;
    }

    private static void Announce()
    {
        try { NotificationManager.DisplayMessageNotification("Surprise", ENotificationDurationType.Long, ENotificationIconType.Default, new Il2CppSystem.Nullable<Color>(), true); }
        catch (Exception e)
        {
            Plugin.Logger.LogWarning("Surprise: the plain message failed, so it comes as a warning: " + e.Message);
            NotificationManager.DisplayWarningNotification("Surprise", ENotificationDurationType.Long);
        }
    }

    /// <summary>Into the cells on the screen that belong to the containers. Moves over if something was put there.</summary>
    private void Arrange()
    {
        var thing = _thing;
        if (thing.Spot.Grid == null || !Free(Taken(thing.Spot.Grid), thing.Spot))
        {
            if (!Find(thing, out thing.Spot))
            {
                thing.Spot = default;
                PutAway(thing);
                return;
            }
            Plugin.Logger.LogInfo($"Surprise: it is somewhere else now, in your {thing.Spot.Where}.");
        }
        GridView view = null;
        foreach (var found in Object.FindObjectsByType(Il2CppType.Of<GridView>(), FindObjectsInactive.Exclude))
            if (found.TryCast<GridView>() is { } candidate && candidate.Grid != null && candidate.Grid.Pointer == thing.Spot.Grid.Pointer && candidate.isActiveAndEnabled) view = candidate;
        if (!view)
        {
            PutAway(thing);
            return;
        }
        if (!thing.Object) Build(thing);
        if (thing.Area.parent != view.transform)
        {
            thing.Area.SetParent(view.transform, false);
            thing.Object.SetActive(true);
            Plugin.Logger.LogInfo($"Surprise: it lies in your {thing.Spot.Where}, cell {thing.Spot.X + 1}, {thing.Spot.Y + 1}, {thing.Spot.Wide} x {thing.Spot.High}.");
        }
        Lay(thing);
    }

    private const float Cell = 63f;

    /// <summary>The same way the game puts its items there.</summary>
    private static void Lay(Thing thing)
    {
        var area = thing.Area;
        area.SetAsLastSibling();
        area.pivot = area.anchorMin = area.anchorMax = new Vector2(0f, 1f);
        area.localScale = Vector3.one;
        area.anchoredPosition = new Vector2(thing.Spot.X * Cell, -thing.Spot.Y * Cell);
        area.sizeDelta = new Vector2(thing.Spot.Wide * Cell + 1f, thing.Spot.High * Cell + 1f);
        var picture = area.GetChild(0).Cast<RectTransform>();
        bool lying = thing.Spot.Wide > thing.Spot.High;
        picture.sizeDelta = new Vector2(thing.Short * Cell - 4f, thing.Long * Cell - 4f);
        picture.localRotation = Quaternion.Euler(0f, 0f, lying ? 90f : 0f);
    }

    private static void Build(Thing thing)
    {
        thing.Object = new GameObject("ParanormalItem");
        var area = thing.Area = thing.Object.AddComponent<RectTransform>();
        var back = thing.Object.AddComponent<Image>();
        back.color = new Color(0.11f, 0.05f, 0.05f, 0.92f);
        back.raycastTarget = false;

        var picture = new GameObject("Picture");
        var frame = picture.AddComponent<RectTransform>();
        frame.SetParent(area, false);
        frame.anchorMin = frame.anchorMax = frame.pivot = new Vector2(0.5f, 0.5f);
        var image = picture.AddComponent<RawImage>();
        image.texture = thing.Portrait.Picture;
        image.raycastTarget = false;

        // The thin light frame that every item has.
        foreach (var (from, to) in new[] { (Vector2.zero, Vector2.right), (Vector2.up, Vector2.one), (Vector2.zero, Vector2.up), (Vector2.right, Vector2.one) })
        {
            var edge = new GameObject("Edge");
            var side = edge.AddComponent<RectTransform>();
            side.SetParent(area, false);
            side.anchorMin = from;
            side.anchorMax = to;
            // Inside the cells, or the window would cut it off at its rim.
            side.pivot = (from + to) * 0.5f;
            side.sizeDelta = from.y == to.y ? new Vector2(0f, 1f) : new Vector2(1f, 0f);
            side.anchoredPosition = Vector2.zero;
            var line1 = edge.AddComponent<Image>();
            line1.color = new Color(0.8f, 0.82f, 0.82f, 0.9f);
            line1.raycastTarget = false;
        }

        var label = new GameObject("Name");
        var line = label.AddComponent<RectTransform>();
        line.SetParent(area, false);
        line.anchorMin = new Vector2(0f, 1f);
        line.anchorMax = line.pivot = Vector2.one;
        line.sizeDelta = new Vector2(-6f, 16f);
        line.anchoredPosition = new Vector2(-3f, -1f);
        var text = label.AddComponent<TextMeshProUGUI>();
        if (Overlay.FindFont() is { } font && font) text.font = font;
        text.fontSize = 12f;
        text.color = new Color(0.78f, 0.78f, 0.74f);
        text.alignment = TextAlignmentOptions.TopRight;
        text.enableWordWrapping = false;
        text.overflowMode = TextOverflowModes.Truncate;
        text.raycastTarget = false;
        // The map's bodies are strangers, but the player's own has their name.
        text.text = thing.Portrait.Stranger ? "Corpse" : Raid.Player.Profile.Nickname;
        thing.Object.SetActive(false);
    }

    /// <summary>Out of the game's window, which it may use again for something else.</summary>
    private static void PutAway(Thing thing)
    {
        if (!thing.Object) return;
        thing.Object.SetActive(false);
        thing.Area.SetParent(null, false);
    }

    private void Finish(string why, bool breath)
    {
        Plugin.Logger.LogInfo($"Surprise: gone, {why}, looked at for {_seen:0.0} s.");
        if (breath && !Raid.InFight)
        {
            if (Plugin.JumpScares.Value) Audio.Play("breath", Raid.Head + Raid.Behind(20f) * 0.6f, 0.8f, 1.5f, 15f, 0.85f, 1f);
            Director.Scare(0.03f);
        }
        Reset();
    }

    protected override void Reset()
    {
        if (_thing == null) return;
        if (_thing.Object) Object.Destroy(_thing.Object);
        _thing.Portrait?.Destroy();
        _thing = null;
    }
}

/// <summary>
/// A picture of one of the corpses that belong to the map, or of the player's own body where the map has none,
/// pale as if dead. Taken far below the map by a camera of
/// its own. If the game's materials do not come out there, it is a black shape with pale eyes instead.
/// </summary>
internal sealed class Portrait
{
    internal Texture2D Picture;
    internal string How = "not drawn yet";

    private readonly int _wide, _high;
    private Dummy _body;
    private Prop _prop;
    private int _frames;

    /// <summary>It shows one of the map's corpses.</summary>
    internal bool Stranger { get; private set; }

    /// <summary>For so many cells.</summary>
    internal Portrait(Prop.Kind kind, int width, int length)
    {
        (_wide, _high) = (width * 126 - 8, length * 126 - 8);
        var at = Raid.Feet + Vector3.down * 250f;
        if (kind != null)
        {
            _prop = new Prop(kind, at);
            Stranger = true;
            return;
        }
        _body = Dummy.Make("ParanormalPortrait", true, cold: true);
        _body.Place(at, 0f, 12);
        _body.Show();
    }

    /// <summary>A few frames later, once its bones have moved the skin.</summary>
    internal bool Ready()
    {
        if (Picture) return true;
        if (++_frames < 4) return false;
        try { Take(); }
        finally
        {
            Clear();
        }
        return true;
    }

    private void Clear()
    {
        _body?.Destroy();
        _body = null;
        _prop?.Destroy();
        _prop = null;
    }

    private void Darken(float black, float gone)
    {
        if (_prop != null) _prop.Darken(black > 0f);
        else _body.Darken(black, gone);
    }

    private void Take()
    {
        var box = _prop?.Box ?? _body.Box();
        int layer = _prop?.Layer ?? _body.Layer;
        var holder = new GameObject("ParanormalCamera");
        var camera = holder.AddComponent<Camera>();
        camera.enabled = false;
        camera.orthographic = true;
        // The body may be squeezed a little to fit its cells.
        float tall = box.size.y * 1.03f;
        float broad = Mathf.Clamp(box.size.x * 1.04f, tall / 5.3f, tall / 3.6f);
        if (_prop != null)
        {
            // All of it, and squeezed by no more than this. What is left over stays empty.
            float cells = (float)_wide / _high;
            broad = Mathf.Max(box.size.x * 1.04f, tall * cells);
            tall = Mathf.Max(tall, broad / (cells * 1.4f));
        }
        camera.orthographicSize = tall * 0.5f;
        camera.aspect = broad / tall;
        camera.nearClipPlane = 0.05f;
        camera.farClipPlane = 8f;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.clear;
        camera.cullingMask = 1 << layer;
        camera.allowHDR = false;
        camera.allowMSAA = false;
        camera.useOcclusionCulling = false;
        holder.transform.SetPositionAndRotation(box.center + Vector3.forward * 3f, Quaternion.LookRotation(Vector3.back));

        var lamps = new List<GameObject>();
        foreach (var (from, strength) in new[] { (new Vector3(-1.4f, 1.6f, 2.2f), 2.2f), (new Vector3(1.8f, 0.2f, 1.6f), 0.9f) })
        {
            var lamp = new GameObject("ParanormalLamp");
            lamp.transform.position = box.center + from;
            var light = lamp.AddComponent<Light>();
            light.type = LightType.Point;
            light.range = 9f;
            light.intensity = strength;
            light.color = new Color(0.9f, 0.97f, 1f);
            light.shadows = LightShadows.None;
            light.cullingMask = 1 << layer;
            lamps.Add(lamp);
        }

        var made = new List<Material>();
        try
        {
            var plain = Shoot(camera);
            string first = Judge(plain, null);
            Darken(1f, 0.002f);
            var shape = Shoot(camera);
            first = Judge(plain, shape);
            Color32[] best = null;
            string second = "not tried";
            if (first == null)
            {
                best = plain;
                How = "drawn with its own materials";
            }
            else
            {
                // The plainest shader there is, lit by itself.
                var shader = Shader.Find("Legacy Shaders/VertexLit");
                if (!shader) second = "its shader is missing";
                else
                {
                    Darken(0f, 0f);
                    if (_prop != null) _prop.Repaint(shader, made);
                    else _body.Repaint(shader, made);
                    camera.renderingPath = RenderingPath.VertexLit;
                    var simple = Shoot(camera);
                    second = Judge(simple, shape);
                    if (second == null)
                    {
                        best = simple;
                        How = $"drawn plainly, as its own materials {first}";
                    }
                }
            }
            if (best == null) How = $"as a black shape, as its own materials {first} and the plain ones: {second}";
            if (_prop != null)
            {
                bool turned = HeadBelow(shape);
                if (turned)
                {
                    // Backwards is upside down.
                    Array.Reverse(shape);
                    if (best != null) Array.Reverse(best);
                }
                How += $", {_prop.About}{(turned ? ", turned head up" : "")}";
            }
            Finish(best, shape, camera);
        }
        finally
        {
            foreach (var lamp in lamps) Object.DestroyImmediate(lamp);
            Object.DestroyImmediate(holder);
            foreach (var material in made) Object.Destroy(material);
        }
    }

    /// <summary>Head, arms and trunk cover more than the legs do, so the head is where most of it is.</summary>
    private bool HeadBelow(Color32[] shape)
    {
        int first = -1, last = 0;
        float sum = 0f, count = 0f;
        for (int y = 0; y < _high; y++)
        {
            int row = 0;
            for (int x = 0; x < _wide; x++)
                if (shape[y * _wide + x].a >= 128) row++;
            if (row == 0) continue;
            if (first < 0) first = y;
            last = y;
            sum += (float)row * y;
            count += row;
        }
        return count > 0f && sum / count < (first + last) * 0.5f;
    }

    private Color32[] Shoot(Camera camera)
    {
        var target = RenderTexture.GetTemporary(_wide, _high, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        var before = RenderTexture.active;
        camera.targetTexture = target;
        camera.Render();
        camera.targetTexture = null;
        RenderTexture.active = target;
        var texture = new Texture2D(_wide, _high, TextureFormat.RGBA32, false);
        texture.ReadPixels(new Rect(0f, 0f, _wide, _high), 0, 0, false);
        RenderTexture.active = before;
        RenderTexture.ReleaseTemporary(target);
        Color32[] pixels = texture.GetPixels32();
        Object.Destroy(texture);
        return pixels;
    }

    private static float Light(Color32 c) => (0.3f * c.r + 0.59f * c.g + 0.11f * c.b) / 255f;

    /// <summary>What is wrong with a picture, or null.</summary>
    private static string Judge(Color32[] pixels, Color32[] shape)
    {
        if (shape == null) return null;
        int count = 0;
        float sum = 0f, squares = 0f;
        for (int i = 0; i < pixels.Length; i++)
        {
            if (shape[i].a < 128) continue;
            float light = Light(pixels[i]);
            count++;
            sum += light;
            squares += light * light;
        }
        if (count < pixels.Length / 20) return "show no body";
        float mean = sum / count, spread = Mathf.Sqrt(Mathf.Max(0f, squares / count - mean * mean));
        return mean < 0.03f ? "came out black" : mean > 0.93f ? "came out white" : spread < 0.015f ? "came out flat" : null;
    }

    /// <summary>Cuts it out along its shape, and takes the life out of its colours.</summary>
    private void Finish(Color32[] best, Color32[] shape, Camera camera)
    {
        var result = new Il2CppStructArray<Color32>(shape.Length);
        float lift = 1f;
        if (best != null)
        {
            float sum = 0f;
            int count = 0;
            for (int i = 0; i < best.Length; i++)
                if (shape[i].a >= 128)
                {
                    sum += Light(best[i]);
                    count++;
                }
            lift = Mathf.Clamp(0.36f / Mathf.Max(0.01f, sum / Mathf.Max(1, count)), 0.5f, 7f);
        }
        var eyes = new List<Vector2>();
        if (best == null && _body != null)
            foreach (var eye in _body.EyePoints())
            {
                var at = camera.WorldToViewportPoint(eye);
                eyes.Add(new Vector2(at.x * _wide, at.y * _high));
            }
        const float round = 2.6f;
        for (int i = 0; i < shape.Length; i++)
        {
            byte cover = shape[i].a;
            if (best != null)
            {
                float light = Light(best[i]) * lift;
                float r = Mathf.Lerp(light, best[i].r / 255f * lift, 0.45f) * 0.95f, g = Mathf.Lerp(light, best[i].g / 255f * lift, 0.45f), b = Mathf.Lerp(light, best[i].b / 255f * lift, 0.45f) * 0.98f;
                result[i] = new Color32((byte)(Mathf.Clamp01(r) * 255f), (byte)(Mathf.Clamp01(g) * 255f), (byte)(Mathf.Clamp01(b) * 255f), cover);
                continue;
            }
            float glow = 0f;
            foreach (var eye in eyes) glow = Mathf.Max(glow, Mathf.Clamp01(round + 0.5f - Vector2.Distance(eye, new Vector2(i % _wide, i / _wide))));
            byte pale = (byte)(4f + 210f * glow);
            result[i] = new Color32(pale, pale, pale, cover);
        }
        Picture = new Texture2D(_wide, _high, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontUnloadUnusedAsset };
        Picture.SetPixels32(result, 0);
        Picture.Apply(false, false);
    }

    internal void Destroy()
    {
        Clear();
        if (Picture) Object.Destroy(Picture);
        Picture = null;
    }
}

/// <summary>A second copy of one of the corpses that belong to the map, stood on end in front of a camera at +z.</summary>
internal sealed class Prop
{
    private GameObject _root;
    private MeshRenderer _own, _black;
    private Material _flat;

    /// <summary>One sort of corpse on this map, and how to look at it.</summary>
    internal sealed class Kind
    {
        internal string Name;
        internal MeshRenderer Source;
        internal Vector3 Up, Front;
        /// <summary>How wide it is for its length.</summary>
        internal float Ratio;
    }

    internal readonly string About;
    internal Bounds Box => _own.bounds;
    internal int Layer => _root.layer;

    internal Prop(Kind kind, Vector3 at)
    {
        Build(kind.Source, kind.Up, kind.Front, at);
        About = $"{kind.Name}, {kind.Ratio:0.00} as wide as long";
    }

    /// <summary>Each sort of corpse that belongs to this map once.</summary>
    internal static List<Kind> Kinds()
    {
        var kinds = new List<Kind>();
        try
        {
            var bodies = new List<DeadBodies.Body>();
            DeadBodies.FindProps(bodies, float.MaxValue);
            foreach (var body in bodies)
            {
                // The most detailed piece is the body itself.
                MeshRenderer main = null;
                Mesh mesh = null;
                foreach (var renderer in body.Prop)
                {
                    var filter = renderer ? renderer.GetComponent<MeshFilter>() : null;
                    var shape = filter ? filter.sharedMesh : null;
                    if (!shape || renderer.isPartOfStaticBatch || mesh && shape.vertexCount <= mesh.vertexCount || renderer.TryCast<MeshRenderer>() is not { } solid) continue;
                    main = solid;
                    mesh = shape;
                }
                if (!main || kinds.Exists(k => k.Name == main.name)) continue;
                float ratio = Measure(main.transform, mesh.bounds.extents, out var up, out var front);
                kinds.Add(new Kind { Name = main.name, Source = main, Up = up, Front = front, Ratio = ratio });
            }
            Plugin.Logger.LogInfo(kinds.Count == 0 ? "Surprise: this map has no corpse of its own to show, so it is yours."
                : $"Surprise: corpses on this map: {string.Join(", ", kinds.ConvertAll(k => $"{k.Name} {k.Ratio:0.00}"))}.");
        }
        catch (Exception e)
        {
            kinds.Clear();
            Plugin.Logger.LogWarning("Surprise: the map's corpses cannot be used, so it is yours: " + e.Message);
        }
        return kinds;
    }

    /// <summary>Which way is along the body, and which side of it to look at. Returns how wide it is from there.</summary>
    private static float Measure(Transform place, Vector3 half, out Vector3 up, out Vector3 front)
    {
        var scale = place.lossyScale;
        var size = new Vector3(Mathf.Abs(half.x * scale.x), Mathf.Abs(half.y * scale.y), Mathf.Abs(half.z * scale.z));
        int tall = size.x >= size.y && size.x >= size.z ? 0 : size.y >= size.z ? 1 : 2;
        int one = (tall + 1) % 3, two = (tall + 2) % 3;
        // From above, as it lies there, unless it is much slimmer from the side.
        float High(int axis) => (place.rotation * Unit(axis)).y;
        int above = Mathf.Abs(High(one)) >= Mathf.Abs(High(two)) ? one : two, beside = above == one ? two : one;
        int view = size[beside] <= size[above] * 1.25f ? above : beside;
        up = Unit(tall);
        front = Unit(view) * (High(view) >= 0f ? 1f : -1f);
        return size[view == one ? two : one] / Mathf.Max(0.01f, size[tall]);
    }

    private static Vector3 Unit(int axis) => axis == 0 ? Vector3.right : axis == 1 ? Vector3.up : Vector3.forward;

    private void Build(MeshRenderer source, Vector3 up, Vector3 front, Vector3 at)
    {
        try
        {
            var mesh = source.GetComponent<MeshFilter>().sharedMesh;
            _root = new GameObject("ParanormalPropPortrait") { layer = Raid.Player.gameObject.layer };
            _root.transform.SetPositionAndRotation(at, Quaternion.Inverse(Quaternion.LookRotation(front, up)));
            _root.transform.localScale = source.transform.lossyScale;
            _root.AddComponent<MeshFilter>().sharedMesh = mesh;
            _own = _root.AddComponent<MeshRenderer>();
            _own.sharedMaterials = source.sharedMaterials;

            var shader = Shader.Find("Sprites/Default");
            if (!shader) throw new InvalidOperationException("Shader Sprites/Default is missing.");
            _flat = new Material(shader) { color = Color.black };
            var shade = new GameObject("Black") { layer = _root.layer };
            shade.transform.SetParent(_root.transform, false);
            shade.AddComponent<MeshFilter>().sharedMesh = mesh;
            _black = shade.AddComponent<MeshRenderer>();
            var flat = new Il2CppReferenceArray<Material>(Mathf.Max(1, mesh.subMeshCount));
            for (int i = 0; i < flat.Length; i++) flat[i] = _flat;
            _black.sharedMaterials = flat;
            _black.enabled = false;
        }
        catch
        {
            Destroy();
            throw;
        }
    }

    /// <summary>Either its black shape or itself.</summary>
    internal void Darken(bool black)
    {
        _black.enabled = black;
        _own.enabled = !black;
    }

    internal void Repaint(Shader shader, List<Material> made)
    {
        var materials = Dummy.Plain(_own.sharedMaterials, shader, made);
        _own.sharedMaterials = materials;
    }

    internal void Destroy()
    {
        if (_root) Object.Destroy(_root);
        if (_flat) Object.Destroy(_flat);
        _root = null;
        _flat = null;
    }
}

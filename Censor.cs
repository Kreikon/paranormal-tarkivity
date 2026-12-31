using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>
/// Black bars cover the eyes of every dead body around, as in a newspaper. Each time the player looks back
/// at one, more of it is covered. They are drawn on the screen, over the weapon and the whole interface.
/// </summary>
internal sealed class Censor : Haunt
{
    internal override string Name => "Censor bars";
    protected override string About => "Black censor bars cover the eyes of the dead bodies near you, and more of a body each time you look back at it. They lie over everything on your screen, menus included, but never block a click. The bodies can still be looted as usual.";
    protected override float MinDread => 0.05f;
    protected override float Weight => 1.2f;
    protected override float Cooldown => 220f;
    internal override float Relief => 0.01f;
    internal override bool Running => _covers.Count > 0;
    internal override bool Busy => false;

    private const int Most = 12;
    private const float Furthest = 45f;

    /// <summary>The bars on one body.</summary>
    private sealed class Cover
    {
        internal DeadBodies.Body Body;
        internal Transform Hips;
        internal readonly List<Transform> Trunk = new(), Legs = new();
        /// <summary>For the map's own bodies, which are one piece: the box it lies in, as it lies.</summary>
        internal readonly List<Vector3> Box = new();
        internal Vector3 Middle, Along;
        internal readonly List<Bar> Bars = new();
        internal int Stage;
        internal bool Seen, Clear;
        internal float OnScreen, NextLook;

        internal bool Prop => Body.Prop != null;
        internal bool Gone => !Prop && !Body.Head;
        internal Vector3 At => Prop ? Middle : Body.Head.position;
    }

    private static Censor _this;
    /// <summary>False if the bars cannot follow the camera exactly.</summary>
    internal static bool Follows;

    private readonly List<Cover> _covers = new();
    private readonly List<Vector3> _points = new();
    private float _until;
    private int _looks;

    protected override bool TryStart(float power)
    {
        if (Raid.InFight)
        {
            Detail = "Not during a fight. Wait until 20 seconds after the last shot near you.";
            return false;
        }
        var bodies = new List<DeadBodies.Body>();
        string found = DeadBodies.FindReal(bodies, out int settling) + ", " + DeadBodies.FindProps(bodies);
        Plugin.Logger.LogInfo($"Censor bars: {found}.");
        if (bodies.Count == 0)
        {
            Detail = settling > 0 ? "The body near you is still settling. Try again in a moment." : "No dead body near you.";
            return false;
        }
        bodies.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        for (int i = 0; i < bodies.Count && i < Most; i++)
        {
            var cover = new Cover { Body = bodies[i], OnScreen = Raid.Clock };
            if (cover.Prop)
            {
                if (!Measure(cover)) continue;
            }
            else Bones(cover);
            _covers.Add(cover);
            More(cover);
        }
        if (_covers.Count == 0)
        {
            Detail = "No dead body near you can be covered.";
            return false;
        }
        _this = this;
        _looks = 0;
        _until = Raid.Clock + Random.Range(60f, 100f);
        Detail = $"On {_covers.Count} {(_covers.Count == 1 ? "body" : "bodies")}, the closest {bodies[0].Distance:0.#} m away. Look away and back for more.";
        return true;
    }

    // ---- How the bodies lie ----

    private static void Bones(Cover cover)
    {
        for (var bone = cover.Body.Head; bone && !cover.Hips; bone = bone.parent)
            if (bone.name == "Base HumanPelvis") cover.Hips = bone;
        if (!cover.Hips) return;
        foreach (var bone in cover.Hips.GetComponentsInChildren<Transform>(true))
            switch (bone.name)
            {
                case "Base HumanLUpperarm" or "Base HumanRUpperarm" or "Base HumanNeck":
                    cover.Trunk.Add(bone);
                    break;
                case "Base HumanLThigh1" or "Base HumanRThigh1" or "Base HumanLCalf" or "Base HumanRCalf" or "Base HumanLFoot" or "Base HumanRFoot":
                    cover.Legs.Add(bone);
                    break;
            }
        cover.Trunk.Add(cover.Hips);
    }

    /// <summary>The box around one of the map's bodies, turned the way it lies.</summary>
    private static bool Measure(Cover cover)
    {
        // The most detailed piece is the body. The others are the same one for further away, or blood.
        Renderer body = null;
        Mesh mesh = null;
        int most = -1;
        foreach (var renderer in cover.Body.Prop)
        {
            if (!renderer) continue;
            var filter = renderer.GetComponent<MeshFilter>();
            var shape = filter ? filter.sharedMesh : null;
            int count = shape ? shape.vertexCount : 0;
            if (count <= most) continue;
            most = count;
            body = renderer;
            mesh = shape;
        }
        if (!body) return false;

        var whole = body.bounds;
        Vector3 middle = whole.center, half = whole.extents;
        var axes = new[] { Vector3.right, Vector3.up, Vector3.forward };
        string how = "as a plain box";
        if (mesh && !body.isPartOfStaticBatch)
        {
            var place = body.transform;
            if (mesh.isReadable && Lie(mesh, place, axes, ref middle, ref half)) how = "by its shape";
            else
            {
                var box = mesh.bounds;
                var center = place.TransformPoint(box.center);
                // Otherwise this is not the space the piece is drawn in.
                if ((center - whole.center).sqrMagnitude < 0.5f * 0.5f)
                {
                    middle = center;
                    for (int i = 0; i < 3; i++)
                    {
                        var edge = place.TransformVector(i == 0 ? new Vector3(box.extents.x, 0f, 0f) : i == 1 ? new Vector3(0f, box.extents.y, 0f) : new Vector3(0f, 0f, box.extents.z));
                        half[i] = edge.magnitude;
                        axes[i] = half[i] > 0.0001f ? edge / half[i] : axes[i];
                    }
                    how = "by its own box";
                }
            }
        }
        int longest = half.x >= half.y && half.x >= half.z ? 0 : half.y >= half.z ? 1 : 2;
        cover.Middle = middle;
        cover.Along = axes[longest] * half[longest];
        for (int i = 0; i < 8; i++)
            cover.Box.Add(middle + axes[0] * (half.x * ((i & 1) == 0 ? -1f : 1f)) + axes[1] * (half.y * ((i & 2) == 0 ? -1f : 1f)) + axes[2] * (half.z * ((i & 4) == 0 ? -1f : 1f)));
        Plugin.Logger.LogInfo($"Censor bars: {body.name} measured {how}, {half.x * 2f:0.0} x {half.y * 2f:0.0} x {half.z * 2f:0.0} m, {cover.Body.Prop.Count} pieces, {most} points.");
        return true;
    }

    /// <summary>Which way most of its points are spread out, leaving out what sticks out.</summary>
    private static bool Lie(Mesh mesh, Transform place, Vector3[] axes, ref Vector3 middle, ref Vector3 half)
    {
        var all = mesh.vertices;
        if (all == null || all.Length < 50) return false;
        int skip = Mathf.Max(1, all.Length / 1500);
        var points = new List<Vector3>();
        var mean = Vector3.zero;
        for (int i = 0; i < all.Length; i += skip)
        {
            var point = place.TransformPoint(all[i]);
            points.Add(point);
            mean += point;
        }
        mean /= points.Count;
        // Pulled again and again towards where the points are, any direction ends up along the body.
        var along = new Vector3(0.6f, 0.1f, 0.8f);
        for (int round = 0; round < 24; round++)
        {
            var sum = Vector3.zero;
            foreach (var point in points) sum += (point - mean) * Vector3.Dot(point - mean, along);
            if (sum.sqrMagnitude < 1e-8f) return false;
            along = sum.normalized;
        }
        var side = Vector3.Cross(Mathf.Abs(along.y) < 0.9f ? Vector3.up : Vector3.right, along).normalized;
        axes[0] = along;
        axes[1] = side;
        axes[2] = Vector3.Cross(along, side);
        middle = mean;
        var line = new List<float>();
        for (int k = 0; k < 3; k++)
        {
            line.Clear();
            foreach (var point in points) line.Add(Vector3.Dot(point - mean, axes[k]));
            line.Sort();
            float cut = k == 0 ? 0.01f : 0.06f;
            float low = line[(int)(line.Count * cut)], high = line[(int)((line.Count - 1) * (1f - cut))];
            half[k] = (high - low) * 0.5f;
            middle += axes[k] * ((high + low) * 0.5f);
        }
        return true;
    }

    // ---- What they do ----

    /// <summary>First the eyes, then the trunk, then the legs.</summary>
    private static void More(Cover cover)
    {
        if (cover.Stage >= (cover.Prop ? 2 : !cover.Hips ? 1 : cover.Legs.Count == 0 ? 2 : 3)) return;
        cover.Stage++;
        // A body in one piece has one bar, which grows.
        if (!cover.Prop || cover.Bars.Count == 0) cover.Bars.Add(new Bar());
    }

    protected override void Run()
    {
        bool over = Raid.Clock > _until;
        for (int i = _covers.Count - 1; i >= 0; i--)
        {
            var cover = _covers[i];
            bool shown = !cover.Gone && Raid.InView(cover.At);
            // They leave unnoticed, or at once in a fight.
            if (cover.Gone || Raid.InFight || over && !(shown && cover.Clear) || Raid.Clock > _until + 25f)
            {
                foreach (var bar in cover.Bars) bar.Destroy();
                _covers.RemoveAt(i);
                continue;
            }
            if (Raid.Clock >= cover.NextLook)
            {
                cover.NextLook = Raid.Clock + 0.12f;
                cover.Clear = InSight(cover);
            }
            if (!shown)
            {
                if (cover.Seen && Raid.Clock - cover.OnScreen > 0.7f)
                {
                    cover.Seen = false;
                    More(cover);
                }
                continue;
            }
            cover.OnScreen = Raid.Clock;
            if (cover.Seen || !cover.Clear || Raid.Camera.WorldToViewportPoint(cover.At) is not { z: > 0f, x: > 0.1f and < 0.9f, y: > 0.05f and < 0.95f }) continue;
            cover.Seen = true;
            if (_looks++ < 6) Audio.Play("glitch", cover.At + Vector3.up * 0.2f, 0.25f, 1.5f, 15f, 0.8f, 1f);
            Plugin.Logger.LogInfo($"Censor bars: seen {Vector3.Distance(cover.At, Raid.Head):0.#} m away, {(cover.Prop ? $"size {cover.Stage} on one of the map's bodies" : $"{cover.Stage} bars")}.");
        }
        if (_covers.Count == 0) Plugin.Logger.LogInfo($"Censor bars: gone, {(Raid.InFight ? "a fight started" : "the time is up")}, looked at {_looks} times.");
        else if (!Follows) Draw();
    }

    /// <summary>On top of everything there is no wall in front of a bar, so it has to know by itself.</summary>
    private static bool InSight(Cover cover)
    {
        var eye = Raid.Camera.transform.position;
        if ((cover.At - eye).sqrMagnitude > Furthest * Furthest) return false;
        if (cover.Prop) return Open(eye, cover.Middle) || Open(eye, cover.Middle + cover.Along * 0.7f) || Open(eye, cover.Middle - cover.Along * 0.7f);
        return Open(eye, cover.Body.Head.position) || cover.Hips && Open(eye, cover.Hips.position);
    }

    /// <summary>What is hit right at the body is the body itself, or the floor under it.</summary>
    private static bool Open(Vector3 eye, Vector3 at)
    {
        at += Vector3.up * 0.15f;
        return !Raid.Strike(eye, at, out var hit) || (hit.point - at).sqrMagnitude < 0.3f * 0.3f;
    }

    // ---- Drawing ----

    /// <summary>Once the camera is where it will be in this frame.</summary>
    internal static void CameraMoved()
    {
        if (_this is not { Running: true } || !Raid.Ready) return;
        try { _this.Draw(); }
        catch (System.Exception e)
        {
            Plugin.Logger.LogError("Censor bars: gone after an error: " + e);
            _this.Stop();
        }
    }

    /// <summary>When there is nothing to see of the raid.</summary>
    internal static void HideAll()
    {
        if (_this is not { Running: true }) return;
        foreach (var cover in _this._covers)
            foreach (var bar in cover.Bars) bar.Hide();
    }

    private void Draw()
    {
        if (!Raid.Camera) return;
        foreach (var cover in _covers)
        {
            if (cover.Gone || !cover.Clear || FalseDeath.Dark)
            {
                foreach (var bar in cover.Bars) bar.Hide();
                continue;
            }
            if (cover.Prop)
            {
                bool whole = cover.Stage > 1;
                cover.Bars[0].Draw(cover.Box, cover.Middle, cover.Along, 0f, 0f, whole ? 1f : 0.55f, whole ? 0.95f : 0.6f);
                continue;
            }
            var head = cover.Body.Head;
            var upright = head.rotation * Quaternion.Inverse(DeadBodies.Upright);
            var eyes = head.position + upright * new Vector3(0f, 0.085f, 0.03f);
            var side = upright * new Vector3(0.12f, 0f, 0f);
            _points.Clear();
            _points.Add(eyes - side);
            _points.Add(eyes + side);
            cover.Bars[0].Draw(_points, eyes, side, 0.03f, 0.045f);
            if (cover.Bars.Count < 2) continue;
            var hips = cover.Hips.position;
            var trunk = Collect(cover.Trunk);
            cover.Bars[1].Draw(_points, trunk, head.position - hips, 0.08f, 0.14f);
            if (cover.Bars.Count < 3) continue;
            var legs = Collect(cover.Legs);
            cover.Bars[2].Draw(_points, legs, legs - hips, 0.14f, 0.12f);
        }
    }

    /// <summary>Where these bones are. Returns their middle.</summary>
    private Vector3 Collect(List<Transform> bones)
    {
        _points.Clear();
        var sum = Vector3.zero;
        foreach (var bone in bones)
        {
            if (!bone) continue;
            _points.Add(bone.position);
            sum += bone.position;
        }
        return _points.Count > 0 ? sum / _points.Count : sum;
    }

    protected override void Reset()
    {
        foreach (var cover in _covers)
            foreach (var bar in cover.Bars) bar.Destroy();
        _covers.Clear();
    }
}

/// <summary>A black bar on the screen, over the game and its whole interface, with a faint edge so that it shows in the dark.</summary>
internal sealed class Bar
{
    private static GameObject _canvas;

    private readonly GameObject _object;
    private readonly RectTransform _place;
    private float _nextJump, _wide = 1f, _high = 1f, _aside;

    internal Bar()
    {
        if (!_canvas)
        {
            _canvas = new GameObject("ParanormalBars");
            Object.DontDestroyOnLoad(_canvas);
            // One unit is one pixel. Without a raycaster no click ever ends here.
            var canvas = _canvas.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = short.MaxValue;
        }
        _object = new GameObject("Bar");
        _place = _object.AddComponent<RectTransform>();
        _place.SetParent(_canvas.transform, false);
        _place.anchorMin = _place.anchorMax = Vector2.zero;
        _place.pivot = new Vector2(0.5f, 0.5f);
        var edge = _object.AddComponent<Image>();
        edge.color = new Color(0.2f, 0.2f, 0.2f);
        edge.raycastTarget = false;

        var inside = new GameObject("Black");
        var area = inside.AddComponent<RectTransform>();
        area.SetParent(_place, false);
        area.anchorMin = Vector2.zero;
        area.anchorMax = Vector2.one;
        area.offsetMin = Vector2.one;
        area.offsetMax = -Vector2.one;
        var black = inside.AddComponent<Image>();
        black.color = Color.black;
        black.raycastTarget = false;
        _object.SetActive(false);
    }

    /// <summary>
    /// Over all these points in the world, along a line in the world, with so many metres to spare at the ends
    /// and at the sides. The last two make it shorter and thinner than what it covers.
    /// </summary>
    internal void Draw(List<Vector3> points, Vector3 middle, Vector3 along, float ends, float sides, float length = 1f, float height = 1f)
    {
        var camera = Raid.Camera;
        var view = camera.transform;
        float depth = Vector3.Dot(middle - view.position, view.forward);
        if (points.Count == 0 || depth < 0.1f)
        {
            Hide();
            return;
        }
        // How many pixels a metre is over there.
        var center = Screen(camera, view, middle);
        float metre = (Screen(camera, view, middle + view.up * 0.1f) - center).magnitude * 10f;

        // Which way the line runs on the screen. Seen end on it has no direction any more: then the bar is level.
        var step = along.normalized * 0.1f;
        var line = Screen(camera, view, middle + step) - Screen(camera, view, middle - step);
        if (line.x < 0f) line = -line;
        float angle = Mathf.Atan2(line.y, line.x) * Mathf.InverseLerp(0.15f, 0.4f, line.magnitude / Mathf.Max(0.01f, metre * 0.2f));
        var right = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
        var up = new Vector2(-right.y, right.x);

        float left = float.MaxValue, most = float.MinValue, low = float.MaxValue, top = float.MinValue;
        foreach (var point in points)
        {
            var at = Screen(camera, view, point) - center;
            float x = Vector2.Dot(at, right), y = Vector2.Dot(at, up);
            left = Mathf.Min(left, x);
            most = Mathf.Max(most, x);
            low = Mathf.Min(low, y);
            top = Mathf.Max(top, y);
        }

        // A little restless, like a picture that keeps losing its hold.
        if (Raid.Clock >= _nextJump || _nextJump > Raid.Clock + 5f)
        {
            bool jump = Random.value < 0.25f;
            _nextJump = Raid.Clock + (jump ? 0.06f : Random.Range(0.25f, 1.1f));
            _wide = jump ? Random.Range(0.85f, 1.35f) : 1f;
            _high = jump ? Random.Range(0.7f, 1.2f) : 1f;
            _aside = jump ? Random.Range(-0.12f, 0.12f) : 0f;
        }

        // Never thinner than can be seen, never larger than the screen could need.
        float limit = UnityEngine.Screen.width * 3f;
        float wide = Mathf.Clamp(((most - left) * length + ends * metre * 2f) * _wide, 16f, limit);
        float high = Mathf.Clamp(((top - low) * height + sides * metre * 2f) * _high, 6f, limit);
        center += right * ((left + most) * 0.5f + _aside * wide) + up * ((low + top) * 0.5f);
        _place.anchoredPosition = center;
        _place.sizeDelta = new Vector2(wide, high);
        _place.localRotation = Quaternion.Euler(0f, 0f, angle * Mathf.Rad2Deg);
        if (!_object.activeSelf) _object.SetActive(true);
    }

    /// <summary>In pixels from the lower left. What is behind the camera is moved to just in front of it.</summary>
    private static Vector2 Screen(Camera camera, Transform view, Vector3 point)
    {
        float depth = Vector3.Dot(point - view.position, view.forward);
        if (depth < 0.15f) point += view.forward * (0.15f - depth);
        var at = camera.WorldToViewportPoint(point);
        return new Vector2(at.x * UnityEngine.Screen.width, at.y * UnityEngine.Screen.height);
    }

    internal void Hide()
    {
        if (_object && _object.activeSelf) _object.SetActive(false);
    }

    internal void Destroy()
    {
        if (_object) Object.Destroy(_object);
    }
}

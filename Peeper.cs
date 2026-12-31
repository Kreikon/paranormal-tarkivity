using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>
/// A black figure peers in from the edge of the screen, as if it stood behind the monitor's frame: it lies on the
/// picture like a part of the interface and stays there wherever the player looks. It slips away once they turn
/// towards it.
/// </summary>
internal sealed class Peeper : Haunt
{
    internal override bool ShowsFigure => true;
    internal override string Name => "Figure at the screen edge";
    protected override string About => "A black figure leans in from the edge of your screen and watches you. It is drawn over the picture like a part of the HUD, so it stays there wherever you look, and slips away when you turn quickly towards its side. It leaves at once in a fight. It cannot hurt you.";
    protected override float MinDread => 0.25f;
    protected override float Weight => 1.1f;
    protected override float Cooldown => 360f;
    internal override float Relief => 0.05f;
    internal override bool Running => _state != State.Off;
    internal override bool Busy => _state is State.Leaning or State.Watching or State.Slipping;

    private enum State { Off, Leaning, Watching, Slipping, Between }
    private enum Edge { Left, Right, Top }

    private const float LeanTime = 3f, SlipTime = 0.32f;
    /// <summary>What the picture shows, in metres: how wide, and how far above and below the eyes.</summary>
    private const float Wide = 0.85f, Above = 0.35f, Below = 1.05f;
    /// <summary>How far its eyes come in from the edge.</summary>
    private const float Out = 0.2f;
    /// <summary>How far it bends over, 1 = like the figure behind a corner. Any less, and its hip shows past the edge as well.</summary>
    private const float Bend = 1.3f;

    private State _state;
    private Dummy _body;
    private Glass _glass;
    private Edge _edge;
    private Vector3 _base;
    private float _rim, _eyeHeight;
    private float _since, _next, _lean, _from, _stay, _size, _turned, _blinkAt, _twitchAt, _twitch;
    private Vector3 _facing;
    private int _visits, _done;
    private bool _breathed;

    protected override bool TryStart(float power)
    {
        if (Raid.InFight)
        {
            Detail = "Not during a fight. Wait until 20 seconds after the last shot near you.";
            return false;
        }
        if (Raid.NearestBot < 12f)
        {
            Detail = $"Someone is only {Raid.NearestBot:0} m away.";
            return false;
        }
        // It stands far below the map, where only a camera of its own sees it.
        _base = Raid.Feet + Vector3.down * 250f;
        _body = Dummy.Make("ParanormalPeeper", false, true, cold: true);
        _body.Show();
        _body.Paint(Color.white);
        Measure();
        _glass = new Glass(_body.Layer, new Vector3(_base.x + _rim + Wide * 0.5f, _eyeHeight + (Above - Below) * 0.5f, _base.z + 3f), Wide, Above + Below);
        _visits = 1 + (Random.value < 0.3f + power * 0.5f ? 1 : 0) + (Random.value < power * 0.5f ? 1 : 0);
        _done = 0;
        _size = Random.Range(0.62f, 0.72f);
        Come();
        Detail = $"It leans in from the {Side}. Turn quickly towards it to make it go.";
        return true;
    }

    internal override bool Poke()
    {
        if (_state == State.Off) return false;
        Detail = _state == State.Between ? "It is on its way to another edge." : $"It is at the {Side} of your screen.";
        return true;
    }

    private string Side => _edge switch { Edge.Left => "left edge", Edge.Right => "right edge", _ => "top" };

    private void Enter(State state)
    {
        _state = state;
        _since = Raid.Clock;
    }

    /// <summary>Leans it out all the way once, to learn where that brings its eyes.</summary>
    private void Measure()
    {
        _body.Side = 1f;
        _body.Lean = Bend;
        _body.Place(_base, 0f, 9);
        var eyes = Eyes();
        _rim = eyes.x - _base.x - Out;
        _eyeHeight = eyes.y;
        Plugin.Logger.LogInfo($"Screen edge: leans over by {_rim + Out:0.00} m, eyes {_eyeHeight - _base.y:0.00} m high.");
    }

    private Vector3 Eyes()
    {
        var sum = Vector3.zero;
        foreach (var eye in _body.EyePoints()) sum += eye * 0.5f;
        return sum;
    }

    /// <summary>To an edge where it has not just been.</summary>
    private void Come()
    {
        var last = _edge;
        do
        {
            float roll = Random.value;
            _edge = roll < 0.4f ? Edge.Left : roll < 0.8f ? Edge.Right : Edge.Top;
        } while (_done > 0 && _edge == last);
        _lean = _turned = _twitch = 0f;
        _breathed = false;
        _stay = Random.Range(5f, 9f);
        _blinkAt = Raid.Clock + LeanTime + Random.Range(1f, 3f);
        _twitchAt = Raid.Clock + LeanTime + Random.Range(2f, 6f);
        _facing = Raid.Camera.transform.forward;
        _glass.Put(_edge == Edge.Left, _edge == Edge.Top, Random.Range(0f, 1f), _size);
        Pose(0f);
        Enter(State.Leaning);
        Plugin.Logger.LogInfo($"Screen edge: leans in from the {Side}, visit {_done + 1} of {_visits}, {_size * 100f:0}% of the screen's height, dread {Director.Dread:0.00}.");
    }

    protected override void Run()
    {
        if (!_body.Alive || !_glass.Alive)
        {
            Reset();
            return;
        }
        if (_state != State.Slipping)
        {
            if (Raid.InFight || Raid.Leaving)
            {
                string why = Raid.InFight ? "a fight started" : "you are at an extract";
                _done = _visits;
                if (_state == State.Between) Finish(why);
                else Slip(why);
                if (_state == State.Off) return;
            }
            else if (_state != State.Between && Turned()) Slip("you turned towards it");
        }
        // Only now, as it may have just begun to slip away.
        float time = Raid.Clock - _since;
        // The picture shows how it stood in the last frame, when its skin had followed its bones.
        if (_state != State.Between) _glass.Draw(_body, FalseDeath.Dark, Raid.Clock > _blinkAt);
        if (Raid.Clock > _blinkAt + 0.13f) _blinkAt = Raid.Clock + (Random.value < 0.2f ? 0.12f : Random.Range(2f, 5f));

        switch (_state)
        {
            case State.Leaning:
                // Slowly, with a stop half way, where only the hand and one eye show.
                float even = Mathf.Clamp01(time / LeanTime);
                _lean = Mathf.SmoothStep(0f, 1f, even) * 0.93f + 0.07f * Mathf.Sin(even * Mathf.PI * 1.5f) * (1f - even) + 0.07f * even;
                Pose(_lean);
                if (even < 1f) break;
                _glass.Check();
                Enter(State.Watching);
                break;

            case State.Watching:
                if (!_breathed && time > 0.8f)
                {
                    _breathed = true;
                    float ear = _edge == Edge.Left ? -85f : _edge == Edge.Right ? 85f : 180f;
                    Audio.Play("breath", Raid.Head + Raid.Direction(ear) * 0.5f + (_edge == Edge.Top ? Vector3.up * 0.5f : Vector3.zero), Plugin.JumpScares.Value ? 0.55f : 0.25f, 1.5f, 12f, 0.8f, 1f);
                    Director.Scare(0.02f);
                }
                if (Raid.Clock >= _twitchAt)
                {
                    _twitchAt = Raid.Clock + Random.Range(2.5f, 7f);
                    _twitch = Random.Range(-14f, 20f);
                }
                _twitch = Mathf.MoveTowards(_twitch, 0f, 9f * Raid.Dt);
                _lean = 1f + 0.025f * Mathf.Sin(Raid.Clock * 1.5f);
                Pose(_lean);
                if (time > _stay) Slip("its time is up");
                break;

            case State.Slipping:
                float back = Mathf.Clamp01(time / SlipTime);
                Pose(_from * (1f - back * back));
                if (back < 1f) break;
                _glass.Hide();
                if (++_done >= _visits)
                {
                    Finish("that was the last visit");
                    return;
                }
                // Closer each time.
                _size = Mathf.Min(1f, _size * 1.18f);
                _next = Raid.Clock + Random.Range(5f, 14f);
                Enter(State.Between);
                break;

            case State.Between:
                if (Raid.Clock < _next) break;
                if (Raid.NearestBot < 12f) _next = Raid.Clock + 4f;
                else Come();
                break;
        }
    }

    /// <summary>Has the player swung the view towards its edge? Slow turning is not enough.</summary>
    private bool Turned()
    {
        var now = Raid.Camera.transform.forward;
        float turn;
        if (_edge == Edge.Top) turn = (Mathf.Asin(Mathf.Clamp(now.y, -1f, 1f)) - Mathf.Asin(Mathf.Clamp(_facing.y, -1f, 1f))) * Mathf.Rad2Deg * 1.6f;
        else
        {
            turn = Vector3.SignedAngle(new Vector3(_facing.x, 0f, _facing.z), new Vector3(now.x, 0f, now.z), Vector3.up);
            if (_edge == Edge.Left) turn = -turn;
        }
        _facing = now;
        _turned = Mathf.Max(0f, _turned + turn - 25f * Raid.Dt);
        return _turned > 35f && _lean > 0.3f;
    }

    private void Slip(string why)
    {
        Plugin.Logger.LogInfo($"Screen edge: slips away from the {Side}, {why}. Leaned in {_lean * 100f:0}%, drawn {_glass.Shots} times, {_glass.Cost:0.00} ms each.");
        _from = _lean;
        if (_lean > 0.3f && !Raid.InFight) Audio.Play("gone", Raid.Head + Raid.Direction(_edge == Edge.Left ? -60f : _edge == Edge.Right ? 60f : 0f) * 0.8f, 0.3f, 1.5f, 12f, 1f, 1f);
        Enter(State.Slipping);
    }

    private void Finish(string why)
    {
        Plugin.Logger.LogInfo($"Screen edge: gone after {_done} visits, {why}.");
        Reset();
    }

    // ---- The pose ----

    private void Pose(float lean)
    {
        _body.Side = 1f;
        _body.Lean = Mathf.Max(0f, lean) * Bend;
        // Its feet come along, so that nothing of it is left over at first.
        _body.Place(_base + Vector3.left * (0.32f * (1f - Mathf.Clamp01(lean * 1.1f))), 0f, 9);
        if (_twitch != 0f) _body.Nod(-6f - 30f * _body.Lean + _twitch);
        // The hand comes first, around the frame.
        float hand = Mathf.SmoothStep(0f, 1f, lean / 0.3f);
        _body.Grab("R", new Vector3(_base.x + _rim + Mathf.Lerp(-0.3f, 0.04f, hand), _eyeHeight - 0.36f, _base.z + 0.24f));
    }

    protected override void Reset()
    {
        _state = State.Off;
        _glass?.Destroy();
        _glass = null;
        _body?.Destroy();
        _body = null;
    }

    /// <summary>Its picture on the screen, taken by a camera of its own.</summary>
    private sealed class Glass
    {
        private const int High = 900;
        private static Texture2D _dot;
        private static bool _checked;

        private readonly GameObject _canvas, _holder;
        private readonly Camera _camera;
        private readonly RenderTexture _picture;
        private readonly RectTransform _place;
        private readonly List<RawImage> _eyes = new();
        private readonly float _wide, _high;
        private readonly Stopwatch _watch = new();
        private float _tall, _nextShot;

        internal int Shots;
        /// <summary>Milliseconds per picture.</summary>
        internal float Cost => Shots == 0 ? 0f : (float)_watch.Elapsed.TotalMilliseconds / Shots;
        internal bool Alive => _canvas && _camera && _picture;

        internal Glass(int layer, Vector3 at, float wide, float high)
        {
            (_wide, _high) = (wide, high);
            try
            {
                _holder = new GameObject("ParanormalPeeperCamera");
                _holder.transform.SetPositionAndRotation(at, Quaternion.LookRotation(Vector3.back));
                _camera = _holder.AddComponent<Camera>();
                _camera.enabled = false;
                _camera.orthographic = true;
                _camera.orthographicSize = high * 0.5f;
                _camera.aspect = wide / high;
                _camera.nearClipPlane = 0.05f;
                _camera.farClipPlane = 8f;
                _camera.clearFlags = CameraClearFlags.SolidColor;
                _camera.backgroundColor = Color.clear;
                _camera.cullingMask = 1 << layer;
                _camera.allowHDR = false;
                _camera.allowMSAA = false;
                _camera.useOcclusionCulling = false;
                _picture = RenderTexture.GetTemporary(Mathf.RoundToInt(High * wide / high), High, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);

                _canvas = new GameObject("ParanormalPeeper");
                Object.DontDestroyOnLoad(_canvas);
                // One unit is one pixel. Over the interface, under the censor bars. Without a raycaster no click ever ends here.
                var canvas = _canvas.AddComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = short.MaxValue - 1;

                var place = new GameObject("Figure");
                _place = place.AddComponent<RectTransform>();
                _place.SetParent(_canvas.transform, false);
                _place.anchorMin = _place.anchorMax = Vector2.zero;
                // The frame it leans round is on the right of its picture.
                _place.pivot = new Vector2(1f, 0.5f);
                Layer(_picture, Color.black);
                for (int i = 0; i < 2; i++)
                {
                    var eye = Layer(Dot(), new Color(0.85f, 0.9f, 0.86f, 1f));
                    eye.rectTransform.anchorMin = eye.rectTransform.anchorMax = Vector2.zero;
                    _eyes.Add(eye);
                }
                place.SetActive(false);
            }
            catch
            {
                Destroy();
                throw;
            }
        }

        private RawImage Layer(Texture texture, Color color)
        {
            var item = new GameObject("Layer");
            var area = item.AddComponent<RectTransform>();
            area.SetParent(_place, false);
            area.anchorMin = Vector2.zero;
            area.anchorMax = Vector2.one;
            area.offsetMin = area.offsetMax = Vector2.zero;
            var image = item.AddComponent<RawImage>();
            image.texture = texture;
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        /// <summary>A round spot with a soft edge.</summary>
        private static Texture2D Dot()
        {
            if (_dot) return _dot;
            const int size = 32;
            _dot = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontUnloadUnusedAsset };
            var pixels = new Color32[size * size];
            for (int i = 0; i < pixels.Length; i++)
            {
                float away = new Vector2(i % size - 15.5f, i / size - 15.5f).magnitude / 15.5f;
                // A small bright middle in a dim glow.
                float light = Mathf.Clamp01((0.5f - away) * 9f) + 0.22f * Mathf.Clamp01(1f - away);
                pixels[i] = new Color32(255, 255, 255, (byte)(255f * Mathf.Clamp01(light)));
            }
            _dot.SetPixels32(pixels, 0);
            _dot.Apply(false, false);
            return _dot;
        }

        /// <summary>At an edge of the screen, so far along it, and as tall as this part of the screen's height.</summary>
        internal void Put(bool left, bool top, float along, float size)
        {
            float wide = Screen.width, high = Screen.height;
            _tall = high * size;
            _place.sizeDelta = new Vector2(_tall * _wide / _high, _tall);
            if (top)
            {
                // Hanging in from above, its head to one side or the other.
                _place.anchoredPosition = new Vector2(wide * Mathf.Lerp(0.3f, 0.7f, along), high);
                _place.localRotation = Quaternion.Euler(0f, 0f, 90f);
                _place.localScale = new Vector3(1f, along < 0.5f ? 1f : -1f, 1f);
            }
            else
            {
                // Its eyes between a third and two thirds of the way up.
                float eyes = high * Mathf.Lerp(0.36f, 0.66f, along);
                _place.anchoredPosition = new Vector2(left ? 0f : wide, eyes - _tall * (Below / _high - 0.5f));
                _place.localRotation = Quaternion.identity;
                _place.localScale = new Vector3(left ? -1f : 1f, 1f, 1f);
            }
        }

        internal void Draw(Dummy body, bool dark, bool blink)
        {
            if (dark)
            {
                Hide();
                return;
            }
            // A picture takes one or two milliseconds, so not in every frame.
            if (Time.unscaledTime < _nextShot && _place.gameObject.activeSelf) return;
            _nextShot = Time.unscaledTime + (Cost > 4f ? 0.05f : 0.03f);
            _watch.Start();
            _camera.targetTexture = _picture;
            _camera.Render();
            _camera.targetTexture = null;
            _watch.Stop();
            Shots++;

            var middle = _holder.transform.position;
            int k = 0;
            foreach (var at in body.EyePoints())
            {
                var eye = _eyes[k++];
                // The camera looks at its face, so its right is on the left.
                eye.rectTransform.anchoredPosition = new Vector2((0.5f - (at.x - middle.x) / _wide) * _tall * _wide / _high, ((at.y - middle.y) / _high + 0.5f) * _tall);
                eye.rectTransform.sizeDelta = Vector2.one * (0.05f / _high * _tall);
                eye.enabled = !blink;
            }
            if (!_place.gameObject.activeSelf) _place.gameObject.SetActive(true);
        }

        /// <summary>Once, whether there is really something in the picture.</summary>
        internal void Check()
        {
            if (_checked || Shots == 0) return;
            _checked = true;
            var before = RenderTexture.active;
            RenderTexture.active = _picture;
            var copy = new Texture2D(_picture.width, _picture.height, TextureFormat.RGBA32, false);
            copy.ReadPixels(new Rect(0f, 0f, copy.width, copy.height), 0, 0, false);
            RenderTexture.active = before;
            Color32[] pixels = copy.GetPixels32();
            Object.Destroy(copy);
            int count = 0, seen = 0;
            for (int i = 0; i < pixels.Length; i += 7)
            {
                seen++;
                if (pixels[i].a > 128) count++;
            }
            Plugin.Logger.LogInfo($"Screen edge: it fills {100f * count / Mathf.Max(1, seen):0}% of its picture.");
        }

        internal void Hide()
        {
            if (_place && _place.gameObject.activeSelf) _place.gameObject.SetActive(false);
        }

        internal void Destroy()
        {
            if (_canvas) Object.Destroy(_canvas);
            if (_camera) _camera.targetTexture = null;
            if (_holder) Object.Destroy(_holder);
            if (_picture) RenderTexture.ReleaseTemporary(_picture);
        }
    }
}

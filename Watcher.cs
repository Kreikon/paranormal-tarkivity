using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>
/// The black figure stands behind a window and knocks on the glass. It stays in the corner of the
/// player's eye, is gone once they look straight at it, and may turn up behind another window that is closer.
/// </summary>
internal sealed class Watcher : Haunt
{
    internal override bool ShowsFigure => true;
    private enum State { Off, Standing, Leaving, Between }

    internal override string Name => "Window";
    protected override string About => "A tall black figure stands behind a window and knocks on the glass. It vanishes when you look straight at it, and may appear behind a closer one. It cannot hurt you.";
    protected override float MinDread => 0.3f;
    protected override float Weight => 1.3f;
    protected override float Cooldown => 300f;
    internal override float Relief => 0.06f;
    internal override bool Running => _state != State.Off;
    internal override bool Busy => _state == State.Leaving;

    private const float Closest = 6f, Furthest = 45f, Patience = 180f, DissolveTime = 0.2f, FadeTime = 2.5f;
    private const float Glow = 1.3f;
    /// <summary>How far behind the glass, best first.</summary>
    private static readonly float[] Depths = { 0.5f, 0.8f, 1.2f, 1.8f };

    private static Watcher _live;

    private State _state;
    private Dummy _body;
    private GameObject _lightHolder;
    private Light _light;
    private bool _glows, _eyes, _fades, _knocked;
    private Vector3 _glass;
    private int _window, _windows, _moves;
    private float _since, _seen, _until, _next, _nextTap, _turnAt, _hiddenFor, _reach;
    /// <summary>How long the player has looked straight at it, and how much of it there was when it left.</summary>
    private float _met, _solid;

    protected override bool TryStart(float power)
    {
        if (Raid.InFight)
        {
            Detail = "Not during a fight.";
            return false;
        }
        if (Raid.Windows.Count == 0)
        {
            Detail = "This map has no windows it can use.";
            return false;
        }
        _body = Dummy.Make("ParanormalWatcher", false, true);
        _lightHolder = new GameObject("ParanormalGlow");
        _light = _lightHolder.AddComponent<Light>();
        _light.enabled = false;
        _light.type = LightType.Point;
        _light.shadows = LightShadows.None;
        _light.color = new Color(1f, 0.82f, 0.6f);
        _light.range = 5f;

        _window = _moves = 0;
        _reach = Furthest;
        _windows = 1 + (Random.value < 0.4f + power * 0.4f ? 1 : 0) + (Random.value < power * 0.6f ? 1 : 0);
        if (!Put(out string why))
        {
            Reset();
            Detail = why;
            return false;
        }
        _until = Raid.Clock + Patience;
        _live = this;
        Detail = $"It is behind a window, {_body.Where()}.";
        return true;
    }

    /// <summary>The test key again: where it is now.</summary>
    internal override bool Poke()
    {
        if (_state == State.Off) return false;
        Detail = _state == State.Standing ? $"It is behind a window, {_body.Where()}." : "It is moving to another window.";
        return true;
    }

    protected override void Run()
    {
        if (!_body.Alive || Raid.InFight || Raid.Clock > _until)
        {
            Plugin.Logger.LogInfo($"Window: gone, {(Raid.InFight ? "a fight started" : "its time is up")}.");
            Stop();
            return;
        }
        float time = Raid.Clock - _since;
        switch (_state)
        {
            case State.Standing:
                Standing(time);
                break;
            case State.Leaving:
                if (time < DissolveTime)
                {
                    _body.Darken(1f, Mathf.Lerp(1f - _solid, 1f, time / DissolveTime));
                    _light.intensity = Random.value < 0.5f ? 0f : Glow;
                    break;
                }
                _body.Hide();
                _light.enabled = false;
                if (++_window >= _windows)
                {
                    Plugin.Logger.LogInfo($"Window: gone after {_window} windows.");
                    Stop();
                    break;
                }
                _next = Raid.Clock + Random.Range(4f, 9f);
                Enter(State.Between);
                break;
            case State.Between:
                if (Raid.Clock < _next) break;
                if (Put(out _)) Plugin.Logger.LogInfo($"Window: now behind another one, {_body.Where()}.");
                else _next = Raid.Clock + 3f;
                break;
        }
    }

    private void Enter(State state)
    {
        _state = state;
        _since = Raid.Clock;
    }

    private void Standing(float time)
    {
        float shown = _fades ? Mathf.Clamp01(time / FadeTime) : 1f;
        if (_fades)
        {
            _body.Darken(shown, 0f);
            if (shown >= 1f)
            {
                _fades = false;
                _body.Eyes(_eyes);
            }
        }
        if (_glows) _light.intensity = Glow * shown * (0.85f + 0.15f * Mathf.PerlinNoise(Raid.Clock * 3f, 0f));

        if (_body.Watched())
        {
            _hiddenFor = 0f;
            _solid = shown;
            if (shown < 0.6f) return;
            _seen += Raid.Dt;
            // Not while the view only sweeps across it.
            _met = _body.Centred(_body.Middle) ? _met + Raid.Dt : 0f;
            _body.Nod(Mathf.SmoothStep(4f, 34f, _seen / 1.6f), Down());
            // Found before it made a sound.
            if (!_knocked && _seen > 0.25f) Knock();
            if (_met >= 0.1f) Leave($"looked straight at, {_seen:0.0} s after it came into view");
            else if (_body.Distance() < 2.5f) Leave("walked up to");
            return;
        }
        _met = 0f;

        // The player has gone where no window shows it, or does not find it.
        _hiddenFor = Raid.Hidden(Raid.Camera.transform.position, _body.Top) ? _hiddenFor + Raid.Dt : 0f;
        if (_hiddenFor > 8f || time > 40f && _body.OffScreen())
        {
            _reach = Furthest;
            if (++_moves > 5 || !Put(out _))
            {
                Plugin.Logger.LogInfo("Window: gone without being seen.");
                Stop();
            }
            else Plugin.Logger.LogInfo($"Window: moved to another one, {_body.Where()}.");
            return;
        }
        if (Raid.Clock >= _turnAt && _body.OffScreen())
        {
            _turnAt = Raid.Clock + 0.7f;
            _body.Place(_body.Feet, Raid.Facing(_body.Feet), 6);
            _body.Nod(4f, Down());
        }
        if (Raid.Clock >= _nextTap) Knock();
    }

    private void Knock()
    {
        _knocked = true;
        _nextTap = Raid.Clock + Random.Range(6f, 10f);
        Audio.Play("tap", _glass, 0.75f, 5f, 55f, Random.Range(0.92f, 1.05f), 1.5f);
    }

    /// <summary>From an upper floor it looks down at the player.</summary>
    private float Down()
    {
        float up = _body.Top.y - Raid.Camera.transform.position.y;
        return Mathf.Clamp(up / Mathf.Max(1f, _body.Distance()), -0.6f, 0.6f);
    }

    private void Leave(string why)
    {
        Plugin.Logger.LogInfo($"Window: {why}, {_body.Where()}, window {_window + 1} of {_windows}.");
        _reach = Mathf.Max(Closest + 4f, _body.Distance());
        Audio.Play("gone", _glass, 0.5f, 4f, 50f, 0.8f, 1.5f);
        Director.Scare(0.03f);
        Enter(State.Leaving);
    }

    // ---- Finding a window ----

    /// <summary>Behind a window that the player can see through from here. Out of view if possible, else it fades in.</summary>
    private bool Put(out string why)
    {
        var eye = Raid.Camera.transform.position;
        var near = new List<(Bounds Pane, float Order, bool Seen)>();
        foreach (var pane in Raid.Windows)
        {
            float distance = Vector3.Distance(pane.center, eye);
            if (distance < Closest || distance > _reach) continue;
            bool seen = Raid.InView(pane.center);
            // Too close to appear while the player looks there.
            if (seen && distance < 12f) continue;
            near.Add((pane, (seen ? 100f : 0f) + distance * 0.5f + Random.Range(0f, 15f), seen));
        }
        near.Sort((a, b) => a.Order.CompareTo(b.Order));

        int open = 0, floors = 0, looked = 0;
        var blockers = new Dictionary<string, int>();
        foreach (var (pane, _, seen) in near)
        {
            if (++looked > 300 || floors > 60) break;
            var way = pane.center - eye;
            float rise = way.y;
            way.y = 0f;
            float flat = way.magnitude;
            if (flat < 3f || Mathf.Abs(rise) > flat * 0.8f) continue;
            // Up to just before the pane.
            if (Raid.Strike(eye, pane.center - (pane.center - eye).normalized * 0.12f, out var wall))
            {
                string name = wall.collider ? wall.collider.name : "?";
                blockers[name] = blockers.GetValueOrDefault(name) + 1;
                continue;
            }
            way /= flat;
            open++;
            foreach (float depth in Depths)
            {
                var over = pane.center + way * depth;
                if (Raid.Hidden(pane.center - way * 0.1f, over)) break;
                if (!Physics.Raycast(over, Vector3.down, out var ground, 3f, Raid.Solid, QueryTriggerInteraction.Ignore) || ground.normal.y < 0.95f) continue;
                var feet = ground.point;
                var head = feet + Vector3.up * 1.85f;
                floors++;
                if (Raid.Blocked(feet + Vector3.up * 0.4f, feet + Vector3.up * 2.05f) || Raid.Hidden(eye, head) || !Crosses(pane, eye, head) || Raid.BotWithin(feet, 4f)) continue;
                _body.Hide();
                _body.Place(feet, Raid.Facing(feet), 6);
                if (!_body.Fits() || Raid.Hidden(eye, _body.Top) || !seen && !_body.OffScreen()) continue;
                Appear(pane, way, seen);
                why = "";
                return true;
            }
        }
        why = near.Count == 0
            ? $"No window between {Closest:0} and {Furthest:0} m away."
            : $"Nowhere to stand behind the {near.Count} windows near you.";
        Plugin.Logger.LogInfo($"Window: found none. {Raid.Windows.Count} on the map, {near.Count} in reach, {open} in a clear line, {floors} places with a floor behind them. In the way: {string.Join(", ", blockers.OrderByDescending(b => b.Value).Take(4).Select(b => $"{b.Key} x{b.Value}"))}.");
        return false;
    }

    private void Appear(Bounds pane, Vector3 way, bool seen)
    {
        var feet = _body.Feet;
        // On the player's side of the glass, or the glass itself would muffle it.
        _glass = pane.center - way * 0.3f;
        bool roof = Physics.Raycast(feet + Vector3.up * 2f, Vector3.up, 8f, Raid.Solid, QueryTriggerInteraction.Ignore);
        _eyes = (Raid.Night || roof) && !Raid.Lit(feet);
        // A weak light behind it in a dark room, so that it stands out.
        _glows = _eyes && roof;
        if (_glows)
        {
            var chest = feet + Vector3.up * 1.5f;
            var spot = chest + way * 1.2f;
            _lightHolder.transform.position = Raid.Blocked(chest, spot) ? chest + way * 0.35f + Vector3.up * 0.3f : spot;
        }
        _light.intensity = 0f;
        _light.enabled = _glows;

        _body.Nod(4f, Down());
        _fades = seen;
        _body.Eyes(_eyes && !seen);
        _body.Show();
        if (seen) _body.Darken(0f, 0f);
        _seen = _hiddenFor = _met = 0f;
        _turnAt = Raid.Clock + 0.7f;
        _knocked = false;
        _nextTap = Raid.Clock + Random.Range(0.8f, 1.6f);
        Enter(State.Standing);
        Plugin.Logger.LogInfo($"Window: pane {pane.size.x:0.0} x {pane.size.y:0.0} x {pane.size.z:0.0} m, {(seen ? "fades in" : "out of view")}, {(_glows ? "light behind it" : _eyes ? "eyes only" : "in the light")}.");
    }

    /// <summary>Is the head seen through the pane, and not past it?</summary>
    private static bool Crosses(Bounds pane, Vector3 from, Vector3 to)
    {
        pane.Expand(0.1f);
        // Slab by slab, how much of the line lies inside.
        float enter = 0f, leave = 1f;
        for (int axis = 0; axis < 3; axis++)
        {
            float start = from[axis], step = to[axis] - start, low = pane.min[axis], high = pane.max[axis];
            if (Mathf.Abs(step) < 0.0001f)
            {
                if (start < low || start > high) return false;
                continue;
            }
            float a = (low - start) / step, b = (high - start) / step;
            enter = Mathf.Max(enter, Mathf.Min(a, b));
            leave = Mathf.Min(leave, Mathf.Max(a, b));
        }
        return enter <= leave;
    }

    /// <summary>True if the shot was meant for it, which is no fight.</summary>
    internal static bool HeardShot(Vector3 from, Vector3 way)
    {
        var live = _live;
        if (live is not { _state: State.Standing } || !Raid.Ready || live._body is not { Alive: true }) return false;
        if ((from - Raid.Head).sqrMagnitude > 9f || way.sqrMagnitude < 0.0001f || !live._body.Hit(from, way.normalized)) return false;
        live.Leave("shot at");
        return true;
    }

    protected override void Reset()
    {
        _state = State.Off;
        _live = null;
        _body?.Destroy();
        _body = null;
        if (_lightHolder) Object.Destroy(_lightHolder);
        _lightHolder = null;
        _light = null;
    }
}

using System.Collections.Generic;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>
/// The black figure hides behind the corner of a wall or a tree, puts a hand on the edge and slowly leans out to look
/// at the player. It stays in the corner of their eye. Once they look straight at it, it slips back, and there is nobody behind the wall.
/// </summary>
internal sealed class Leaner : Haunt
{
    internal override bool ShowsFigure => true;
    private enum State { Off, Hiding, Peeking, Slipping, Between }

    internal override string Name => "Leaning figure";
    protected override string About => "A black figure slowly leans out from behind the corner of a wall, or from behind a tree, and watches you. It slips back once you look straight at it, and nobody is there. It cannot hurt you.";
    protected override float MinDread => 0.25f;
    protected override float Weight => 1.4f;
    protected override float Cooldown => 280f;
    internal override float Relief => 0.06f;
    internal override bool Running => _state != State.Off;
    /// <summary>Nothing else while it can be seen.</summary>
    internal override bool Busy => _state is State.Peeking or State.Slipping;

    private const float Closest = 4.5f, Furthest = 30f, WallFurthest = 22f, Patience = 150f;
    private const float LeanTime = 2.6f, SlipTime = 0.32f;
    /// <summary>How far behind the line past the corner it stands: out of sight, with its shoulders too.</summary>
    private const float Hidden = 0.52f;
    /// <summary>How far the middle of its head comes out past the corner.</summary>
    private const float Out = 0.17f;
    private const int Rays = 360;
    /// <summary>The middle of its back to the bark of a tree.</summary>
    private const float Back = 0.32f;

    private static Leaner _live;
    /// <summary>Which side was open the last time, 1 = the right as seen by the player. The other one is next, if it can be.</summary>
    private static float _last = 1f;

    /// <summary>A wall's edge as seen by the player, with a place to stand behind it.</summary>
    internal struct Corner
    {
        internal Vector3 Edge, Feet;
        /// <summary>Along the wall, away from the open side.</summary>
        internal Vector3 Cover;
        internal float Distance;
        internal bool Seen;
        internal float Open => -Turned;
        /// <summary>From the line past the edge to the middle of the figure behind it.</summary>
        internal float Inside;
        /// <summary>A tree trunk, or something else as narrow, which it can walk round.</summary>
        internal bool Trunk;
        internal Vector3 Center;
        internal float Radius, Turned, Width;
        internal string What;
    }

    private State _state;
    private Dummy _body;
    private Corner _corner;
    private Vector3 _hiding, _leaning, _peak, _spot;
    private float _since, _until, _next, _lean, _from, _seen, _unseen, _side, _callAt, _step;
    /// <summary>How long the player has looked straight at it.</summary>
    private float _met;
    private int _times, _done;
    private bool _eyes;
    private string _report = "";

    protected override bool TryStart(float power)
    {
        if (Raid.InFight)
        {
            Detail = "Not during a fight.";
            return false;
        }
        _body = Dummy.Make("ParanormalLeaner", false, true);
        _times = 1 + (Random.value < 0.35f + power * 0.5f ? 1 : 0) + (Random.value < power * 0.6f ? 1 : 0);
        _done = 0;
        if (!Put(out string why))
        {
            Reset();
            Detail = why;
            return false;
        }
        _until = Raid.Clock + Patience;
        _live = this;
        Detail = $"It is behind {_corner.What}, {_body.Where()}.";
        return true;
    }

    internal override bool Poke()
    {
        if (_state == State.Off) return false;
        Detail = _state is State.Hiding or State.Peeking ? $"It is behind {_corner.What}, {_body.Where()}." : "It is looking for another place.";
        return true;
    }

    private void Enter(State state)
    {
        _state = state;
        _since = Raid.Clock;
    }

    protected override void Run()
    {
        if (!_body.Alive || Raid.InFight || Raid.Clock > _until)
        {
            Plugin.Logger.LogInfo($"Leaning figure: gone, {(Raid.InFight ? "a fight started" : "its time is up")}.");
            Reset();
            return;
        }
        float time = Raid.Clock - _since;
        if (_corner.Trunk && _state is State.Hiding or State.Peeking) Circle();
        switch (_state)
        {
            case State.Hiding:
                // It waits until the player could see it come out, but not for ever.
                if (Moved()) break;
                bool there = OnScreen(_corner.Edge);
                if (there && time > 0.5f || time > 5f)
                {
                    Plugin.Logger.LogInfo($"Leaning figure: leans out, {_body.Where()}, {(there ? "in view" : "out of view")}. {_report}");
                    Enter(State.Peeking);
                }
                break;
            case State.Peeking:
                Peeking(time);
                break;
            case State.Slipping:
                float back = Mathf.Clamp01(time / SlipTime);
                Pose(_from * (1f - back * back));
                // The player may have walked so far round that the wall hides nothing any more.
                if (back > 0.4f && _body.Watched()) _body.Darken(1f, (back - 0.4f) / 0.6f);
                if (back < 1f) break;
                _body.Hide();
                if (++_done >= _times)
                {
                    Plugin.Logger.LogInfo($"Leaning figure: gone after {_done} places.");
                    Reset();
                    break;
                }
                _next = Raid.Clock + Random.Range(5f, 12f);
                Enter(State.Between);
                break;
            case State.Between:
                if (Raid.Clock < _next) break;
                if (Put(out _)) Plugin.Logger.LogInfo($"Leaning figure: now behind {_corner.What}, {_body.Where()}.");
                else _next = Raid.Clock + 2.5f;
                break;
        }
    }

    private void Peeking(float time)
    {
        // Slowly, with a stop half way, where only the hand and one eye show.
        float even = Mathf.Clamp01(time / LeanTime);
        _lean = Mathf.SmoothStep(0f, 1f, even) * 0.93f + 0.07f * Mathf.Sin(even * Mathf.PI * 1.5f) * (1f - even) + 0.07f * even;
        Pose(Mathf.Clamp01(_lean) + (even >= 1f ? 0.02f * Mathf.Sin(Raid.Clock * 1.7f) : 0f));

        bool watched = _lean > 0.35f && _body.Watched();
        float distance = _body.Distance();
        if (watched)
        {
            _unseen = 0f;
            _seen += Raid.Dt;
            // Only its head and shoulders are out. Not while the view merely sweeps across them.
            _met = _body.Centred(_body.Top + Vector3.down * 0.3f) ? _met + Raid.Dt : 0f;
            if (_met >= 0.1f) Slip($"looked straight at, {_seen:0.0} s after it came into view");
            else if (distance < 3.2f) Slip("walked up to");
            else if (_seen > 0.4f && Around()) Slip("you came round the corner");
            return;
        }
        _met = 0f;
        if (distance < 2.6f)
        {
            Slip("walked past");
            return;
        }
        _unseen += Raid.Dt;
        if (Raid.Clock >= _callAt && even >= 1f)
        {
            _callAt = Raid.Clock + Random.Range(7f, 11f);
            Audio.Play("breath", _corner.Edge - _corner.Cover * 0.25f, 0.5f, 3f, 28f, 0.8f, 1f);
        }
        // Not noticed, or the player has moved on.
        if (_unseen > 14f && _body.OffScreen() || _unseen > 5f && Around())
        {
            if (Put(out _)) Plugin.Logger.LogInfo($"Leaning figure: moved behind {_corner.What}, {_body.Where()}.");
            else
            {
                Plugin.Logger.LogInfo("Leaning figure: gone without being seen.");
                Reset();
            }
        }
    }

    /// <summary>The player has moved so far that the wall no longer covers it.</summary>
    private bool Around()
    {
        var eye = Raid.Camera.transform.position;
        return !Raid.Hidden(eye, _hiding + Vector3.up * 1.2f);
    }

    /// <summary>While it hides, the player walks about. Then it needs another place.</summary>
    private bool Moved()
    {
        if ((Raid.Feet - _spot).sqrMagnitude < 1.2f * 1.2f) return false;
        _spot = Raid.Feet;
        // Still covered from here, and its head would still be seen: then it stays.
        var eye = Raid.Camera.transform.position;
        float distance = _body.Distance();
        if (distance is > Closest and < Furthest && Covered(eye, _hiding, _corner.Cover, _corner.Width) && !Raid.Hidden(eye, _peak)) return false;
        if (Put(out _)) return true;
        _body.Hide();
        _next = Raid.Clock + 2f;
        Enter(State.Between);
        return true;
    }

    private static bool OnScreen(Vector3 point)
    {
        var at = Raid.Camera.WorldToViewportPoint(point);
        return at.z > 0f && at.x is > 0.08f and < 0.92f && at.y is > 0.02f and < 0.98f;
    }

    private void Slip(string why)
    {
        Plugin.Logger.LogInfo($"Leaning figure: {why}, {_body.Where()}, place {_done + 1} of {_times}, leaned out {_lean * 100f:0}%.");
        _from = _lean;
        _body.Eyes(false);
        Audio.Play("gone", _corner.Edge - _corner.Cover * 0.25f, 0.4f, 4f, 40f, 0.9f, 1.5f);
        Director.Scare(0.03f);
        Enter(State.Slipping);
    }

    // ---- The pose ----

    private void Pose(float lean)
    {
        var feet = Vector3.Lerp(_hiding, _leaning, Mathf.Clamp01(lean * 1.15f));
        Stand(feet, lean);
        // The hand comes first.
        float hand = Mathf.Clamp01(lean / 0.3f);
        var grip = _corner.Edge;
        grip.y = feet.y + 1.42f;
        grip += _corner.Cover * Mathf.Lerp(0.3f, -0.015f, hand);
        // On the far side of the edge, where the body is.
        var behind = _hiding - _corner.Edge;
        behind.y = 0f;
        behind -= _corner.Cover * Vector3.Dot(behind, _corner.Cover);
        _body.Grab(_side > 0f ? "R" : "L", grip + behind.normalized * 0.03f);
    }

    private void Stand(Vector3 feet, float lean)
    {
        _body.Side = _side;
        _body.Lean = Mathf.Max(0f, lean);
        _body.Place(feet, Raid.Facing(feet), 9);
    }

    // ---- Finding a corner ----

    private bool Put(out string why)
    {
        var eye = Raid.Camera.transform.position;
        int edges = 0, rooms = 0;
        var corners = Corners(eye, ref edges, ref rooms);
        corners.Sort((a, b) => Order(a).CompareTo(Order(b)));
        int rights = 0, unseen = 0, inside = 0, wrong = 0;
        foreach (var corner in corners)
            if (corner.Open > 0f) rights++;
        foreach (var corner in corners)
        {
            _body.Hide();
            _corner = corner;
            _hiding = corner.Feet;
            _body.Width = corner.Width;
            float turn = Raid.Facing(_hiding) * Mathf.Deg2Rad;
            var right = new Vector3(Mathf.Cos(turn), 0f, -Mathf.Sin(turn));
            _side = Vector3.Dot(right, corner.Cover) < 0f ? 1f : -1f;

            // Lean once unseen, to learn how far that brings the head.
            Stand(_hiding, 1f);
            float reach = Vector3.Dot(_body.Top - _hiding, -corner.Cover);
            if (reach < 0f)
            {
                // It went over to the wrong side.
                wrong++;
                _side = -_side;
                Stand(_hiding, 1f);
                reach = Vector3.Dot(_body.Top - _hiding, -corner.Cover);
            }
            float step = Mathf.Clamp(corner.Inside + Out - reach, 0f, corner.Trunk ? corner.Inside : Hidden - 0.12f);
            _leaning = _hiding - corner.Cover * step;
            Stand(_leaning, 1f);
            var head = _body.Top + Vector3.up * 0.1f;
            if (Raid.Hidden(eye, head))
            {
                unseen++;
                continue;
            }
            if (Physics.CheckSphere(head, 0.12f, Raid.Solid, QueryTriggerInteraction.Ignore))
            {
                inside++;
                continue;
            }
            _last = corner.Open;

            _peak = head;
            _step = step;
            bool roof = Physics.Raycast(_hiding + Vector3.up * 2f, Vector3.up, 8f, Raid.Solid, QueryTriggerInteraction.Ignore);
            _eyes = Raid.Night || roof && !Raid.Lit(_hiding);
            _lean = _seen = _unseen = _met = 0f;
            _callAt = Raid.Clock + 4f;
            _spot = Raid.Feet;
            Pose(0f);
            _body.Eyes(_eyes);
            _body.Show();
            Enter(State.Hiding);
            why = "";
            _report = $"Behind {corner.What}. {edges} edges, {rooms} places, {rights} of them open to the right. Passed over: {unseen} out of sight, {inside} too tight; {wrong} leaned the wrong way. It stands {Vector3.Distance(_hiding, corner.Edge):0.00} m from the edge, leans to its {(_side > 0f ? "right" : "left")}, head {reach:0.00} m out, step {step:0.00} m, {(_eyes ? "eyes" : "in the light")}{(Raid.Night ? ", at night" : "")}.";
            return true;
        }
        _body.Hide();
        why = edges == 0
            ? $"No wall corner or tree between {Closest:0} and {Furthest:0} m away."
            : $"No room to stand behind the {edges} corners and trees near you.";
        if (_state == State.Off) Plugin.Logger.LogInfo($"Leaning figure: found no place. {edges} edges, {rooms} with room behind.");
        return false;
    }

    /// <summary>In front of the player and not too far, but not always the same.</summary>
    private static float Order(Corner corner) => corner.Distance + (corner.Seen ? 0f : 30f) - (corner.Trunk && !Raid.Indoors ? 14f : 0f) + (corner.Open == _last ? 10f : 0f) + Mathf.Repeat(corner.Edge.x * 7.3f + corner.Edge.z * 3.1f + Raid.Clock, 6f);

    /// <summary>Looks all round, level with the eyes. Where one direction ends much sooner than the next, there is an edge.</summary>
    internal static List<Corner> Corners(Vector3 eye, ref int edges, ref int rooms)
    {
        var found = new List<Corner>();
        var far = new float[Rays];
        for (int i = 0; i < Rays; i++) far[i] = Look(eye, i * 360f / Rays, out _);
        for (int i = 0; i < Rays; i++)
        {
            int next = (i + 1) % Rays;
            bool first = far[i] < far[next];
            float near = first ? far[i] : far[next], beyond = first ? far[next] : far[i];
            if (beyond - near < 1.2f || near is < Closest or > WallFurthest) continue;

            // Halve the gap until the edge is exact.
            float wall = (first ? i : i + 1) * 360f / Rays, open = (first ? i + 1 : i) * 360f / Rays;
            Refine(eye, ref wall, ref open, near, beyond, out var edge);
            edges++;
            if (Room(eye, edge, Way(wall), wall > open ? 1f : -1f, out var corner))
            {
                rooms++;
                found.Add(corner);
            }
        }
        Trunks(eye, far, found, ref edges, ref rooms);
        return found;
    }

    private static void Refine(Vector3 eye, ref float wall, ref float open, float near, float beyond, out Vector3 edge)
    {
        Look(eye, wall, out edge);
        for (int k = 0; k < 8; k++)
        {
            float middle = (wall + open) * 0.5f;
            float distance = Look(eye, middle, out var hit);
            if (distance - near < (beyond - near) * 0.4f)
            {
                wall = middle;
                near = distance;
                edge = hit;
            }
            else open = middle;
        }
    }

    /// <summary>Something narrow that stands free on both sides, such as a tree or a pillar.</summary>
    private static void Trunks(Vector3 eye, float[] far, List<Corner> found, ref int edges, ref int rooms)
    {
        const float each = 360f / Rays;
        for (int i = 0; i < Rays; i++)
        {
            float near = far[i], left = far[(i + Rays - 1) % Rays];
            if (left - near < 1.2f || near is < Closest or > Furthest - 3f) continue;
            int last = i;
            while ((last - i + 1) * each * Mathf.Deg2Rad * near < 1.8f && Mathf.Abs(far[(last + 1) % Rays] - far[last % Rays]) < 0.6f) last++;
            float right = far[(last + 1) % Rays];
            if (right - far[last % Rays] < 1.2f) continue;

            float from = i * each, before = (i - 1) * each, to = last * each, after = (last + 1) * each;
            Refine(eye, ref from, ref before, near, left, out _);
            Refine(eye, ref to, ref after, far[last % Rays], right, out _);
            float half = (to - from) * 0.5f * Mathf.Deg2Rad, sine = Mathf.Sin(half);
            float middle = (from + to) * 0.5f, front = Look(eye, middle, out var bark);
            float radius = front * sine / (1f - sine);
            if (radius is < 0.13f or > 0.9f) continue;
            edges++;
            var way = Way(middle);
            string name = Physics.Raycast(eye, way, out var hit, front + 0.5f, Raid.Solid, QueryTriggerInteraction.Ignore) && hit.collider ? hit.collider.name : "?";
            float first = _last;
            if (!Tree(eye, bark + way * radius, way, radius, first, out var corner) && !Tree(eye, bark + way * radius, way, radius, -first, out corner)) continue;
            corner.What = $"something {radius * 2f:0.0} m wide ({name})";
            rooms++;
            found.Add(corner);
        }
    }

    /// <summary>Straight behind the trunk, and thin enough for it.</summary>
    private static bool Tree(Vector3 eye, Vector3 center, Vector3 way, float radius, float turned, out Corner corner)
    {
        corner = default;
        var cover = Vector3.Cross(Vector3.up, way) * turned;
        var over = center + way * (radius + Back);
        if (!Physics.Raycast(over, Vector3.down, out var ground, 4.5f, Raid.Solid, QueryTriggerInteraction.Ignore) || ground.normal.y < 0.82f) return false;
        var feet = ground.point;
        if (Mathf.Abs(feet.y - Raid.Feet.y) > 2.5f || !Free(feet, 0.17f)) return false;
        float width = Mathf.Clamp(radius / 0.26f, 0.5f, 1f);
        var head = feet + Vector3.up * 1.75f - cover * (radius + 0.2f);
        if (Raid.Blocked(feet + Vector3.up * 1.75f, head) || Raid.Hidden(eye, head)) return false;
        if (!Covered(eye, feet, cover, width) || Raid.BotWithin(feet, 5f)) return false;
        var edge = center - cover * radius;
        corner = new Corner
        {
            Edge = edge, Feet = feet, Cover = cover, Distance = Vector3.Distance(eye, center), Seen = OnScreen(edge), Inside = radius,
            Trunk = true, Center = center, Radius = radius, Turned = turned, Width = width,
        };
        return true;
    }

    /// <summary>It goes round the tree as the player walks, and keeps the trunk between them.</summary>
    private void Circle()
    {
        var way = _corner.Center - Raid.Camera.transform.position;
        way.y = 0f;
        way = way.normalized;
        var goal = _corner.Center + way * (_corner.Radius + Back);
        goal.y = _hiding.y;
        var move = Vector3.ClampMagnitude(goal - _hiding, 1.8f * Raid.Dt);
        if (move.sqrMagnitude < 0.0000001f) return;
        var to = _hiding + move;
        if (Physics.Raycast(to + Vector3.up * 1.2f, Vector3.down, out var ground, 2.4f, Raid.Solid, QueryTriggerInteraction.Ignore)) to.y = ground.point.y;
        _peak += to - _hiding;
        _hiding = to;
        _corner.Cover = Vector3.Cross(Vector3.up, way) * _corner.Turned;
        _corner.Edge = _corner.Center - _corner.Cover * _corner.Radius;
        _leaning = _hiding - _corner.Cover * _step;
    }

    /// <summary>Nothing solid where it would stand.</summary>
    private static bool Free(Vector3 feet, float around)
    {
        for (float height = 0.5f; height < 1.9f; height += 0.27f)
            if (Physics.CheckSphere(feet + Vector3.up * height, around, Raid.Solid, QueryTriggerInteraction.Ignore)) return false;
        return true;
    }

    private static Vector3 Way(float degrees) => Quaternion.AngleAxis(degrees, Vector3.up) * Vector3.forward;

    private static float Look(Vector3 eye, float degrees, out Vector3 at)
    {
        at = eye + Way(degrees) * Furthest;
        if (!Raid.Strike(eye, at, out var hit)) return Furthest;
        at = hit.point;
        return Vector3.Distance(eye, at);
    }

    /// <summary>Can it stand behind this edge, unseen from head to foot?</summary>
    private static bool Room(Vector3 eye, Vector3 edge, Vector3 way, float turned, out Corner corner)
    {
        corner = default;
        // To the right of the view, if the wall is on that side.
        var cover = Vector3.Cross(Vector3.up, way) * turned;
        foreach (float depth in new[] { 0.4f, 0.6f, 0.9f, 1.3f })
        {
            var line = edge + way * depth;
            var over = line + cover * Hidden;
            // From the open side to where it stands there must be nothing.
            if (Raid.Blocked(line - cover * 0.2f, over + cover * 0.25f)) continue;
            if (!Physics.Raycast(over, Vector3.down, out var ground, 3f, Raid.Solid, QueryTriggerInteraction.Ignore) || ground.normal.y < 0.95f) continue;
            var feet = ground.point;
            if (Mathf.Abs(feet.y - Raid.Feet.y) > 1.2f) continue;
            if (!Free(feet, 0.2f)) continue;
            // The whole way out has to be free, and seen by the player at the end.
            var head = feet + Vector3.up * 1.75f - cover * (Hidden + 0.2f);
            if (Raid.Blocked(feet + Vector3.up * 1.75f, head) || Raid.Hidden(eye, head)) continue;
            if (!Covered(eye, feet, cover, 1f) || Raid.BotWithin(feet, 5f)) continue;
            corner = new Corner { Edge = edge, Feet = feet, Cover = cover, Distance = Vector3.Distance(eye, edge), Seen = OnScreen(edge), Inside = Hidden, Width = 1f, Turned = turned, What = "a corner" };
            return true;
        }
        return false;
    }

    private static bool Covered(Vector3 eye, Vector3 feet, Vector3 cover, float width)
    {
        cover *= 0.24f * width;
        foreach (float height in new[] { 0.25f, 0.8f, 1.4f, 2.1f })
            if (!Raid.Hidden(eye, feet + Vector3.up * height - cover) || !Raid.Hidden(eye, feet + Vector3.up * height + cover)) return false;
        return true;
    }

    /// <summary>True if the shot was meant for it, which is no fight.</summary>
    internal static bool HeardShot(Vector3 from, Vector3 way)
    {
        var live = _live;
        if (live is not { _state: State.Peeking } || !Raid.Ready || live._body is not { Alive: true }) return false;
        if ((from - Raid.Head).sqrMagnitude > 9f || way.sqrMagnitude < 0.0001f || !live._body.Hit(from, way.normalized)) return false;
        live.Slip("shot at");
        return true;
    }

    protected override void Reset()
    {
        _state = State.Off;
        _live = null;
        _body?.Destroy();
        _body = null;
    }
}

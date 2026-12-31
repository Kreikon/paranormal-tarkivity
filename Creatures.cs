using System.Collections.Generic;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>A black figure that comes, moves and dissolves. Nothing touches it and it touches nothing.</summary>
internal abstract class Creature : Haunt
{
    internal override bool ShowsFigure => true;
    private static readonly List<Creature> Live = new();

    protected Dummy _body;
    protected float _since;
    private float _fade = -1f, _fadeTime;
    private float _nextTick;
    private int _step;

    internal override bool Running => _body != null;
    protected bool Fading => _fade >= 0f;

    protected void Make(string name, float size, float head = 1f)
    {
        _body = Dummy.Make(name, false, true);
        _body.Size = size;
        if (head != 1f) _body.Head(head);
        _fade = -1f;
        _step = 0;
        Live.Add(this);
    }

    protected override void Run()
    {
        if (!_body.Alive)
        {
            Reset();
            return;
        }
        if (!Fading && Raid.InFight) Dissolve("a fight started", 0.3f);
        if (Fading)
        {
            float gone = (Raid.Clock - _fade) / _fadeTime;
            if (gone < 1f)
            {
                _body.Darken(1f, Mathf.Max(0.01f, Mathf.Lerp(1f - Solid, 1f, gone)));
                Fade();
                return;
            }
            After();
            Reset();
            return;
        }
        Move();
    }

    protected abstract void Move();
    /// <summary>How much of it there was when it began to dissolve.</summary>
    protected virtual float Solid => 1f;
    /// <summary>While it dissolves.</summary>
    protected virtual void Fade() { }
    /// <summary>When nothing is left of it.</summary>
    protected virtual void After() { }

    protected void Dissolve(string why, float time)
    {
        if (Fading) return;
        Plugin.Logger.LogInfo($"{Name}: gone, {why}, {_body.Where()}.");
        _body.Eyes(false);
        if (!_body.Shown) time = 0.01f;
        _fade = Raid.Clock;
        _fadeTime = time;
    }

    /// <summary>One quick tap for each step it takes.</summary>
    protected void Patter(float stride, float volume, float pitch)
    {
        int step = Mathf.FloorToInt(stride);
        if (step == _step || Raid.Clock < _nextTick) return;
        _step = step;
        _nextTick = Raid.Clock + 0.085f;
        Audio.Play("step", _body.Feet, volume, 2.5f, 35f, pitch * Random.Range(0.92f, 1.08f), 1f);
    }

    /// <summary>True if the shot was meant for one of them, which is no fight.</summary>
    internal static bool HeardShot(Vector3 from, Vector3 way)
    {
        if (!Raid.Ready || way.sqrMagnitude < 0.0001f || (from - Raid.Head).sqrMagnitude > 9f) return false;
        foreach (var creature in Live)
        {
            if (creature._body is not { Alive: true, Shown: true } || creature.Fading || !creature._body.Hit(from, way.normalized)) continue;
            creature.Dissolve("shot at", 0.25f);
            return true;
        }
        return false;
    }

    protected override void Reset()
    {
        Live.Remove(this);
        _body?.Destroy();
        _body = null;
        _fade = -1f;
    }
}

/// <summary>Ways along a floor or a ceiling, in short steps.</summary>
internal static class Trail
{
    internal const float Step = 0.4f;

    /// <summary>On from the last point towards somewhere, as far as there is floor and nothing in the way. True if it got there.</summary>
    internal static bool Floor(List<Vector3> points, Vector3 to, float high)
    {
        for (int i = 0; i < 90; i++)
        {
            var from = points[^1];
            var way = to - from;
            way.y = 0f;
            float left = way.magnitude;
            if (left < 0.05f) return true;
            var next = from + way / left * Mathf.Min(Step, left);
            if (Raid.Blocked(from + Vector3.up * 0.45f, next + Vector3.up * 0.45f) || Raid.Blocked(from + Vector3.up * high, next + Vector3.up * high)) return false;
            if (!Ground(next, from.y, out var ground, out _)) return false;
            points.Add(ground);
        }
        return false;
    }

    /// <summary>The floor under a point, no more than a step above or below a height.</summary>
    internal static bool Ground(Vector3 at, float height, out Vector3 ground, out Vector3 normal)
    {
        ground = normal = default;
        at.y = height + 0.5f;
        if (!Physics.Raycast(at, Vector3.down, out var hit, 1.05f, Raid.Solid, QueryTriggerInteraction.Ignore) || hit.normal.y < 0.7f) return false;
        ground = hit.point;
        normal = hit.normal;
        return true;
    }

    /// <summary>The ceiling over a point on the floor.</summary>
    internal static bool Above(Vector3 floor, out Vector3 ceiling)
    {
        ceiling = default;
        if (!Physics.Raycast(floor + Vector3.up * 1.2f, Vector3.up, out var hit, 4.6f, Raid.Solid, QueryTriggerInteraction.Ignore) || hit.normal.y > -0.9f) return false;
        ceiling = hit.point;
        return ceiling.y - floor.y > 2.1f;
    }

    /// <summary>On along a ceiling, until it ends, drops or something hangs in the way.</summary>
    internal static void Ceiling(List<Vector3> points, Vector3 way, float length)
    {
        way.y = 0f;
        way.Normalize();
        for (float done = 0f; done < length; done += Step)
        {
            var from = points[^1];
            var next = from + way * Step;
            var below = Vector3.down * 0.32f;
            if (Raid.Blocked(from + below, next + below)) return;
            if (!Physics.Raycast(next + below, Vector3.up, out var hit, 0.75f, Raid.Solid, QueryTriggerInteraction.Ignore) || hit.normal.y > -0.9f) return;
            points.Add(hit.point);
        }
    }

    internal static float Length(List<Vector3> points)
    {
        float length = 0f;
        for (int i = 1; i < points.Count; i++) length += Vector3.Distance(points[i - 1], points[i]);
        return length;
    }

    /// <summary>The point so many metres along, and which way it goes on from there.</summary>
    internal static Vector3 At(List<Vector3> points, float along, out Vector3 way)
    {
        way = Vector3.forward;
        for (int i = 1; i < points.Count; i++)
        {
            var part = points[i] - points[i - 1];
            float length = part.magnitude;
            if (length < 0.001f) continue;
            way = part / length;
            if (along <= length) return points[i - 1] + way * Mathf.Max(0f, along);
            along -= length;
        }
        return points[^1];
    }
}

/// <summary>
/// Something small runs past, laughing: across the player's view from one hiding place to another, or by
/// them and away down the hallway.
/// </summary>
internal sealed class Runner : Creature
{
    internal override string Name => "Small figure";
    protected override string About => "A small black figure runs across your view or away down the hallway, laughing. It is gone where it ran to. It cannot hurt you.";
    protected override float MinDread => 0.2f;
    protected override float Weight => 1.4f;
    protected override float Cooldown => 240f;
    internal override float Relief => 0.05f;

    private const float Speed = 4.3f, Tall = 1f, StepLength = 0.8f;

    private readonly List<Vector3> _way = new();
    private float _along, _length, _goAt, _heading, _pace, _turn;
    private Vector3 _end;
    /// <summary>The two ways take turns.</summary>
    private bool _hall;

    protected override bool TryStart(float power)
    {
        if (Raid.InFight)
        {
            Detail = "Not during a fight.";
            return false;
        }
        bool hall = _hall;
        string kind = null;
        for (int i = 0; i < 2 && kind == null; i++, hall = !hall)
        {
            if (hall && !Plugin.JumpScares.Value) continue;
            if (hall ? Away() : Across()) kind = hall ? "past you and away" : "across your view";
        }
        if (kind == null)
        {
            Detail = "No free way to run in front of you. Look down a hallway or into an open room.";
            return false;
        }
        _hall = !kind.StartsWith("past");
        Make("ParanormalRunner", 0.6f, 1.12f);
        _length = Trail.Length(_way);
        _along = _pace = _turn = 0f;
        _end = _way[^1];
        _goAt = Raid.Clock + 0.2f;
        Trail.At(_way, 0f, out var way);
        _heading = Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg;
        Stand();
        _body.Eyes(true);
        _body.Show();
        Audio.Play("laugh", _way[0] + Vector3.up, 0.85f, 4f, 55f, 1.08f, 1.5f);
        Detail = $"It runs {kind}, {_length:0} m, from {_body.Where()}.";
        return true;
    }

    protected override void Move()
    {
        if (Raid.Clock < _goAt) return;
        _pace = Mathf.MoveTowards(_pace, Speed, 13f * Raid.Dt);
        _along += _pace * Raid.Dt;
        Stand();
        Patter(_body.Stride, 0.4f, 1.45f);
        if (_along >= _length) Dissolve("it got away", _body.Watched() ? 0.3f : 0.01f);
        else if (_along > 2f && _body.Distance() < 1f) Dissolve("you got in its way", 0.2f);
    }

    protected override void Fade()
    {
        // It does not stop for that.
        _along = Mathf.Min(_length, _along + _pace * Raid.Dt);
        Stand();
    }

    protected override void After() => Audio.Play("laugh", _end + Vector3.up, 0.5f, 4f, 50f, 0.86f, 1.5f);

    private void Stand()
    {
        var at = Trail.At(_way, _along, out var way);
        _heading = Mathf.LerpAngle(_heading, Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg, Mathf.Clamp01(Raid.Dt * 12f));
        _body.Stride = _along / StepLength;
        _body.Place(at, _heading, 11);
        // It keeps its eyes on the player as far as a neck turns, and looks ahead again once they are behind it.
        var to = Raid.Camera.transform.position - _body.Top;
        float wanted = Mathf.DeltaAngle(_heading, Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg);
        wanted = Mathf.Abs(wanted) > 125f ? 0f : Mathf.Clamp(wanted, -78f, 78f);
        _turn = Mathf.Lerp(_turn, wanted, Mathf.Clamp01(Raid.Dt * 7f));
        float level = Mathf.Sqrt(to.x * to.x + to.z * to.z), rise = Mathf.Clamp(to.y / Mathf.Max(1f, level), -0.4f, 0.4f) * Mathf.Clamp01(Mathf.Abs(_turn) / 40f + (wanted == 0f ? 0f : 0.4f));
        _body.Stare(_body.Top + Quaternion.Euler(0f, _heading + _turn, 0f) * Vector3.forward + Vector3.up * rise, 0f);
    }

    /// <summary>Unseen from where the player is: behind something, or next to the picture.</summary>
    private static bool Out(Vector3 eye, Vector3 feet, out bool covered)
    {
        covered = Raid.Hidden(eye, feet + Vector3.up * 0.4f) && Raid.Hidden(eye, feet + Vector3.up * 1.15f);
        return covered || !Raid.InView(feet + Vector3.up * 0.7f);
    }

    /// <summary>From one side of the view to the other, some way off.</summary>
    private bool Across()
    {
        var eye = Raid.Camera.transform.position;
        float bestScore = 0f;
        var best = new List<Vector3>();
        for (int i = 0; i < 60; i++)
        {
            var ahead = Raid.Direction(Random.Range(-28f, 28f));
            float distance = Random.Range(Plugin.JumpScares.Value ? 5f : 9f, 17f);
            var over = eye + ahead * distance;
            if (Raid.Hidden(eye, over) || !Physics.Raycast(over, Vector3.down, out var hit, 4f, Raid.Solid, QueryTriggerInteraction.Ignore) || hit.normal.y < 0.8f) continue;
            if (Raid.Hidden(eye, hit.point + Vector3.up * 0.7f) || Raid.BotWithin(hit.point, 8f)) continue;
            var aside = Quaternion.AngleAxis(Random.Range(-35f, 35f), Vector3.up) * Vector3.Cross(Vector3.up, ahead);
            if (!Half(eye, hit.point, aside, out var one, out bool coveredOne) || !Half(eye, hit.point, -aside, out var two, out bool coveredTwo)) continue;
            one.Reverse();
            one.AddRange(two.GetRange(1, two.Count - 1));
            float length = Trail.Length(one);
            if (length < 2.5f) continue;
            // Best from cover to cover, close enough to be seen well.
            float score = (coveredOne ? 2f : 0.5f) + (coveredTwo ? 2.5f : 0.5f) + 3f * Mathf.Clamp01(length / 9f) + Mathf.Clamp01(1f - Mathf.Abs(distance - 9f) / 9f);
            if (score <= bestScore) continue;
            bestScore = score;
            best = one;
        }
        if (bestScore <= 0f) return false;
        _way.Clear();
        _way.AddRange(best);
        if (Random.value < 0.5f) _way.Reverse();
        return true;
    }

    private static bool Half(Vector3 eye, Vector3 middle, Vector3 way, out List<Vector3> points, out bool covered)
    {
        points = new List<Vector3> { middle };
        covered = false;
        Trail.Floor(points, middle + way * 14f, Tall);
        for (int i = 1; i < points.Count; i++)
        {
            if (!Out(eye, points[i], out covered)) continue;
            // One step more, to be well out of sight.
            int keep = Mathf.Min(points.Count, i + 2);
            points.RemoveRange(keep, points.Count - keep);
            return true;
        }
        return false;
    }

    /// <summary>From behind the player, close past them, and away from them until something hides it.</summary>
    private bool Away()
    {
        var eye = Raid.Camera.transform.position;
        float bestLength = 0f;
        for (int i = 0; i < 40; i++)
        {
            float side = Random.value < 0.5f ? 1f : -1f;
            var start = Raid.Feet + Raid.Direction(side * Random.Range(125f, 160f)) * Random.Range(1.8f, 3.5f);
            if (Raid.Blocked(Raid.Head, start + Vector3.up * 1.2f) || !Trail.Ground(start, Raid.Feet.y, out start, out _)) continue;
            var way = new List<Vector3> { start };
            // Beside them, not through them.
            if (!Trail.Floor(way, Raid.Feet + Raid.Direction(side * 90f) * 1.15f, Tall)) continue;
            Trail.Floor(way, Raid.Feet + Raid.Direction(side * 90f) * 0.8f + Raid.Direction(Random.Range(-14f, 14f)) * 22f, Tall);
            for (int k = 8; k < way.Count; k++)
            {
                if (!Raid.Hidden(eye, way[k] + Vector3.up * 0.4f) || !Raid.Hidden(eye, way[k] + Vector3.up * 1.15f)) continue;
                way.RemoveRange(k + 1, way.Count - k - 1);
                break;
            }
            float length = Trail.Length(way);
            if (length < 9f || length <= bestLength || Raid.BotWithin(way[^1], 6f)) continue;
            bestLength = length;
            _way.Clear();
            _way.AddRange(way);
        }
        return bestLength > 0f;
    }
}

/// <summary>
/// Something on all fours crawls round a corner, looks at the player, and comes at them faster than anyone
/// can run. It is gone just before it reaches them.
/// </summary>
internal sealed class Crawler : Creature
{
    private enum State { Hiding, Turning, Staring, Chasing }

    internal override string Name => "Crawler";
    protected override string About => "A black figure on all fours crawls round a corner, stares, and rushes at you very fast. It fades out just before it reaches you and cannot hurt you. Needs Jump scares.";
    protected override float MinDread => 0.45f;
    protected override float Weight => 1.1f;
    protected override float Cooldown => 420f;
    internal override float Relief => 0.13f;

    private const float Slow = 1.9f, Fast = 11.5f, Rise = 0.45f, FadeAt = 2.7f, Nearest = 0.9f, Low = 0.75f;

    private readonly List<Vector3> _way = new();
    private State _state;
    private Vector3 _at, _heading, _normal, _spot;
    private float _along, _length, _stride, _until, _seen, _run;

    protected override bool TryStart(float power)
    {
        if (!Plugin.JumpScares.Value)
        {
            Detail = "Only with Jump scares on.";
            return false;
        }
        if (Raid.InFight)
        {
            Detail = "Not during a fight.";
            return false;
        }
        if (!Find(out string why))
        {
            Detail = why;
            return false;
        }
        Make("ParanormalCrawler", 0.95f);
        _until = Raid.Clock + 60f;
        Hide();
        Detail = $"It is behind a corner, {_body.Where()}.";
        return true;
    }

    internal override bool Poke()
    {
        if (!Running || Fading) return false;
        Detail = $"It is {_body.Where()}.";
        return true;
    }

    private void Hide()
    {
        _along = _stride = _seen = _run = 0f;
        _length = Trail.Length(_way);
        _at = _way[0];
        Trail.At(_way, 0f, out _heading);
        _normal = Vector3.up;
        _spot = Raid.Feet;
        _since = Raid.Clock;
        _state = State.Hiding;
        _body.Hide();
        Stand();
    }

    /// <summary>It waits unseen, and nothing has to wait for it.</summary>
    internal override bool Busy => Running && _state != State.Hiding;

    private void Enter(State state)
    {
        _state = state;
        _since = Raid.Clock;
    }

    /// <summary>A corner with a way from behind it to the player.</summary>
    private bool Find(out string why)
    {
        var eye = Raid.Camera.transform.position;
        int edges = 0, rooms = 0;
        var corners = Leaner.Corners(eye, ref edges, ref rooms);
        corners.RemoveAll(corner => corner.Trunk || corner.Distance < 6f);
        corners.Sort((a, b) => Order(a).CompareTo(Order(b)));
        foreach (var corner in corners)
        {
            // From further back, as it is longer than it is high.
            _way.Clear();
            _way.Add(corner.Feet);
            Trail.Floor(_way, corner.Feet + corner.Cover * 0.8f, Low);
            _way.Reverse();
            var open = corner.Feet - corner.Cover * (corner.Inside + 0.5f);
            if (!Trail.Floor(_way, open, Low)) continue;
            // Only tried out: later it comes to wherever the player is then.
            var rush = new List<Vector3> { _way[^1] };
            Trail.Floor(rush, Raid.Feet, Low);
            var left = rush[^1] - Raid.Feet;
            left.y = 0f;
            if (left.magnitude > 1.2f) continue;
            why = "";
            return true;
        }
        why = corners.Count == 0 ? "No corner to come round between 6 and 22 m away." : $"No free way to you from the {corners.Count} corners around.";
        return false;
    }

    /// <summary>In front of the player, about 12 m away.</summary>
    private static float Order(Leaner.Corner corner) => Mathf.Abs(corner.Distance - 12f) + (corner.Seen ? 0f : 25f);

    protected override void Move()
    {
        float time = Raid.Clock - _since;
        switch (_state)
        {
            case State.Hiding:
                if ((Raid.Feet - _spot).sqrMagnitude > 1.5f * 1.5f)
                {
                    _spot = Raid.Feet;
                    if (Find(out _)) Hide();
                    else Dissolve("no way to you any more", 0.01f);
                    break;
                }
                if (Raid.Clock > _until)
                {
                    Dissolve("you never looked", 0.01f);
                    break;
                }
                var at = Raid.Camera.WorldToViewportPoint(_way[^1] + Vector3.up * 0.4f);
                if (at.z <= 0f || at.x is < 0.12f or > 0.88f || at.y is < 0.02f or > 0.98f) _since = Raid.Clock;
                else if (time > 0.5f)
                {
                    Plugin.Logger.LogInfo($"Crawler: comes round the corner, {_body.Where()}.");
                    Audio.Play("creak", _at + Vector3.up * 0.4f, 0.5f, 3f, 35f, 0.7f, 1.5f);
                    _body.Eyes(false);
                    _body.Show();
                    _body.Darken(0f, 0f);
                    Enter(State.Turning);
                }
                break;
            case State.Turning:
                // In jerks: a few quick steps, a halt.
                float jerk = Mathf.Repeat(time, 0.75f) < 0.45f ? 1.6f : 0.05f;
                float step = Slow * jerk * Raid.Dt;
                _along += step;
                _stride += step / 0.42f;
                _at = Trail.At(_way, _along, out var way);
                _heading = Vector3.Slerp(_heading, way, Mathf.Clamp01(Raid.Dt * 8f));
                Stand();
                Patter(_stride, 0.35f, 1.2f);
                // Out of the dark, should there be too little room behind the wall.
                if (time < 0.4f) _body.Darken(time / 0.4f, 0f);
                else if (time - Raid.Dt < 0.4f)
                {
                    _body.Darken(1f, 0f);
                    _body.Eyes(true);
                }
                if (_along >= _length) Enter(State.Staring);
                break;
            case State.Staring:
                var to = Flat(Raid.Camera.transform.position - _at);
                _heading = Vector3.Slerp(_heading, to.normalized, Mathf.Clamp01(Raid.Dt * 5f));
                Stand();
                if (_body.Watched()) _seen += Raid.Dt;
                if (_seen > 0.45f && time > 0.6f)
                {
                    Plugin.Logger.LogInfo($"Crawler: rushes at you, {_body.Where()}.");
                    Audio.Play("scream", _body.Top, 0.9f, 6f, 90f, 1.15f, 1.5f);
                    Enter(State.Chasing);
                }
                else if (time > 14f) Dissolve("you did not look at it", 0.3f);
                break;
            case State.Chasing:
                float left = Rush();
                if (left < FadeAt) Dissolve("just before it reached you", 0.24f);
                else if (time > 6f) Dissolve("you were too far", 0.3f);
                break;
        }
    }

    private static Vector3 Flat(Vector3 way)
    {
        way.y = 0f;
        return way;
    }

    /// <summary>Straight at the player. How far it still has to go.</summary>
    private float Rush()
    {
        var to = Flat(Raid.Camera.transform.position - _at);
        float left = to.magnitude;
        _run = Mathf.MoveTowards(_run, Fast, Fast / Rise * Raid.Dt);
        float step = Mathf.Min(_run * Raid.Dt, Mathf.Max(0f, left - Nearest));
        var way = left > 0.01f ? to / left : _heading;
        var next = _at + way * step;
        if (Raid.Blocked(_at + Vector3.up * 0.55f, next + Vector3.up * 0.55f + way * 0.35f) || !Trail.Ground(next, _at.y, out var ground, out var normal))
        {
            if (!Fading) Dissolve("something is in its way", 0.2f);
            return left;
        }
        ground.y = Mathf.Lerp(_at.y, ground.y, Mathf.Clamp01(Raid.Dt * 18f));
        _at = ground;
        _normal = Vector3.Slerp(_normal, normal, Mathf.Clamp01(Raid.Dt * 10f));
        _heading = Vector3.Slerp(_heading, way, Mathf.Clamp01(Raid.Dt * 14f));
        _stride += step / 0.95f;
        Stand();
        if (!Fading) Patter(_stride, 0.6f, 1.1f);
        return left;
    }

    protected override void Fade()
    {
        if (_state == State.Chasing) Rush();
    }

    protected override void After()
    {
        if (_state != State.Chasing) return;
        Audio.Play("breath", Raid.Head + Raid.Behind(25f) * 0.5f, 0.9f, 1.5f, 15f, 0.8f, 1f);
        Director.Scare(0.05f);
    }

    private void Stand()
    {
        _body.Stride = _stride;
        _body.Cling(_at, _heading, _normal);
        // The head twitches, more the closer it is to rushing.
        float twitch = _state == State.Hiding ? 0f : 14f * (Mathf.PerlinNoise(Raid.Clock * 13f, 0.3f) - 0.5f);
        _body.Stare(Raid.Camera.transform.position, (_state == State.Staring ? 38f : 16f) + twitch);
    }
}

/// <summary>
/// Something hangs from the ceiling and looks down. It is gone once the player looks straight at it. Left in the
/// corner of their eye, it scuttles along the ceiling, over their head, and is gone behind them.
/// </summary>
internal sealed class CeilingCrawler : Creature
{
    private enum State { Hanging, Creeping, Dashing }

    internal override string Name => "Ceiling crawler";
    protected override string About => "A black figure clings to the ceiling and stares at you. It vanishes when you look straight at it. Left at the edge of your view, it scuttles over your head. Needs a ceiling over you, not too high. It cannot hurt you.";
    protected override float MinDread => 0.35f;
    protected override float Weight => 1.3f;
    protected override float Cooldown => 360f;
    internal override float Relief => 0.08f;
    /// <summary>It may hang there unnoticed for a while.</summary>
    internal override bool Busy => Running && (_state == State.Dashing || Fading);

    private const float Closest = 4f, Furthest = 12f, Beyond = 5f, FadeInTime = 1.6f;

    private readonly List<Vector3> _way = new();
    private State _state;
    private Vector3 _at, _heading;
    private float _along, _length, _stride, _until, _seen, _run, _nextNoise, _shown, _met;
    private bool _over;

    /// <summary>Seconds in the corner of the player's eye until it comes.</summary>
    private const float Bold = 4.5f;

    protected override float Solid => _shown;

    protected override bool TryStart(float power)
    {
        if (Raid.InFight)
        {
            Detail = "Not during a fight.";
            return false;
        }
        if (!Trail.Above(Raid.Feet, out var above))
        {
            Detail = "There is no ceiling over you between 2 and 6 m up.";
            return false;
        }
        if (!Find(above, out string why))
        {
            Detail = why;
            return false;
        }
        Make("ParanormalCeiling", 0.92f);
        _state = State.Hanging;
        _since = Raid.Clock;
        _until = Raid.Clock + 75f;
        _along = _stride = _seen = _run = _met = 0f;
        _over = false;
        _at = Trail.At(_way, 0f, out _heading);
        Stand();
        _shown = _body.OffScreen() ? 1f : 0f;
        _body.Eyes(_shown >= 1f);
        _body.Show();
        if (_shown < 1f) _body.Darken(0f, 0f);
        _nextNoise = Raid.Clock + 1.2f;
        Detail = $"It is on the ceiling, {_body.Where()}, {above.y - Raid.Feet.y:0.0} m up.";
        return true;
    }

    internal override bool Poke()
    {
        if (!Running || Fading) return false;
        Detail = $"It is on the ceiling, {_body.Where()}.";
        return true;
    }

    /// <summary>A stretch of ceiling that ends over the player and goes on behind them.</summary>
    private bool Find(Vector3 above, out string why)
    {
        var eye = Raid.Camera.transform.position;
        float bestScore = 0f, longest = 0f;
        for (int i = 0; i < 24; i++)
        {
            float angle = i * 15f;
            var way = Raid.Direction(angle);
            var out1 = new List<Vector3> { above };
            Trail.Ceiling(out1, way, Random.Range(Closest + 2f, Furthest));
            float length = Trail.Length(out1);
            longest = Mathf.Max(longest, length);
            if (length < Closest || Raid.BotWithin(out1[^1], 6f)) continue;
            // The body needs room, and the player a clear look at it.
            var end = out1[^1] + Vector3.down * 0.35f;
            if (Raid.Hidden(eye, end) || Physics.CheckSphere(end, 0.25f, Raid.Solid, QueryTriggerInteraction.Ignore)) continue;
            float ahead = Mathf.Abs(Mathf.DeltaAngle(0f, angle));
            // Just outside the picture is best, then in it but not where the player looks, then behind.
            float score = length / Furthest + (ahead is > 40f and < 100f ? 1.2f : ahead <= 20f ? 0.5f : ahead <= 40f ? 1f : 0.3f) + Random.Range(0f, 0.3f);
            if (score <= bestScore) continue;
            bestScore = score;
            var on = new List<Vector3> { above };
            Trail.Ceiling(on, -way, Beyond);
            out1.Reverse();
            out1.AddRange(on.GetRange(1, on.Count - 1));
            _way.Clear();
            _way.AddRange(out1);
        }
        _length = Trail.Length(_way);
        why = bestScore > 0f ? "" : $"The ceiling is not free for long enough, {longest:0.0} m at most.";
        return bestScore > 0f;
    }

    protected override void Move()
    {
        float time = Raid.Clock - _since;
        if (_shown < 1f)
        {
            _shown = Mathf.Min(1f, _shown + Raid.Dt / FadeInTime);
            _body.Darken(_shown, 0f);
            if (_shown >= 1f) _body.Eyes(true);
        }
        bool watched = _shown > 0.6f && _body.Watched();
        // Whatever it does, a straight look is the end of it. Not while the view merely sweeps across it.
        _met = watched && _body.Centred(_body.Middle) ? _met + Raid.Dt : 0f;
        if (_met >= 0.1f)
        {
            Audio.Play("gone", _body.Top, 0.45f, 3f, 35f, 0.85f, 1.2f);
            Director.Scare(0.03f);
            Dissolve($"looked straight at while {_state.ToString().ToLowerInvariant()}, {_seen:0.0} s after it came into view", 0.2f);
            return;
        }
        if (_state != State.Dashing)
        {
            if (Raid.Clock > _until || _body.Distance() > Furthest + 10f)
            {
                Dissolve(_seen > 0.3f ? "its time is up" : "you never saw it", 0.4f);
                return;
            }
            if (watched) _seen += Raid.Dt;
            if (_seen > Bold && Plugin.JumpScares.Value) Dash();
        }
        switch (_state)
        {
            case State.Hanging:
                Stand();
                if (Raid.Clock >= _nextNoise)
                {
                    _nextNoise = Raid.Clock + Random.Range(3.5f, 6f);
                    Audio.Play("creak", _at + Vector3.down * 0.4f, 0.45f, 3f, 30f, 1.3f, 1.2f);
                }
                if (time > 12f && !watched)
                {
                    _state = State.Creeping;
                    _since = Raid.Clock;
                }
                break;
            case State.Creeping:
                // Nobody looks: it comes closer, and stops whenever it is looked at.
                if (!watched && Flat(_at - Raid.Feet).magnitude > 3.2f && _along < _length - 0.5f)
                {
                    Advance(0.9f * (Mathf.Repeat(time, 1.1f) < 0.6f ? 1.7f : 0f));
                    Patter(_stride, 0.3f, 1.3f);
                }
                Stand();
                break;
            case State.Dashing:
                _run = Mathf.MoveTowards(_run, 7.5f, 16f * Raid.Dt);
                Advance(_run);
                Stand();
                Patter(_stride, 0.55f, 1.25f);
                if (!_over && Flat(_at - Raid.Feet).magnitude < 1f)
                {
                    _over = true;
                    Audio.Play("breath", _at + Vector3.down * 0.5f, 0.9f, 2f, 18f, 0.8f, 1f);
                    Director.Scare(0.04f);
                }
                if (_along >= _length) Dissolve(_over ? "it went over you" : "the ceiling ends", 0.25f);
                break;
        }
    }

    /// <summary>From where it is over the player as they stand now, if the ceiling allows, else along the old way.</summary>
    private void Dash()
    {
        var to = Flat(Raid.Feet - _at);
        if (to.magnitude > 0.5f)
        {
            var points = new List<Vector3> { _at };
            Trail.Ceiling(points, to, to.magnitude + Beyond);
            if (Trail.Length(points) > to.magnitude + 0.8f)
            {
                _way.Clear();
                _way.AddRange(points);
                _along = 0f;
                _length = Trail.Length(_way);
            }
        }
        Plugin.Logger.LogInfo($"Ceiling crawler: comes along the ceiling, {_body.Where()}, {_length - _along:0.0} m to go.");
        Audio.Play("scream", _body.Top, 0.55f, 4f, 60f, 1.3f, 1f);
        _state = State.Dashing;
        _since = Raid.Clock;
    }

    private void Advance(float speed)
    {
        float step = speed * Raid.Dt;
        _along = Mathf.Min(_length, _along + step);
        _stride += step / 0.6f;
        _at = Trail.At(_way, _along, out var way);
        _heading = Vector3.Slerp(_heading, way, Mathf.Clamp01(Raid.Dt * 10f));
    }

    private static Vector3 Flat(Vector3 way)
    {
        way.y = 0f;
        return way;
    }

    protected override void Fade()
    {
        if (_state != State.Dashing) return;
        Advance(_run * 0.5f);
        Stand();
    }

    private void Stand()
    {
        var level = Flat(_heading);
        _body.Stride = _stride;
        _body.Cling(_at, level.sqrMagnitude > 0.001f ? level.normalized : Vector3.forward, Vector3.down);
        // Hanging upside down, its head is turned the right way up again.
        _body.Stare(Raid.Camera.transform.position, 150f + 20f * (Mathf.PerlinNoise(Raid.Clock * 6f, 0.7f) - 0.5f));
    }
}

using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>
/// A black puddle seeps out of the floor ahead of the player, then more and more of them, each
/// closer. Black drops rise out of them. Once they are all around the player the drops stop in
/// the air, and fall.
/// </summary>
internal sealed class Puddles : Haunt
{
    private enum State { Off, Creeping, Around, Hanging, Falling, Drying }

    internal override string Name => "Puddles";
    protected override string About => "Black puddles form on the floor in front of you, more and more and always closer, with black drops floating up out of them. They do nothing to you.";
    protected override float MinDread => 0.3f;
    protected override float Weight => 1.2f;
    protected override float Cooldown => 340f;
    internal override float Relief => 0.07f;
    internal override bool Running => _state != State.Off;
    internal override bool Busy => _state is State.Creeping or State.Around or State.Hanging or State.Falling;

    private const float AroundTime = 4.5f, HangTime = 0.9f, FallTime = 1.1f, DryTime = 2.2f, TooFar = 16f;
    private const int Most = 30;

    private State _state;
    private readonly List<Puddle> _puddles = new();
    private Drops _drops;
    private Vector3 _front;
    private float _since, _next, _until;
    private int _wave, _stuck;

    protected override bool TryStart(float power)
    {
        if (Raid.InFight)
        {
            Detail = "Not during a fight.";
            return false;
        }
        bool found = false;
        for (int i = 0; i < 30 && !found; i++)
        {
            var over = Raid.Head + Raid.Direction(Random.Range(-8f - i, 8f + i)) * Mathf.Lerp(8f, 3.5f, i / 29f);
            found = !Raid.Blocked(Raid.Head, over) && Floor(over, out _front);
        }
        if (!found)
        {
            Detail = "No open floor in front of you.";
            return false;
        }
        _drops = new Drops();
        _wave = _stuck = 0;
        _until = Raid.Clock + 60f;
        Add(_front, 0.42f, true);
        _next = Raid.Clock + 2.6f;
        Enter(State.Creeping);
        Detail = $"The first one is {Away(_front):0.#} m in front of you.";
        return true;
    }

    internal override bool Poke()
    {
        if (_state == State.Off) return false;
        Detail = _state == State.Creeping ? $"{_puddles.Count} so far, the closest {Away(_front):0.#} m away." : "They have reached you.";
        return true;
    }

    private void Enter(State state)
    {
        _state = state;
        _since = Raid.Clock;
    }

    protected override void Run()
    {
        float time = Raid.Clock - _since;
        if (Raid.InFight && _state is State.Creeping or State.Around or State.Hanging) Dry("a fight started");
        switch (_state)
        {
            case State.Creeping:
                if (Raid.Clock > _until || Away(_front) > TooFar) Dry(Raid.Clock > _until ? "their time is up" : "you got away");
                else if (Raid.Clock >= _next) Creep();
                break;

            case State.Around:
                if (time < AroundTime) break;
                Plugin.Logger.LogInfo($"Puddles: the drops stop, {_drops.Count} of them.");
                Enter(State.Hanging);
                break;

            case State.Hanging:
                if (time < HangTime) break;
                Enter(State.Falling);
                Audio.Play("splat", Raid.Feet, 0.7f, 3f, 25f, 0.75f, 1f);
                Director.Scare(0.04f);
                break;

            case State.Falling:
                if (time < FallTime) break;
                if (Plugin.JumpScares.Value) Audio.Play("breath", Raid.Head + Raid.Behind(20f) * 0.8f, 0.8f, 1.5f, 15f, 0.8f, 1f);
                Dry("they are done");
                break;

            case State.Drying:
                if (time < DryTime) break;
                Reset();
                return;
        }
        foreach (var puddle in _puddles) puddle.Draw(_state == State.Drying ? 1f - (Raid.Clock - _since) / DryTime : 1f);
        _drops.Draw(_puddles, _state switch
        {
            State.Creeping => Drops.Way.Rise,
            State.Around => Drops.Way.Rise,
            State.Hanging => Drops.Way.Hang,
            _ => Drops.Way.Fall,
        });
    }

    private void Dry(string why)
    {
        Plugin.Logger.LogInfo($"Puddles: dry up, {why}. There were {_puddles.Count}.");
        Enter(State.Drying);
    }

    /// <summary>The next ones: a step closer, and more of them each time.</summary>
    private void Creep()
    {
        var to = Raid.Feet - _front;
        to.y = 0f;
        float left = to.magnitude;
        if (left < 1.5f)
        {
            Surround();
            return;
        }
        to /= left;
        // Whoever backs away is caught up with.
        float step = Mathf.Min(left - 0.6f, Random.Range(0.95f, 1.35f) + Mathf.Max(0f, left - 6f) * 0.15f);
        bool moved = false;
        for (int i = 0; i < 8 && !moved; i++)
        {
            var way = Quaternion.AngleAxis(Random.Range(-10f, 10f) * (1 + i), Vector3.up) * to;
            var from = _front + Vector3.up * 0.5f;
            if (Raid.Blocked(from, from + way * step) || !Floor(from + way * step, out var at)) continue;
            _front = at;
            moved = true;
            _stuck = 0;
        }
        if (!moved)
        {
            // Something is in the way, such as a wall: carry on right beyond it.
            if (++_stuck > 4 || !Floor(Raid.Feet - to * Mathf.Max(1.6f, left * 0.5f) + Vector3.up, out var beyond))
            {
                if (_stuck > 4) Dry("they cannot get any closer");
                else _next = Raid.Clock + 1f;
                return;
            }
            _front = beyond;
        }
        _wave++;
        Add(_front, Random.Range(0.4f, 0.55f) + 0.03f * _wave, true);
        // Others beside it.
        var side = Vector3.Cross(Vector3.up, to);
        for (int i = 0; i < Mathf.Min(4, _wave / 2); i++)
        {
            var beside = _front + side * (Random.Range(0.7f, 1.5f) * (i % 2 == 0 ? 1f : -1f) * (1f + i * 0.25f)) - to * Random.Range(-0.2f, 0.7f) + Vector3.up * 0.5f;
            if (!Raid.Blocked(_front + Vector3.up * 0.5f, beside) && Floor(beside, out var at)) Add(at, Random.Range(0.18f, 0.42f), false);
        }
        _next = Raid.Clock + Mathf.Max(0.75f, 2.1f - _wave * 0.2f);
    }

    private void Surround()
    {
        Plugin.Logger.LogInfo($"Puddles: around you, after {_puddles.Count}.");
        if (Floor(Raid.Feet + Vector3.up * 0.5f, out var under)) Add(under, 0.95f, true);
        float turn = Random.Range(0f, 360f);
        for (int i = 0; i < 7; i++)
        {
            var over = Raid.Feet + Quaternion.AngleAxis(turn + i * 51f, Vector3.up) * Vector3.forward * Random.Range(1f, 1.7f) + Vector3.up * 0.5f;
            if (!Raid.Blocked(Raid.Feet + Vector3.up * 0.5f, over) && Floor(over, out var at)) Add(at, Random.Range(0.35f, 0.6f), i == 3);
        }
        Audio.Play("whisper", Raid.Head + Raid.Behind(40f) * 1.5f, 0.45f, 2f, 15f, 0.8f, 1f);
        Enter(State.Around);
    }

    private void Add(Vector3 at, float radius, bool heard)
    {
        if (_puddles.Count >= Most) return;
        var puddle = new Puddle(at, radius);
        _puddles.Add(puddle);
        _drops.Feed(_puddles.Count - 1, Mathf.RoundToInt(5f + radius * 9f));
        if (heard) Audio.Play("splat", at + Vector3.up * 0.1f, 0.3f, 2.5f, 25f, Random.Range(0.55f, 0.7f), 1f);
    }

    private static float Away(Vector3 at)
    {
        at -= Raid.Feet;
        at.y = 0f;
        return at.magnitude;
    }

    internal static bool Floor(Vector3 over, out Vector3 at)
    {
        at = default;
        if (!Physics.Raycast(over, Vector3.down, out var ground, 2.6f, Raid.Solid, QueryTriggerInteraction.Ignore) || ground.normal.y < 0.85f) return false;
        at = ground.point;
        return true;
    }

    protected override void Reset()
    {
        _state = State.Off;
        foreach (var puddle in _puddles) puddle.Destroy();
        _puddles.Clear();
        _drops?.Destroy();
        _drops = null;
    }
}

/// <summary>An uneven black patch that spreads out over the floor and follows its bumps.</summary>
internal sealed class Puddle
{
    private const int Around = 28;
    private static readonly float[] Rings = { 0.45f, 0.84f, 0.92f, 1f };
    private const float GrowTime = 1.6f;

    private readonly GameObject _object;
    private readonly Mesh _mesh;
    private readonly Material _material;
    private readonly float _born;

    internal readonly Vector3 At;
    internal readonly float Radius;
    /// <summary>How far it has spread, from 0 to 1.</summary>
    internal float Grown;

    internal Puddle(Vector3 at, float radius)
    {
        At = at;
        Radius = radius;
        _born = Raid.Clock;
        _material = Disc.Glowing(2990);

        float a1 = Random.Range(0f, 6.28f), a2 = Random.Range(0f, 6.28f), a3 = Random.Range(0f, 6.28f), squash = Random.Range(0.72f, 1f), turned = Random.Range(0f, 6.28f);
        var points = new Il2CppStructArray<Vector3>(1 + Around * Rings.Length);
        var colors = new Il2CppStructArray<Color>(points.Length);
        points[0] = Vector3.up * Lift;
        colors[0] = Black(0.97f, 0.004f);
        for (int ring = 0; ring < Rings.Length; ring++)
        for (int a = 0; a < Around; a++)
        {
            float turn = 2f * Mathf.PI * a / Around;
            float uneven = 1f + 0.13f * Mathf.Sin(2f * turn + a1) + 0.1f * Mathf.Sin(3f * turn + a2) + 0.06f * Mathf.Sin(7f * turn + a3);
            float x = Mathf.Cos(turn) * uneven * Rings[ring] * radius, z = Mathf.Sin(turn) * uneven * Rings[ring] * radius * squash;
            var flat = new Vector3(x * Mathf.Cos(turned) - z * Mathf.Sin(turned), 0f, x * Mathf.Sin(turned) + z * Mathf.Cos(turned));
            int i = 1 + ring * Around + a;
            bool floor = Physics.Raycast(at + flat + Vector3.up * 0.3f, Vector3.down, out var ground, 0.6f, Raid.Solid, QueryTriggerInteraction.Ignore);
            points[i] = floor ? flat + Vector3.up * (ground.point.y - at.y + Lift) : flat + Vector3.up * Lift;
            // Nothing hangs over an edge. The rim is a little lighter, as if it were thick and wet.
            colors[i] = !floor || ring == 3 ? Black(0f, 0.03f) : ring == 2 ? Black(0.85f, 0.045f) : Black(0.97f, 0.006f);
        }
        var triangles = new Il2CppStructArray<int>(Around * 3 + Around * 6 * (Rings.Length - 1));
        int t = 0;
        for (int a = 0; a < Around; a++)
        {
            int next = (a + 1) % Around;
            triangles[t++] = 0;
            triangles[t++] = 1 + a;
            triangles[t++] = 1 + next;
            for (int ring = 0; ring < Rings.Length - 1; ring++)
            {
                int inner = 1 + ring * Around, outer = inner + Around;
                triangles[t++] = inner + a;
                triangles[t++] = outer + a;
                triangles[t++] = inner + next;
                triangles[t++] = inner + next;
                triangles[t++] = outer + a;
                triangles[t++] = outer + next;
            }
        }
        _mesh = new Mesh { name = "ParanormalPuddle" };
        _mesh.vertices = points;
        _mesh.colors = colors;
        _mesh.triangles = triangles;
        _mesh.bounds = new Bounds(Vector3.zero, new Vector3(radius * 3f, 1f, radius * 3f));
        _object = Disc.Make("ParanormalPuddle", _mesh, _material);
        _object.transform.position = at;
        _object.transform.localScale = Vector3.zero;
    }

    /// <summary>Above the floor, or the two would flicker through each other.</summary>
    private const float Lift = 0.014f;

    private static Color Black(float alpha, float shine) => new(shine, shine, shine * 1.1f, alpha);

    internal void Draw(float left)
    {
        float time = Mathf.Clamp01((Raid.Clock - _born) / GrowTime);
        Grown = 1f - (1f - time) * (1f - time);
        float wide = Grown * (1f + 0.02f * Mathf.Sin(Raid.Clock * 2.1f + At.x * 3f)) * Mathf.Lerp(0.35f, 1f, left);
        _object.transform.localScale = new Vector3(wide, Mathf.Max(0.5f, wide), wide);
        _material.color = new Color(1f, 1f, 1f, Mathf.Clamp01(left * 1.6f));
    }

    internal void Destroy()
    {
        if (_object) Object.Destroy(_object);
        if (_mesh) Object.Destroy(_mesh);
        if (_material) Object.Destroy(_material);
    }
}

/// <summary>All the drops above the puddles, in one mesh. Each is a flat black shape turned to the camera, with a glint.</summary>
internal sealed class Drops
{
    internal enum Way { Rise, Hang, Fall }

    private const int Limit = 260, Around = 10, Each = 1 + Around + 4, Corners = Around * 3 + 6;

    private struct Drop
    {
        internal int Puddle;
        internal Vector3 From;
        internal float Height, Speed, Size, Top, Phase, Wait, Falling;
        internal bool Gone;
    }

    private readonly GameObject _object;
    private readonly Mesh _mesh;
    private readonly Material _material;
    private readonly Il2CppStructArray<Vector3> _points = new(Limit * Each);
    private readonly Drop[] _drops = new Drop[Limit];
    private readonly Vector2[] _circle = new Vector2[Around];
    private Vector3 _origin;

    internal int Count { get; private set; }

    internal Drops()
    {
        _material = Disc.Glowing(3050);
        _material.color = Color.white;
        var colors = new Il2CppStructArray<Color>(Limit * Each);
        var triangles = new Il2CppStructArray<int>(Limit * Corners);
        for (int a = 0; a < Around; a++) _circle[a] = new Vector2(Mathf.Cos(2f * Mathf.PI * a / Around), Mathf.Sin(2f * Mathf.PI * a / Around));
        for (int d = 0, t = 0; d < Limit; d++)
        {
            int first = d * Each, glint = first + 1 + Around;
            colors[first] = new Color(0.004f, 0.004f, 0.006f, 1f);
            for (int a = 0; a < Around; a++)
            {
                colors[first + 1 + a] = new Color(0.02f, 0.02f, 0.024f, 0.96f);
                triangles[t++] = first;
                triangles[t++] = first + 1 + a;
                triangles[t++] = first + 1 + (a + 1) % Around;
            }
            for (int i = 0; i < 4; i++) colors[glint + i] = new Color(0.2f, 0.21f, 0.23f, i == 0 ? 0.9f : 0.25f);
            triangles[t++] = glint;
            triangles[t++] = glint + 1;
            triangles[t++] = glint + 2;
            triangles[t++] = glint;
            triangles[t++] = glint + 2;
            triangles[t++] = glint + 3;
        }
        _mesh = new Mesh { name = "ParanormalDrops", indexFormat = UnityEngine.Rendering.IndexFormat.UInt16 };
        _mesh.MarkDynamic();
        _mesh.vertices = _points;
        _mesh.colors = colors;
        _mesh.triangles = triangles;
        _object = Disc.Make("ParanormalDrops", _mesh, _material);
        _origin = Raid.Feet;
        _object.transform.position = _origin;
        // They are all around the player, so there is no point in checking whether they are in view.
        _mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 200f);
    }

    /// <summary>So many drops for a new puddle.</summary>
    internal void Feed(int puddle, int count)
    {
        for (int i = 0; i < count && Count < Limit; i++) _drops[Count++] = new Drop { Puddle = puddle, Wait = Random.Range(0.9f, 4f), Top = -1f };
    }

    private static void Renew(ref Drop drop, Puddle puddle)
    {
        float turn = Random.Range(0f, 6.28f), out_ = Mathf.Sqrt(Random.value) * 0.62f * puddle.Radius * puddle.Grown;
        drop.From = puddle.At + new Vector3(Mathf.Cos(turn) * out_, 0f, Mathf.Sin(turn) * out_);
        drop.Height = -0.02f;
        drop.Speed = Random.Range(0.22f, 0.5f);
        drop.Size = Random.value < 0.2f ? Random.Range(0.02f, 0.032f) : Random.Range(0.007f, 0.018f);
        drop.Top = Random.Range(1.2f, 2.5f);
        drop.Phase = Random.Range(0f, 6.28f);
    }

    internal void Draw(List<Puddle> puddles, Way way)
    {
        var eye = Raid.Camera.transform.position;
        float dt = Raid.Dt;
        for (int d = 0; d < Count; d++)
        {
            ref var drop = ref _drops[d];
            float size = 0f, tail = 0f;
            if (way == Way.Rise)
            {
                if (drop.Wait > 0f) drop.Wait -= dt;
                else if (drop.Top < 0f) Renew(ref drop, puddles[drop.Puddle]);
                else
                {
                    // Slow to come loose, then faster.
                    drop.Height += drop.Speed * Mathf.Lerp(0.25f, 1.3f, drop.Height / 0.7f) * dt;
                    if (drop.Height > drop.Top)
                    {
                        drop.Top = -1f;
                        drop.Wait = Random.Range(0f, 0.8f);
                    }
                }
            }
            else if (way == Way.Fall && !drop.Gone && drop.Top > 0f)
            {
                drop.Falling += 9.8f * dt;
                drop.Height -= drop.Falling * dt;
                if (drop.Height < 0f) drop.Gone = true;
            }

            if (drop.Top > 0f && !drop.Gone)
            {
                size = drop.Size * Mathf.Clamp01(1.4f * (1f - drop.Height / drop.Top) + 0.05f);
                // Pulled long while it still hangs on the puddle, and again when it falls.
                tail = drop.Falling > 0f ? -Mathf.Clamp01(drop.Falling / 4f) : Mathf.Clamp01(1f - drop.Height / 0.22f);
            }
            var at = drop.From + new Vector3(Mathf.Sin(drop.Phase + drop.Height * 3f) * 0.03f, drop.Height, Mathf.Cos(drop.Phase * 1.7f + drop.Height * 2.4f) * 0.03f);
            var view = at - eye;
            // Not right into the lens.
            size *= Mathf.Clamp01((view.magnitude - 0.18f) / 0.25f);
            Shape(d * Each, at - _origin, view, size, tail);
        }
        _mesh.vertices = _points;
    }

    private void Shape(int first, Vector3 at, Vector3 view, float size, float tail)
    {
        if (size <= 0f)
        {
            for (int i = 0; i < Each; i++) _points[first + i] = at;
            return;
        }
        var right = Vector3.Cross(Vector3.up, view);
        right = right.sqrMagnitude > 0.000001f ? right.normalized : Vector3.right;
        var up = Vector3.Cross(view, right).normalized;
        _points[first] = at;
        float length = Mathf.Abs(tail);
        for (int a = 0; a < Around; a++)
        {
            float x = _circle[a].x, y = _circle[a].y;
            // The end that is pulled is long and thin.
            float pulled = Mathf.Max(0f, tail > 0f ? -y : y) * length;
            _points[first + 1 + a] = at + right * (x * size * (1f - 0.6f * pulled)) + up * (y * size * (1.08f + 2.6f * pulled));
        }
        int glint = first + 1 + Around;
        var spot = at - right * (size * 0.32f) + up * (size * 0.36f);
        float small = size * 0.2f;
        _points[glint] = spot + up * small;
        _points[glint + 1] = spot + right * small;
        _points[glint + 2] = spot - up * small;
        _points[glint + 3] = spot - right * small;
    }

    internal void Destroy()
    {
        if (_object) Object.Destroy(_object);
        if (_mesh) Object.Destroy(_mesh);
        if (_material) Object.Destroy(_material);
    }
}

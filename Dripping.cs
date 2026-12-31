using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>
/// Blood soaks through the ceiling above the player, wherever they go, and drips down on them. It drips
/// faster and faster, pours for a moment, and stops.
/// </summary>
internal sealed class Dripping : Haunt
{
    internal override string Name => "Dripping blood";
    protected override string About => "Blood spreads over the ceiling above you and drips down, faster and faster. It follows you. Needs a ceiling or something else above you. Only for show: you are not hurt.";
    protected override float MinDread => 0.6f;
    protected override float Weight => 1.1f;
    protected override float Cooldown => 420f;
    internal override float Relief => 0.09f;
    internal override bool Running => _state != State.Off;
    internal override bool Busy => _state is State.Dripping or State.Pouring;

    private enum State { Off, Dripping, Pouring, Ending }

    private const float DripTime = 22f, PourTime = 1.8f, Highest = 8f, Reach = 2.2f;
    private const int MostAbove = 45, MostBelow = 25;

    private readonly List<Vector3> _wet = new();
    private readonly List<Vector3> _near = new();
    private State _state;
    private Rain _rain;
    private float _since, _nextMark, _nextDrip, _nextSound, _bareSince;
    private int _above, _below, _landed;

    protected override bool TryStart(float power)
    {
        Detail = Gore.Problem();
        if (Detail != null) return false;
        if (Raid.InFight)
        {
            Detail = "Not during a fight. Wait until 20 seconds after the last shot near you.";
            return false;
        }
        if (!Ceiling(0f, out var spot))
        {
            Detail = $"There is nothing above you within {Highest:0} m that blood could drip from. Go inside.";
            return false;
        }
        int marks = Gore.Splatter(spot.point, spot.normal, 6, true);
        if (marks == 0)
        {
            Detail = "No blood sticks to what is above you. Try another room.";
            return false;
        }
        _wet.Add(spot.point);
        _above = marks;
        _below = _landed = 0;
        _rain = new Rain(Landed);
        _state = State.Dripping;
        _since = _bareSince = Raid.Clock;
        _nextMark = Raid.Clock + 1.2f;
        _nextDrip = Raid.Clock + 1f;
        _nextSound = 0f;
        Audio.Play("splat", spot.point, 0.55f, 2f, 25f, 0.8f, 1f);
        Detail = $"{spot.point.y - Raid.Head.y:0.#} m above your head. Look up.";
        return true;
    }

    protected override void Run()
    {
        if (Busy)
        {
            if (Raid.Attacked) End("someone shot near you or you were hurt");
            else if (Raid.Leaving) End("you are at an extract");
            else if (Raid.Clock - _bareSince > 8f) End("there is nothing above you any more");
        }
        float time = Raid.Clock - _since;
        switch (_state)
        {
            case State.Dripping:
                float far = Mathf.Clamp01(time / DripTime);
                if (Raid.Clock >= _nextMark)
                {
                    _nextMark = Raid.Clock + Mathf.Lerp(1f, 0.35f, far);
                    Spread(Mathf.Lerp(0.3f, 1.7f, far));
                }
                if (Raid.Clock >= _nextDrip)
                {
                    _nextDrip = Raid.Clock + Mathf.Lerp(0.9f, 0.12f, far * far) * Random.Range(0.6f, 1.4f);
                    Drip();
                }
                if (far < 1f) break;
                Enter(State.Pouring);
                break;

            case State.Pouring:
                if (Raid.Clock >= _nextDrip)
                {
                    _nextDrip = Raid.Clock + 0.03f;
                    Drip();
                }
                if (time < PourTime) break;
                Audio.Play("splat", Raid.Feet, 0.8f, 3f, 25f, 0.75f, 1f);
                Director.Scare(0.04f);
                End("it is over");
                break;

            case State.Ending:
                if (_rain.Falling > 0 && time < 4f) break;
                Reset();
                return;
        }
        _rain.Draw();
    }

    private void Enter(State state)
    {
        _state = state;
        _since = Raid.Clock;
    }

    /// <summary>One more mark above wherever the player is now.</summary>
    private void Spread(float wide)
    {
        if (!Ceiling(wide, out var spot)) return;
        _bareSince = Raid.Clock;
        // The marks have a limit, but it goes on dripping.
        if (_above < MostAbove)
        {
            int marks = Gore.Splatter(spot.point, spot.normal, Random.Range(1, 4), true);
            if (marks == 0 && Gore.Problem() == null) return;
            _above += marks;
        }
        else if (_near.Count > 6) return;
        _wet.Add(spot.point);
        if (Random.value < 0.25f) Audio.Play("splat", spot.point, 0.22f, 1.5f, 15f, 0.9f, 1f);
    }

    private void Drip()
    {
        _near.Clear();
        foreach (var at in _wet)
        {
            var to = at - Raid.Head;
            if (to.y > 0f && to.x * to.x + to.z * to.z < Reach * Reach) _near.Add(at);
        }
        if (_near.Count == 0) return;
        var from = _near[Random.Range(0, _near.Count)] + new Vector3(Random.Range(-0.07f, 0.07f), -0.02f, Random.Range(-0.07f, 0.07f));
        if (!Physics.Raycast(from + Vector3.down * 0.05f, Vector3.down, out var ground, 14f, Raid.Solid, QueryTriggerInteraction.Ignore)) return;
        // On the player's own head if they stand under it.
        var level = from - Raid.Head;
        level.y = 0f;
        bool head = level.magnitude < 0.22f && ground.point.y < Raid.Head.y;
        _rain.Add(from, head ? Raid.Camera.transform.position.y + 0.12f : ground.point.y, head ? Vector3.zero : ground.normal);
    }

    private void Landed(Vector3 at, Vector3 normal)
    {
        _landed++;
        if (Raid.Clock >= _nextSound)
        {
            _nextSound = Raid.Clock + 0.06f;
            Audio.Play("drip", at + Vector3.up * 0.05f, 0.5f, 1.6f, 16f, Random.Range(0.8f, 1.1f), 1f);
        }
        if (normal != Vector3.zero && _below < MostBelow && _landed % 2 == 1) _below += Gore.Splatter(at, normal, 1, true);
    }

    private static bool Ceiling(float wide, out RaycastHit spot)
    {
        for (int i = 0; i < 10; i++)
        {
            var out_ = Random.insideUnitCircle * (wide + i * 0.1f);
            var from = Raid.Head + new Vector3(out_.x, 0f, out_.y);
            if (Raid.Blocked(Raid.Head, from)) continue;
            if (Physics.Raycast(from, Vector3.up, out spot, Highest, Raid.Solid, QueryTriggerInteraction.Ignore) && spot.normal.y < -0.6f) return true;
        }
        spot = default;
        return false;
    }

    private void End(string why)
    {
        Plugin.Logger.LogInfo($"Dripping blood: stops, {why}. {_above} marks above, {_below} below, {_landed} drops.");
        Enter(State.Ending);
    }

    protected override void Reset()
    {
        _state = State.Off;
        _wet.Clear();
        _near.Clear();
        _rain?.Destroy();
        _rain = null;
    }
}

/// <summary>Dark red drops that swell, come loose and fall, all in one mesh. Each is a flat shape turned to the camera.</summary>
internal sealed class Rain
{
    private const int Limit = 90, Around = 8, Each = 1 + Around;
    private const float Swell = 0.45f;

    private struct Drop
    {
        internal Vector3 From, Normal;
        internal float Floor, Size, Age, Fallen, Speed;
        internal bool On;
    }

    private readonly GameObject _object;
    private readonly Mesh _mesh;
    private readonly Material _material;
    private readonly Il2CppStructArray<Vector3> _points = new(Limit * Each);
    private readonly Drop[] _drops = new Drop[Limit];
    private readonly System.Action<Vector3, Vector3> _landed;
    private readonly Vector3 _origin;

    internal int Falling { get; private set; }

    internal Rain(System.Action<Vector3, Vector3> landed)
    {
        _landed = landed;
        _origin = Raid.Feet;
        _material = Disc.Glowing(3050);
        _material.color = Color.white;
        var colors = new Il2CppStructArray<Color>(Limit * Each);
        var triangles = new Il2CppStructArray<int>(Limit * Around * 3);
        for (int d = 0, t = 0; d < Limit; d++)
        {
            int first = d * Each;
            colors[first] = new Color(0.09f, 0.003f, 0.003f, 1f);
            for (int a = 0; a < Around; a++)
            {
                colors[first + 1 + a] = new Color(0.035f, 0.001f, 0.001f, 0.95f);
                triangles[t++] = first;
                triangles[t++] = first + 1 + a;
                triangles[t++] = first + 1 + (a + 1) % Around;
            }
        }
        _mesh = new Mesh { name = "ParanormalBlood" };
        _mesh.MarkDynamic();
        _mesh.vertices = _points;
        _mesh.colors = colors;
        _mesh.triangles = triangles;
        _mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 200f);
        _object = Disc.Make("ParanormalBlood", _mesh, _material);
        _object.transform.position = _origin;
    }

    internal void Add(Vector3 from, float floor, Vector3 normal)
    {
        for (int d = 0; d < Limit; d++)
        {
            if (_drops[d].On) continue;
            _drops[d] = new Drop { On = true, From = from, Floor = floor, Normal = normal, Size = Random.Range(0.008f, 0.015f) };
            return;
        }
    }

    internal void Draw()
    {
        var eye = Raid.Camera.transform.position;
        Falling = 0;
        for (int d = 0; d < Limit; d++)
        {
            ref var drop = ref _drops[d];
            int first = d * Each;
            float size = 0f, long_ = 1f;
            var at = drop.From;
            if (drop.On)
            {
                drop.Age += Raid.Dt;
                if (drop.Age > Swell)
                {
                    drop.Speed += 9.8f * Raid.Dt;
                    drop.Fallen += drop.Speed * Raid.Dt;
                }
                at.y -= drop.Fallen;
                if (at.y <= drop.Floor)
                {
                    drop.On = false;
                    at.y = drop.Floor;
                    _landed(at, drop.Normal);
                }
                else
                {
                    Falling++;
                    size = drop.Size * Mathf.Clamp01(drop.Age / Swell);
                    long_ = drop.Fallen > 0f ? 1.2f + Mathf.Clamp(drop.Speed * 0.45f, 0f, 3.2f) : 1f + drop.Age;
                }
            }
            var view = at - eye;
            // Not right into the lens.
            size *= Mathf.Clamp01((view.magnitude - 0.15f) / 0.2f);
            var right = Vector3.Cross(Vector3.up, view);
            right = right.sqrMagnitude > 0.000001f ? right.normalized : Vector3.right;
            var up = Vector3.Cross(view, right).normalized;
            _points[first] = at - _origin;
            for (int a = 0; a < Around; a++)
            {
                float turn = 2f * Mathf.PI * a / Around, x = Mathf.Cos(turn), y = Mathf.Sin(turn);
                // Drawn out to a point at the top.
                if (y > 0.1f) { x *= 1f - 0.65f * y; y *= long_; }
                _points[first + 1 + a] = size <= 0f ? at - _origin : at - _origin + right * (x * size) + up * (y * size);
            }
        }
        _mesh.vertices = _points;
    }

    internal void Destroy()
    {
        if (_object) Object.Destroy(_object);
        if (_mesh) Object.Destroy(_mesh);
        if (_material) Object.Destroy(_material);
    }
}

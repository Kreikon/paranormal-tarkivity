using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>
/// A red mist gathers around the player and it starts to rain blood, from the sky or from the ceiling.
/// It rains harder and harder, stops from one moment to the next, and the mist draws off.
/// </summary>
internal sealed class BloodRain : Haunt
{
    internal override string Name => "Blood rain";
    protected override string About => "A red mist gathers around you and it rains blood, outdoors from the sky and indoors from the ceiling. It leaves marks on the floor. It goes away at once if someone shoots near you, you are hurt or someone comes near. It does nothing to you.";
    protected override float MinDread => 0.7f;
    protected override float Weight => 0.9f;
    protected override float Cooldown => 780f;
    internal override float Relief => 0.13f;
    internal override bool Running => _state != State.Off;

    private enum State { Off, Gathering, Raining, Leaving }

    private const float GatherTime = 11f, FirstDrops = 4.5f, FullRain = 9f, RainTime = 26f, OpenScale = 45f, Near = 9f;
    private const int MostMarks = 45;

    private State _state;
    private Murk _mist;
    private Shower _shower;
    /// <summary>The first drops, and the downpour they turn into.</summary>
    private AudioSource _light, _heavy;
    private float _lightLoud, _heavyLoud, _since, _amount, _rain, _leaveTime, _nextMark, _nextDrip, _nextSound;
    private int _marks;

    protected override bool TryStart(float power)
    {
        if (Raid.Attacked)
        {
            Detail = "Not during a fight.";
            return false;
        }
        // It hides whoever is out there, so only when nobody is.
        if (Raid.NearestBot < 25f)
        {
            Detail = $"Someone is only {Raid.NearestBot:0} m away.";
            return false;
        }
        // Neither has any light of its own to go by.
        float light = Raid.Night ? 0.28f : Raid.Indoors ? 0.5f : 1f;
        _mist = new Murk { Tint = new Color(0.2f, 0.007f, 0.006f) * light };
        _shower = new Shower(light, Landed);
        _amount = _rain = 0f;
        _marks = 0;
        _nextMark = _nextDrip = 0f;
        _nextSound = Raid.Clock + 14f;
        _light = Begin("drizzle", out _lightLoud);
        _heavy = null;
        Audio.Play("gone", Raid.Head + Raid.Behind(60f) * 8f, 0.45f, 4f, 50f, 0.5f);
        Enter(State.Gathering);
        Detail = $"The mist gathers now. The first drops fall in {FirstDrops:0} seconds.";
        Follow();
        return true;
    }

    /// <summary>Unheard until <see cref="Sound"/> turns it up.</summary>
    private static AudioSource Begin(string word, out float loud)
    {
        var source = Audio.Loop(word, Raid.Head + Vector3.up * 2f, 0.6f, 5f, 40f, 3f);
        loud = source ? source.volume : 0f;
        if (source) source.volume = 0f;
        return source;
    }

    /// <summary>The light rain turns into the heavy one as it rains harder.</summary>
    private void Sound()
    {
        // Later than the first, so that the two are not loaded in the same frame.
        if (!_heavy && _heavyLoud >= 0f && _rain > 0.1f)
        {
            _heavy = Begin("downpour", out _heavyLoud);
            if (!_heavy) _heavyLoud = -1f;
        }
        float turn = Mathf.SmoothStep(0f, 1f, (_rain - 0.2f) / 0.7f) * Mathf.PI * 0.5f;
        if (_light)
        {
            _light.transform.position = Raid.Head + Vector3.up * 2f;
            _light.volume = _lightLoud * Mathf.Clamp01(_rain * 5f) * Mathf.Cos(turn);
        }
        if (_heavy)
        {
            _heavy.transform.position = Raid.Head + Vector3.up * 2f;
            _heavy.volume = _heavyLoud * Mathf.Sin(turn);
        }
    }

    private void Silence()
    {
        Audio.FadeOut(_light);
        Audio.FadeOut(_heavy);
        _light = _heavy = null;
        _heavyLoud = 0f;
    }

    private void Enter(State state)
    {
        _state = state;
        _since = Raid.Clock;
    }

    protected override void Run()
    {
        if (!_mist.Alive)
        {
            Reset();
            return;
        }
        float time = Raid.Clock - _since;
        if (_state != State.Leaving)
        {
            if (Raid.Attacked) Leave(1.2f, "someone shot near you or you were hurt");
            else if (Raid.NearestBot < 14f) Leave(2f, "someone is near");
            else if (Raid.Leaving) Leave(2f, "you are at an extract");
            else if (_state == State.Raining && time > RainTime) Leave(8f, "its time is up");
        }
        switch (_state)
        {
            case State.Gathering:
                _amount = Mathf.Min(1f, _amount + Raid.Dt / GatherTime);
                if (time > FirstDrops) _rain = Mathf.Min(1f, _rain + Raid.Dt / FullRain);
                if (_amount < 1f || _rain < 1f) break;
                Plugin.Logger.LogInfo($"Blood rain: it pours, {_shower.Falling} drops in the air.");
                Enter(State.Raining);
                break;

            case State.Leaving:
                // The rain stops at once, and it is silent while the mist draws off.
                _rain = 0f;
                _amount -= Raid.Dt / _leaveTime;
                if (_amount > 0f) break;
                Reset();
                return;
        }
        if (_state != State.Leaving && Raid.Clock >= _nextSound)
        {
            Audio.Play(Random.value < 0.6f ? "whisper" : "breath", Raid.Head + Raid.Direction(Random.Range(70f, 290f)) * Random.Range(3f, 7f), 0.5f, 2f, 25f, 0.8f);
            _nextSound = Raid.Clock + Random.Range(6f, 11f);
        }
        if (_state != State.Leaving) Sound();
        _shower.Draw(_rain * _rain);
        Follow();
    }

    private void Landed(Vector3 at, Vector3 normal)
    {
        if (Raid.Clock >= _nextDrip && (at - Raid.Head).sqrMagnitude < 16f)
        {
            _nextDrip = Raid.Clock + Random.Range(0.1f, 0.3f);
            Audio.Play("drip", at, 0.35f, 1.5f, 14f, Random.Range(0.8f, 1.15f), 1f);
        }
        if (Raid.Clock < _nextMark || _marks >= MostMarks || Gore.Problem() != null) return;
        _nextMark = Raid.Clock + Random.Range(0.3f, 0.7f);
        _marks += Gore.Splatter(at, normal, 1, true);
    }

    private void Leave(float seconds, string why)
    {
        Plugin.Logger.LogInfo($"Blood rain: stops, {why}. {_shower.Total} drops, {_marks} marks.");
        _leaveTime = seconds;
        Silence();
        Enter(State.Leaving);
        if (seconds > 4f) Director.Scare(0.04f);
    }

    private void Follow()
    {
        float shown = Mathf.SmoothStep(0f, 1f, _amount);
        _mist.Place(Mathf.Lerp(OpenScale, Near, shown), Mathf.Clamp01(_amount * 3f) * 0.75f);
    }

    protected override void Reset()
    {
        _state = State.Off;
        Silence();
        _mist?.Destroy();
        _mist = null;
        _shower?.Destroy();
        _shower = null;
    }
}

/// <summary>Many fast red streaks around the player, each with a small splash where it lands, all in one mesh.</summary>
internal sealed class Shower
{
    private const int Limit = 640, EachSecond = 520;
    private const float Wide = 9f, High = 8f, SplashTime = 0.16f;

    private struct Drop
    {
        internal Vector3 At, Normal;
        internal float Floor, Speed, Size, Landed;
        internal bool On;
    }

    private readonly GameObject _object;
    private readonly Mesh _mesh;
    private readonly Material _material;
    private readonly Il2CppStructArray<Vector3> _points = new(Limit * 4);
    private readonly Drop[] _drops = new Drop[Limit];
    private readonly System.Action<Vector3, Vector3> _landed;
    private readonly Vector3 _origin;
    private float _due;
    private int _free;

    internal int Falling { get; private set; }
    internal int Total { get; private set; }

    internal Shower(float light, System.Action<Vector3, Vector3> landed)
    {
        _landed = landed;
        _origin = Raid.Feet;
        _material = Disc.Glowing(3050);
        _material.color = Color.white;
        var colors = new Il2CppStructArray<Color>(Limit * 4);
        var triangles = new Il2CppStructArray<int>(Limit * 6);
        for (int d = 0, t = 0; d < Limit; d++)
        {
            int i = d * 4;
            float shade = light * Random.Range(0.7f, 1.3f);
            // Thin at the top, thick at the bottom.
            colors[i] = colors[i + 1] = new Color(0.17f * shade, 0.005f * shade, 0.004f * shade, 0.9f);
            colors[i + 2] = colors[i + 3] = new Color(0.13f * shade, 0.004f * shade, 0.003f * shade, 0.25f);
            triangles[t++] = i;
            triangles[t++] = i + 2;
            triangles[t++] = i + 1;
            triangles[t++] = i + 1;
            triangles[t++] = i + 2;
            triangles[t++] = i + 3;
        }
        _mesh = new Mesh { name = "ParanormalShower" };
        _mesh.MarkDynamic();
        _mesh.vertices = _points;
        _mesh.colors = colors;
        _mesh.triangles = triangles;
        _mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 400f);
        _object = Disc.Make("ParanormalShower", _mesh, _material);
        _object.transform.position = _origin;
    }

    /// <summary>One more drop, from the ceiling or out of the sky.</summary>
    private void Add()
    {
        for (int tries = 0; _drops[_free].On; _free = (_free + 1) % Limit)
            if (++tries >= Limit) return;
        float turn = Random.Range(0f, 6.283f), away = Wide * Mathf.Pow(Random.value, 0.65f);
        var over = Raid.Head + new Vector3(Mathf.Cos(turn) * away, 0.1f, Mathf.Sin(turn) * away);
        // Not in the next room, where nobody sees it.
        if (Raid.Blocked(Raid.Head, over)) return;
        float top = Physics.Raycast(over, Vector3.up, out var ceiling, High, Raid.Solid, QueryTriggerInteraction.Ignore) ? ceiling.distance - 0.03f : High;
        var from = over + Vector3.up * top;
        if (!Physics.Raycast(from, Vector3.down, out var ground, High + 14f, Raid.Solid, QueryTriggerInteraction.Ignore)) return;
        _drops[_free] = new Drop { On = true, At = from, Floor = ground.point.y, Normal = ground.normal, Speed = Random.Range(6.5f, 9f), Size = Random.Range(0.0035f, 0.008f) };
        Total++;
    }

    /// <summary>So much rain, from 0 to 1.</summary>
    internal void Draw(float much)
    {
        _due = Mathf.Min(_due + EachSecond * much * Raid.Dt, 24f);
        for (; _due >= 1f; _due--) Add();

        var eye = Raid.Camera.transform.position;
        Falling = 0;
        for (int d = 0; d < Limit; d++)
        {
            ref var drop = ref _drops[d];
            int i = d * 4;
            if (!drop.On)
            {
                _points[i] = _points[i + 1] = _points[i + 2] = _points[i + 3] = Vector3.zero;
                continue;
            }
            if (drop.Landed > 0f)
            {
                drop.Landed += Raid.Dt;
                float done = drop.Landed / SplashTime;
                if (done >= 1f) drop.On = false;
                float size = drop.Size * Mathf.Lerp(3f, 8f, done) * Mathf.Clamp01((1f - done) * 3f);
                var side = Vector3.Cross(drop.Normal, Vector3.forward).normalized * size;
                var along = Vector3.Cross(side, drop.Normal).normalized * size;
                var on = drop.At - _origin + drop.Normal * 0.012f;
                _points[i] = on - side - along;
                _points[i + 1] = on + side - along;
                _points[i + 2] = on - side + along;
                _points[i + 3] = on + side + along;
                continue;
            }
            drop.Speed += 5f * Raid.Dt;
            drop.At.y -= drop.Speed * Raid.Dt;
            Falling++;
            if (drop.At.y <= drop.Floor)
            {
                drop.At.y = drop.Floor;
                drop.Landed = 0.0001f;
                _landed(drop.At, drop.Normal);
            }
            var view = drop.At - eye;
            // Not right into the lens.
            float wide = drop.Size * Mathf.Clamp01((view.magnitude - 0.35f) / 0.5f);
            var right = Vector3.Cross(Vector3.up, view);
            right = right.sqrMagnitude > 0.000001f ? right.normalized * wide : Vector3.zero;
            var tail = Vector3.up * (drop.Speed * 0.03f * Mathf.Clamp01(wide / drop.Size * 2f));
            var at = drop.At - _origin;
            _points[i] = at - right;
            _points[i + 1] = at + right;
            _points[i + 2] = at + tail - right * 0.4f;
            _points[i + 3] = at + tail + right * 0.4f;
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

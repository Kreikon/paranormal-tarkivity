using System.Collections.Generic;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>
/// White-hot figures stand all round the player, and only thermal goggles show them. The ring closes in,
/// until they are within arm's reach and gone.
/// </summary>
internal sealed class Surrounded : Haunt
{
    internal override bool ShowsFigure => true;
    internal override string Name => "Surrounded";
    protected override string About => "White-hot figures stand all around you, closer each time. Only thermal goggles show them, not scopes, night vision or the naked eye. Needs thermal goggles. They cannot hurt you.";
    protected override float MinDread => 0.25f;
    protected override float Weight => Devices.Goggles == Sight.Thermal ? 3f : 0.6f;
    protected override float Cooldown => 360f;
    internal override float Relief => 0.09f;
    internal override bool Running => _running;
    internal override bool Busy => _running && _ring && Devices.Goggles == Sight.Thermal;

    private const int Count = 8, Fewest = 3;
    private const float Patience = 300f;
    private static readonly (float Min, float Max)[] Rings = { (8f, 14f), (4.5f, 7.5f), (2.2f, 3.6f) };

    private sealed class One
    {
        internal Figure Body;
        internal bool Placed;
        internal float NextTwitch;
    }

    private static Surrounded _live;

    private readonly List<One> _all = new();
    private bool _running, _ring, _wasOn, _poked;
    private int _stage;
    private float _until, _seen, _retryAt, _unguarded;
    /// <summary>How long the last ring has stood there since it was noticed.</summary>
    private float _finale, _nextWhisper, _nextStep;

    protected override bool TryStart(float power)
    {
        if (Raid.InFight)
        {
            Detail = "Not during a fight.";
            return false;
        }
        bool on = Devices.Goggles == Sight.Thermal;
        if (!on && !Devices.CarriesThermalGoggles())
        {
            Detail = "You carry no thermal goggles.";
            return false;
        }
        _live = this;
        _running = true;
        _ring = _poked = false;
        _wasOn = on;
        _stage = 0;
        _seen = _retryAt = _unguarded = 0f;
        _until = Raid.Clock + Patience;
        Detail = on ? "They are coming. Look around you." : "They are waiting. Switch on your thermal goggles within 5 minutes.";
        return true;
    }

    internal override bool Poke()
    {
        if (!_running) return false;
        _poked = _ring;
        Detail = Devices.Goggles != Sight.Thermal ? "Switch on your thermal goggles." : _ring ? "They come closer." : "There is too little room around you. Go somewhere more open.";
        return true;
    }

    protected override void Run()
    {
        Figure.Watch();
        // One in each frame, as each takes a moment to make.
        if (_all.Count < Count)
        {
            _all.Add(new One { Body = Figure.Make(_all.Count > 0) });
            return;
        }
        if (Raid.InFight || Raid.Clock > _until)
        {
            End(Raid.InFight ? "a fight started" : "their time is up", false);
            return;
        }

        bool on = Devices.Goggles == Sight.Thermal;
        if (on && !_wasOn)
        {
            _until = Raid.Clock + Patience;
            // Closer each time they are switched on, once they have been noticed.
            if (_ring && _seen > 0.6f && !Closer()) return;
        }
        // Taking them off with the ring closed only makes it worse.
        if (!on && _wasOn && _ring && _stage == Rings.Length - 1 && _seen > 0.6f)
        {
            End("you took the goggles off", true);
            return;
        }
        _wasOn = on;
        if (!on)
        {
            foreach (var one in _all) one.Body.Show(Sight.None);
            return;
        }

        _unguarded = Figure.Guarded ? 0f : _unguarded + Raid.Dt;
        if (_unguarded > 3f)
        {
            Plugin.Logger.LogWarning("Surrounded: the game's cameras cannot be told apart, so they stay hidden.");
            End("they cannot be shown", false);
            return;
        }
        if (!_ring)
        {
            if (Raid.Clock < _retryAt || Form()) return;
            _retryAt = Raid.Clock + 1f;
            return;
        }

        bool watched = false;
        float nearest = float.MaxValue;
        foreach (var one in _all)
        {
            if (!one.Placed) continue;
            float distance = Vector3.Distance(one.Body.Feet, Raid.Feet);
            if (distance < 1f)
            {
                Remove(one);
                continue;
            }
            nearest = Mathf.Min(nearest, distance);
            one.Body.Face();
            if (Raid.Clock >= one.NextTwitch)
            {
                one.NextTwitch = Raid.Clock + Random.Range(1.5f, 7f);
                one.Body.Twitch();
            }
            one.Body.Show(Sight.Thermal);
            watched |= Watched(one.Body.Feet + Vector3.up * 1.4f);
        }
        if (nearest == float.MaxValue)
        {
            End("none are left", false);
            return;
        }
        if (watched) _seen += Raid.Dt;
        // The player walked out of the ring: it forms again.
        if (nearest > Rings[_stage].Max + 6f)
        {
            _ring = false;
            return;
        }
        bool last = _stage == Rings.Length - 1;
        if (last && Finale()) End("they had you", true);
        else if (_poked || !last && _seen > 6.5f) Closer();
        _poked = false;
    }

    /// <summary>
    /// The last ring takes its time. Whoever is not looked at comes closer, the whispers grow denser, and then
    /// there is a moment of silence. True once it is over.
    /// </summary>
    private bool Finale()
    {
        if (_seen <= 0.3f) return false;
        _finale += Raid.Dt;
        float length = Plugin.SurroundedFinale.Value, left = length - _finale;
        if (left <= 0f) return true;
        // The silence before the scream.
        if (left < Mathf.Min(1.2f, length * 0.25f)) return false;
        float part = Mathf.Clamp01(_finale / length);

        if (Raid.Clock >= _nextWhisper)
        {
            _nextWhisper = Raid.Clock + Mathf.Lerp(1.9f, 0.7f, part) * Random.Range(0.8f, 1.2f);
            if (Any(false) is { } speaker) Audio.Play(Random.value < 0.35f ? "breath" : "whisper", speaker.Body.Feet + Vector3.up * 1.7f, Mathf.Lerp(0.4f, 0.8f, part), 1.5f, 15f, Random.Range(0.75f, 0.9f), 1f);
        }
        if (Raid.Clock >= _nextStep)
        {
            _nextStep = Raid.Clock + Mathf.Lerp(0.9f, 0.35f, part);
            if (Any(true) is { } one) Approach(one);
        }
        return false;
    }

    /// <summary>One of those still there, at random.</summary>
    private One Any(bool unwatched)
    {
        var options = _all.FindAll(one => one.Placed && !(unwatched && Watched(one.Body.Feet + Vector3.up * 1.4f)));
        return options.Count > 0 ? options[Random.Range(0, options.Count)] : null;
    }

    /// <summary>One step nearer, but never within reach.</summary>
    private static void Approach(One one)
    {
        var to = Raid.Feet - one.Body.Feet;
        to.y = 0f;
        float step = Mathf.Min(0.4f, to.magnitude - 1.4f);
        if (step < 0.05f) return;
        var next = one.Body.Feet + to.normalized * step;
        if (!Trail.Ground(next, one.Body.Feet.y, out var ground, out _) || Raid.Blocked(one.Body.Feet + Vector3.up, ground + Vector3.up)) return;
        one.Body.Place(ground);
        one.Body.Twitch();
        Audio.Play("step", ground, 0.35f, 1.5f, 15f, 0.8f, 1f);
    }

    /// <summary>False if that was the end of it.</summary>
    private bool Closer()
    {
        if (_stage == Rings.Length - 1)
        {
            End("they had you", true);
            return false;
        }
        _stage++;
        _ring = false;
        _retryAt = 0f;
        Unseen.Glitch(0.35f);
        return true;
    }

    /// <summary>Puts one in every direction where there is room.</summary>
    private bool Form()
    {
        var (min, max) = Rings[_stage];
        float start = Random.Range(0f, 360f);
        int placed = 0;
        for (int i = 0; i < _all.Count; i++)
        {
            var one = _all[i];
            one.Placed = false;
            for (int attempt = 0; attempt < 6 && !one.Placed; attempt++)
            {
                var way = Quaternion.AngleAxis(start + (i + Random.Range(-0.35f, 0.35f)) * 360f / _all.Count, Vector3.up) * Vector3.forward;
                // Closer than it should be rather than not at all: rooms are small.
                float distance = Random.Range(min, max) * (attempt < 3 ? 1f : 0.65f);
                if (Raid.Hidden(Raid.Head, Raid.Head + way * (distance + 0.3f))) continue;
                if (!Physics.Raycast(Raid.Head + way * distance, Vector3.down, out var ground, 4.5f, Raid.Solid, QueryTriggerInteraction.Ignore) || ground.normal.y < 0.75f) continue;
                var feet = ground.point;
                if (Raid.BotWithin(feet, 3f) || Physics.CheckCapsule(feet + Vector3.up * 0.45f, feet + Vector3.up * 1.8f, 0.22f, Raid.Solid, QueryTriggerInteraction.Ignore)) continue;
                one.Body.Place(feet);
                one.Placed = true;
                one.NextTwitch = Raid.Clock + Random.Range(1f, 6f);
                placed++;
            }
        }
        if (placed < Fewest)
        {
            foreach (var one in _all)
            {
                one.Placed = false;
                one.Body.Show(Sight.None);
            }
            return false;
        }
        foreach (var one in _all)
            if (!one.Placed) one.Body.Show(Sight.None);
        _ring = true;
        _seen = _finale = _nextWhisper = _nextStep = 0f;
        Plugin.Logger.LogInfo($"Surrounded: ring {_stage + 1} of {Rings.Length}, {placed} figures {min:0.#} to {max:0.#} m away.");
        Audio.Play("appear", Raid.Head + Raid.Behind(60f) * 3f, 0.45f + 0.15f * _stage, 3f, 40f, 0.85f, 1f);
        return true;
    }

    private static bool Watched(Vector3 chest)
    {
        var at = Raid.Camera.WorldToViewportPoint(chest);
        return at.z > 0f && at.x is > 0.05f and < 0.95f && at.y is > 0.02f and < 0.98f && !Raid.Hidden(Raid.Camera.transform.position, chest);
    }

    private void Remove(One one)
    {
        one.Placed = false;
        one.Body.Show(Sight.None);
        Audio.Play("gone", one.Body.Feet + Vector3.up * 1.4f, 0.6f, 2f, 30f, 1f, 1f);
    }

    private void End(string why, bool scare)
    {
        Plugin.Logger.LogInfo($"Surrounded: gone at ring {_stage + 1}, {why}, seen for {_seen:0.0} s there{(_finale > 0f ? $", finale {_finale:0.0} s" : "")}.");
        if (scare)
        {
            if (Devices.Goggles == Sight.Thermal) Unseen.Glitch(0.4f);
            if (Plugin.JumpScares.Value) Audio.Play("scream", Raid.Head + Raid.Behind(30f) * 1.2f, 0.8f, 2.5f, 40f, 0.85f, 1f);
            Audio.Play("whisper", Raid.Head + Raid.Behind(90f) * 0.6f, 0.9f, 1.5f, 15f, 0.8f, 1f);
            Director.Scare(0.05f);
        }
        Reset();
    }

    /// <summary>True if the shot was meant for one of them. That one is gone.</summary>
    internal static bool HeardShot(Vector3 from, Vector3 way)
    {
        if (_live is not { _running: true, _ring: true } || !Raid.Ready || Devices.Goggles != Sight.Thermal || (from - Raid.Head).sqrMagnitude > 9f || way.sqrMagnitude < 0.0001f) return false;
        way = way.normalized;
        foreach (var one in _live._all)
        {
            if (!one.Placed) continue;
            var to = one.Body.Feet - from;
            var level = new Vector3(way.x, 0f, way.z);
            float along = Vector3.Dot(new Vector3(to.x, 0f, to.z), level.normalized) / Mathf.Max(0.05f, level.magnitude);
            if (along <= 0f) continue;
            var at = from + way * along - one.Body.Feet;
            if (at.y is < -0.1f or > 2.2f || new Vector2(at.x, at.z).sqrMagnitude > 0.4f * 0.4f) continue;
            _live.Remove(one);
            return true;
        }
        return false;
    }

    protected override void Reset()
    {
        _running = _ring = false;
        foreach (var one in _all) one.Body.Destroy();
        _all.Clear();
        if (!Haunts.Now<Unseen>()) Figure.Unwatch();
    }
}

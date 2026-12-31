using System;
using System.Collections.Generic;
using EFT.Interactive;
using UnityEngine;
using LampState = EFT.Interactive.Turnable.EState;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>
/// A tall black figure stands and watches from afar, and is gone soon after the player has seen it.
/// Then the power fails. In the dark there are a few flashes, and it is closer in each.
/// </summary>
internal sealed class Visitor : Haunt
{
    internal override bool ShowsFigure => true;
    private enum State { Off, Watching, Leaving, Between, Failing, Dark, Flash, Returning }

    internal override string Name => "Visitor";
    protected override string About => "A tall black figure watches you from a distance and vanishes when you look at it. Later the lights fail for about 15 seconds, and it is closer in every flash. It cannot hurt you.";
    protected override float MinDread => 0.55f;
    protected override float Weight => 1f;
    protected override float Cooldown => 700f;
    internal override float Relief => 0.15f;
    internal override bool Running => _state != State.Off;
    internal override bool Busy => _state is State.Leaving or State.Failing or State.Dark or State.Flash or State.Returning;

    // Metres, for each time it is seen from afar. The first choice, and what to settle for in tight places.
    private static readonly (float Min, float Max, float Tight)[] Afar = { (14f, 28f, 8f), (9f, 16f, 6f), (7f, 12f, 5f) };

    /// <summary>Metres = 0: nothing is there. Metres = 1: in the player's face.</summary>
    private static readonly (float Metres, int Pose, float Seconds)[]
        Flashes = { (9f, 6, 0.24f), (5f, 7, 0.22f), (0f, 0, 0.26f), (1f, 5, 0.5f) },
        Gentle = { (12f, 6, 0.24f), (8f, 7, 0.24f), (0f, 0, 0.26f), (4.5f, 4, 0.35f) };

    private const float Patience = 300f, FailTime = 1.7f, ReturnTime = 1.3f, DissolveTime = 0.35f;
    /// <summary>The lights do not fail with someone this close, and come back if they get closer than the second.</summary>
    private const float Alone = 15f, TooClose = 8f;

    private static Visitor _live;

    private State _state;
    private Dummy _body;
    private Murk _murk;
    private GameObject _lightHolder;
    private Light _light;
    private readonly Power _power = new();
    private readonly List<Light> _torches = new();
    private readonly List<Renderer> _beams = new();
    private int _sighting, _moves, _flash, _steps;
    private bool _hurry, _breath;
    private float _since, _seen, _until, _nextSound, _next, _turnAt;
    private Vector3 _stepsFrom;

    protected override bool TryStart(float power)
    {
        if (Raid.InFight)
        {
            Detail = "Not during a fight.";
            return false;
        }
        _body = Dummy.Make("ParanormalVisitor", false, true);
        _sighting = _moves = _flash = 0;
        _hurry = false;
        if (!PutAfar())
        {
            Reset();
            Detail = "No open spot for it out of your sight.";
            return false;
        }
        _until = Raid.Clock + Patience;
        _live = this;
        Detail = $"It is watching you, {_body.Where()}.";
        return true;
    }

    /// <summary>The test key again: on to the blackout.</summary>
    internal override bool Poke()
    {
        switch (_state)
        {
            case State.Off:
                return false;
            case State.Watching or State.Leaving or State.Between when !Plugin.Blackout.Value:
                Detail = "The blackout is switched off in the settings.";
                break;
            case State.Watching or State.Leaving or State.Between:
                _hurry = true;
                _next = 0f;
                _until = Raid.Clock + Patience;
                Detail = Raid.InFight ? "The lights fail as soon as the fight is over."
                    : Raid.NearestBot < Alone ? $"The lights fail as soon as nobody is within {Alone:0} m. The closest is {Raid.NearestBot:0} m away."
                    : "The lights fail now.";
                break;
            default:
                Detail = "It is happening.";
                break;
        }
        return true;
    }

    protected override void Run()
    {
        if (!_body.Alive)
        {
            Stop();
            return;
        }
        float time = Raid.Clock - _since;
        switch (_state)
        {
            case State.Watching:
                Watching(time);
                break;
            case State.Leaving:
                if (time < DissolveTime)
                {
                    _body.Darken(1f, time / DissolveTime);
                    break;
                }
                _body.Hide();
                _sighting++;
                _next = _hurry ? 0f : Raid.Clock + Random.Range(7f, 15f);
                Enter(State.Between);
                break;
            case State.Between:
                Between();
                break;
            default:
                Blackout(time);
                break;
        }
    }

    private void Enter(State state)
    {
        _state = state;
        _since = Raid.Clock;
    }

    // ---- From afar ----

    private void Watching(float time)
    {
        if (Raid.InFight && !_hurry || Raid.Clock > _until)
        {
            Plugin.Logger.LogInfo($"Visitor: gone, {(Raid.InFight ? "a fight started" : "its time is up")}.");
            Stop();
            return;
        }
        if (_hurry)
        {
            _body.Hide();
            _next = 0f;
            Enter(State.Between);
            return;
        }

        float distance = _body.Distance();
        if (_body.Watched())
        {
            _seen += Raid.Dt;
            // It cocks its head at whoever looks at it.
            _body.Nod(Mathf.SmoothStep(4f, 38f, _seen / 1.4f));
            if (_seen >= (_sighting == 0 ? 1.4f : 0.9f)) Leave("seen");
            else if (distance < 4.5f) Leave("walked up to");
            return;
        }
        if (!_body.OffScreen()) return;
        if (distance < 4.5f || time > 35f)
        {
            // Never found, or almost walked into: somewhere else.
            if (++_moves > 5 || !PutAfar()) _since = Raid.Clock - 25f;
            if (_moves > 5) Leave("never found");
            return;
        }
        if (Raid.Clock >= _turnAt)
        {
            _turnAt = Raid.Clock + 0.7f;
            _body.Place(_body.Feet, Raid.Facing(_body.Feet), 6);
        }
        if (Raid.Clock < _nextSound) return;
        _nextSound = Raid.Clock + Random.Range(9f, 14f);
        Audio.Play(Random.value < 0.5f ? "step" : "creak", _body.Feet, 0.5f, 3f, 45f, 0.75f, 1f);
    }

    private void Leave(string why)
    {
        Plugin.Logger.LogInfo($"Visitor: {why}, {_body.Distance():0.#} m away, sighting {_sighting + 1}.");
        if (_seen > 0f)
        {
            Audio.Play("gone", _body.Middle, 0.55f, 4f, 50f, 0.8f, 1f);
            Director.Scare(0.03f);
            // The lamps nearby notice it too.
            Haunts.Also<Lights>(0.2f);
        }
        Enter(State.Leaving);
    }

    private void Between()
    {
        bool dark = Plugin.Blackout.Value;
        if (Raid.Clock > _until)
        {
            Plugin.Logger.LogInfo("Visitor: gone, its time is up.");
            Stop();
            return;
        }
        if (Raid.InFight || Raid.Clock < _next) return;
        if (_sighting < (dark ? 2 : 3) && !_hurry)
        {
            if (PutAfar())
            {
                _moves = 0;
                Plugin.Logger.LogInfo($"Visitor: back, {_body.Where()}.");
            }
            else _next = Raid.Clock + 2f;
            return;
        }
        if (!dark)
        {
            Plugin.Logger.LogInfo("Visitor: gone. The blackout is switched off.");
            Stop();
            return;
        }
        if (Raid.NearestBot < Alone || Raid.Leaving || Haunts.OthersBusy(this)) return;
        Fail();
    }

    /// <summary>Somewhere out of view with a clear line to the player, best of all near a lamp that shows its outline.</summary>
    private bool PutAfar()
    {
        var eye = Raid.Camera.transform.position;
        var (min, max, tight) = Afar[Mathf.Min(_sighting, Afar.Length - 1)];
        bool wasShown = _body.Shown;
        var old = _body.Now;
        Vector3? best = null;
        float bestScore = 0f;
        for (int i = 0; i < 60 && bestScore < 3f; i++)
        {
            float side = Random.value < 0.5f ? 1f : -1f;
            var way = Raid.Direction(side * Random.Range(50f, 170f));
            var over = eye + way * (i < 40 ? Random.Range(min, max) : Random.Range(tight, min));
            if (!Floor(eye, over, out var feet)) continue;
            _body.Place(feet, Raid.Facing(feet), 6);
            if (!_body.OffScreen() || !_body.Fits() || Raid.Blocked(eye, _body.Top) || Raid.Blocked(eye, _body.Middle)) continue;
            float score = 1f + (i < 40 ? 1f : 0f) + (Raid.Lit(feet) ? 1f : 0f);
            if (score <= bestScore) continue;
            bestScore = score;
            best = feet;
        }
        if (best is not { } spot)
        {
            if (wasShown) _body.Place(old.Feet, old.Turn, old.Pose);
            return false;
        }
        _body.Place(spot, Raid.Facing(spot), 6);
        // Black on black would never be noticed, so there its eyes are open.
        _body.Eyes((Raid.Night || Raid.Indoors) && !Raid.Lit(spot));
        _body.Show();
        _seen = 0f;
        _nextSound = Raid.Clock + Random.Range(1.5f, 4f);
        _turnAt = Raid.Clock + 0.7f;
        Enter(State.Watching);
        return true;
    }

    private static bool Floor(Vector3 eye, Vector3 over, out Vector3 feet)
    {
        feet = default;
        if (Raid.Blocked(eye, over)) return false;
        if (!Physics.Raycast(over, Vector3.down, out var ground, 4f, Raid.Solid, QueryTriggerInteraction.Ignore)) return false;
        feet = ground.point;
        return ground.normal.y > 0.95f && Mathf.Abs(feet.y - Raid.Feet.y) < 2.2f && !Raid.BotWithin(feet, 4f);
    }


    // ---- The blackout ----

    private void Fail()
    {
        _body.Hide();
        _murk = new Murk();
        _lightHolder = new GameObject("ParanormalFlash");
        _light = _lightHolder.AddComponent<Light>();
        _light.enabled = false;
        _light.type = LightType.Point;
        _light.shadows = LightShadows.None;
        _light.renderMode = LightRenderMode.ForcePixel;
        _light.color = new Color(0.8f, 0.9f, 1f);
        _light.range = 24f;
        _light.intensity = 6f;
        DeadLight.FindLights(_torches, _beams, false);
        _power.Cut(FailTime);
        _flash = 0;
        Enter(State.Failing);
        Plugin.Logger.LogInfo($"Visitor: the lights fail, {_power.Count} lamps and {_torches.Count} of your own.");
    }

    private void Blackout(float time)
    {
        if (_state != State.Returning && (Raid.InFight || Raid.NearestBot < TooClose || Raid.Leaving))
        {
            Plugin.Logger.LogInfo($"Visitor: the lights return early, {(Raid.InFight ? "a fight started" : Raid.Leaving ? "you are at an extract" : "someone is near")}.");
            Return();
            time = 0f;
        }
        _power.Tick();
        switch (_state)
        {
            case State.Failing:
                // The lamps go out from the far end towards the player, and then it is dark.
                float gone = Mathf.Clamp01((time - FailTime * 0.7f) / (FailTime * 0.3f));
                if (gone > 0f) Torches(false);
                _murk.Place(Mathf.Lerp(12f, 1.6f, gone), gone);
                if (time < FailTime) break;
                Audio.Play("slam", Raid.Head + Raid.Behind(60f) * 12f, 0.5f, 6f, 60f, 0.6f, 1f);
                Darken(3.2f);
                break;

            case State.Dark:
                Torches(false);
                _murk.Place(1.6f, 1f);
                Approach();
                if (Raid.Clock >= _next) Flash();
                break;

            case State.Flash:
                // The figure stays put in it, and the light trembles.
                _light.intensity = Random.Range(4.5f, 7.5f);
                if (Raid.Clock < _next) break;
                _light.enabled = false;
                _body.Hide();
                _murk.Visible = true;
                _murk.Place(1.6f, 1f);
                Torches(false);
                if (++_flash < Flashes.Length) Darken(_flash == Flashes.Length - 1 ? 3.8f : Random.Range(2.2f, 3.4f));
                else Return();
                break;

            case State.Returning:
                float left = 1f - time / ReturnTime;
                if (left <= 0f)
                {
                    Plugin.Logger.LogInfo("Visitor: gone.");
                    Stop();
                    break;
                }
                _murk.Place(Mathf.Lerp(14f, 1.6f, left), left);
                break;
        }
    }

    private void Darken(float seconds)
    {
        _next = Raid.Clock + seconds;
        _steps = 3;
        _nextSound = Raid.Clock + seconds * 0.35f;
        _stepsFrom = Raid.Direction(Random.Range(-60f, 60f));
        _breath = _flash == Flashes.Length - 1;
        Enter(State.Dark);
    }

    /// <summary>What there is to hear between two flashes.</summary>
    private void Approach()
    {
        if (Raid.Clock < _nextSound) return;
        if (_breath)
        {
            _breath = false;
            _steps = 0;
            Audio.Play("breath", Raid.Head + Raid.Behind(20f) * (Plugin.JumpScares.Value ? 0.8f : 3f), 0.9f, 1.5f, 15f, 0.8f, 1f);
            return;
        }
        if (_steps-- <= 0) return;
        _nextSound = Raid.Clock + Random.Range(0.32f, 0.45f);
        float metres = Mathf.Max(2f, 9f - _flash * 3f) + _steps;
        Audio.Play("step", Raid.Feet + _stepsFrom * metres, 0.7f, 2.5f, 30f, 0.75f, 1f);
    }

    private void Flash()
    {
        var (metres, pose, seconds) = (Plugin.JumpScares.Value ? Flashes : Gentle)[_flash];
        bool face = metres == 1f;
        bool there = metres > 0f && (face ? PutInFace(pose) : PutAhead(metres, pose));
        var eye = Raid.Camera.transform.position;
        // Behind it, so that it stands out black. Without it, over the empty floor.
        var ahead = Raid.Direction(0f);
        var from = face || !there ? eye : _body.Feet + Vector3.up * 1.7f;
        var lamp = from + ahead * (there && !face ? 1.6f : 2.5f) + Vector3.up * 0.7f;
        _lightHolder.transform.position = Raid.Blocked(from, lamp) ? eye + Vector3.up * 0.3f : lamp;
        _light.enabled = true;
        _murk.Visible = false;
        if (there)
        {
            _body.Eyes(_flash > 0);
            _body.Show();
        }
        _next = Raid.Clock + seconds;
        Enter(State.Flash);

        Audio.Play("flick", _lightHolder.transform.position, 0.7f, 3f, 30f, 1f, 1f);
        if (face && there)
        {
            Audio.Play("visit", eye + ahead * 0.8f, 0.9f, 3f, 40f, 1f, 3f);
            Director.Scare(0.1f);
        }
        Plugin.Logger.LogInfo($"Visitor: flash {_flash + 1} of {Flashes.Length}, {(there ? $"{_body.Distance():0.#} m away" : metres > 0f ? "no room for it" : "nothing there")}.");
    }

    private bool PutAhead(float metres, int pose)
    {
        var eye = Raid.Camera.transform.position;
        for (int i = 0; i < 24; i++)
        {
            // Straight ahead at first, then nearer and further to the side.
            var over = eye + Raid.Direction(Random.Range(-10f - i, 10f + i)) * Mathf.Max(2.2f, metres * (1f - i * 0.025f));
            if (!Floor(eye, over, out var feet)) continue;
            _body.Place(feet, Raid.Facing(feet), pose);
            if (_body.Fits() && !Raid.Blocked(eye, _body.Top)) return true;
        }
        return false;
    }

    /// <summary>Its face right before the player's, whatever the floor is like. It is only there for an instant.</summary>
    private bool PutInFace(int pose)
    {
        var eye = Raid.Camera.transform;
        float metres = 0.8f;
        if (Physics.Raycast(eye.position, eye.forward, out var wall, metres + 0.2f, Raid.Solid, QueryTriggerInteraction.Ignore)) metres = Mathf.Max(0.5f, wall.distance - 0.2f);
        var at = eye.position + eye.forward * metres;
        _body.Place(at - Vector3.up * 1.6f, Raid.Facing(at), pose);
        _body.MoveHead(at);
        return true;
    }

    private void Return()
    {
        _light.enabled = false;
        _body.Hide();
        _murk.Visible = true;
        _power.Restore();
        Torches(true);
        Audio.Play("flick", Raid.Head + Raid.Direction(30f) * 3f, 0.6f, 3f, 30f, 1f, 1f);
        Enter(State.Returning);
    }

    private void Torches(bool on)
    {
        foreach (var light in _torches)
            if (light && light.enabled != on) light.enabled = on;
        foreach (var beam in _beams)
            if (beam && beam.enabled != on) beam.enabled = on;
    }

    /// <summary>True if the shot is no fight: fired at it, or into the dark.</summary>
    internal static bool HeardShot(Vector3 from, Vector3 way)
    {
        var live = _live;
        if (live == null || live._state == State.Off || !Raid.Ready || (from - Raid.Head).sqrMagnitude > 9f) return false;
        if (live._state is State.Failing or State.Dark or State.Flash or State.Returning) return true;
        if (live._state != State.Watching || live._body is not { Alive: true } || way.sqrMagnitude < 0.0001f || !live._body.Hit(from, way.normalized)) return false;
        live._seen = Mathf.Max(live._seen, 0.01f);
        live.Leave("shot at");
        return true;
    }

    internal override void Stop()
    {
        _power.Restore();
        Reset();
    }

    protected override void Reset()
    {
        _state = State.Off;
        _live = null;
        Torches(true);
        _torches.Clear();
        _beams.Clear();
        _power.Forget();
        _body?.Destroy();
        _body = null;
        _murk?.Destroy();
        _murk = null;
        if (_lightHolder) UnityEngine.Object.Destroy(_lightHolder);
        _lightHolder = null;
        _light = null;
    }
}

/// <summary>Switches off every lamp around the player, and later the same ones on again.</summary>
internal sealed class Power
{
    private const float Range = 45f;

    private sealed class Cable
    {
        internal LampController Lamp;
        internal Vector3 At;
        internal float When;
        internal bool Done, Off, Heard;
    }

    private readonly List<Cable> _cables = new();

    internal int Count => _cables.Count;

    /// <summary>The furthest first, so that the dark comes towards the player.</summary>
    internal void Cut(float seconds)
    {
        _cables.Clear();
        foreach (var (lamp, at) in Raid.Lamps)
        {
            float distance = Vector3.Distance(at, Raid.Head);
            if (distance > Range || !lamp || !lamp.isActiveAndEnabled || !lamp.Enabled || lamp.LampState != LampState.On) continue;
            _cables.Add(new Cable { Lamp = lamp, At = at, When = Raid.Clock + (1f - distance / Range) * seconds });
        }
        _cables.Sort((a, b) => a.When.CompareTo(b.When));
        // One in a while is heard, and the last one always.
        for (int i = _cables.Count - 1; i >= 0; i -= Mathf.Max(1, _cables.Count / 5)) _cables[i].Heard = true;
    }

    internal void Tick()
    {
        foreach (var cable in _cables)
        {
            if (cable.Done || Raid.Clock < cable.When) continue;
            cable.Done = true;
            if (!cable.Lamp || cable.Lamp.LampState != LampState.On) continue;
            cable.Lamp.Switch(LampState.Off);
            cable.Off = true;
            if (cable.Heard) Audio.Play("pop", cable.At, 0.7f, 4f, 70f, 0.9f, 1.2f);
        }
    }

    internal void Restore()
    {
        foreach (var cable in _cables)
            if (cable.Off && cable.Lamp && cable.Lamp.LampState is LampState.Off or LampState.TurningOff) cable.Lamp.Switch(LampState.On);
        _cables.Clear();
    }

    /// <summary>The raid is over, and the lamps with it.</summary>
    internal void Forget() => _cables.Clear();
}

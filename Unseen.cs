using System;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>
/// A figure that only night and thermal vision can see. It is closer each time they are switched
/// on, or after a while if they stay on, and the last time it is right in front of the player.
/// </summary>
internal sealed class Unseen : Haunt
{
    internal override bool ShowsFigure => true;
    private enum State { Off, Breathing, Waiting, Stalking, Facing }

    internal override string Name => "Unseen";
    protected override string About => "A figure that only thermal or night vision can see, closer each time you switch it on. In a scope it is only there inside the scope. Without such a device you only hear it.";
    protected override float MinDread => 0.12f;
    protected override float Weight => Devices.On ? 2.5f : 0.8f;
    protected override float Cooldown => 260f;
    internal override float Relief => 0.05f;
    internal override bool Running => _state != State.Off;
    // With the device off it is only biding its time, so other events may go on.
    internal override bool Busy => _state is State.Breathing or State.Facing || (_state == State.Stalking && Devices.On);

    private const float Patience = 300f, FaceTime = 1.25f;
    private const int LastStage = 3;
    // Metres per stage, through goggles and through a scope.
    private static readonly (float Min, float Max)[] Near = { (15f, 28f), (7f, 12f), (3f, 5f) };
    private static readonly (float Min, float Max)[] Far = { (40f, 80f), (20f, 35f), (9f, 15f) };

    private State _state;
    private Figure _figure;
    private int _stage;
    private bool _wasOn, _placed, _carried, _poked, _scoped;
    private float _until, _seen, _lastSeen, _stepAt, _retryAt, _stageAt, _nextFlash, _unguarded;
    private float _closest;
    private int _misses, _breaths;
    private float _nextBreath;
    private Vector3 _breathFrom;
    private AudioSource _static;
    private float _staticVolume;

    private static bool _glitchFailed;
    private static float _glitchEnd;

    // Where a shot has to go to hit it.
    private static bool _target, _hit;
    private static Vector3 _targetFeet;

    protected override bool TryStart(float power)
    {
        _carried = Devices.On || Devices.Carried();
        _stage = _misses = 0;
        _seen = 0f;
        _closest = float.MaxValue;
        _poked = _hit = _placed = false;
        _until = Raid.Clock + Patience;

        if (_carried)
        {
            if (_figure == null || !_figure.Alive) _figure = Figure.Make();
            Figure.Watch();
        }
        if (Devices.On)
        {
            if (!Appear())
            {
                Leave();
                Detail = "No open spot in front of you.";
                return false;
            }
            _wasOn = true;
            _state = State.Stalking;
            return true;
        }

        if (!StartBreathing())
        {
            if (!_carried)
            {
                Leave();
                Detail = "No thermal or night vision carried, and no open spot nearby for a hint.";
                return false;
            }
            _state = State.Waiting;
        }
        _wasOn = false;
        Detail = _carried
            ? "It is waiting. Switch on your thermal or night vision within 5 minutes."
            : "No thermal or night vision carried, so only its breath.";
        return true;
    }

    /// <summary>The test key was pressed again: skip ahead.</summary>
    internal override bool Poke()
    {
        if (_state is State.Off or State.Facing) return false;
        _poked = Devices.On;
        Detail = !_carried ? "Only its breath, as you carry no thermal or night vision."
            : Devices.On ? "it comes closer."
            : "waiting for you to switch on thermal or night vision.";
        return true;
    }

    /// <summary>Something breathes a few metres away, then nearer, then beside the player.</summary>
    private bool StartBreathing()
    {
        for (int i = 0; i < 12; i++)
        {
            var way = Raid.Direction(Random.Range(-75f, 75f) + (Random.value < 0.4f ? 180f : 0f));
            if (Raid.Blocked(Raid.Head, Raid.Head + way * 7f)) continue;
            _breathFrom = way;
            _breaths = Plugin.JumpScares.Value ? 3 : 2;
            _nextBreath = Raid.Clock;
            _state = State.Breathing;
            return true;
        }
        return false;
    }

    protected override void Run()
    {
        if (_carried) Figure.Watch();

        if (_hit)
        {
            _hit = false;
            if (_target)
            {
                Shot();
                return;
            }
        }
        if (_state == State.Facing)
        {
            Facing();
            return;
        }
        // Nobody should mistake it for an enemy, or look for it while being shot at.
        if (Raid.InFight)
        {
            Hide();
            _until = Mathf.Max(_until, Raid.Clock + 60f);
            return;
        }
        if (Raid.Clock > _until)
        {
            Plugin.Logger.LogInfo("Unseen: it gave up.");
            Leave();
            return;
        }

        if (_state == State.Breathing)
        {
            if (_carried && Devices.On) _state = State.Waiting;
            else Breathe();
        }
        if (_state is State.Waiting or State.Stalking) Stalk();
    }

    private void Breathe()
    {
        if (Raid.Clock < _nextBreath) return;
        if (_breaths == 0)
        {
            if (_carried) _state = State.Waiting;
            else Leave();
            return;
        }
        float distance = _breaths == 3 ? 6f : _breaths == 2 ? 3f : 0.6f;
        if (!Plugin.JumpScares.Value) distance += 2f;
        Audio.Play("breath", Raid.Head + _breathFrom * distance, 0.9f, 2f, 20f, Random.Range(0.8f, 0.92f));
        _breaths--;
        _nextBreath = Raid.Clock + Random.Range(2.6f, 3.4f);
    }

    private void Stalk()
    {
        bool on = Devices.On;
        if (on && !_wasOn)
        {
            _until = Raid.Clock + Patience;
            // Only move up once the player has really seen it where it was.
            if (_state == State.Waiting || !_placed) _placed = false;
            else if (_seen >= 0.5f && Raid.Clock - _stageAt > 2f) NextStage();
            else if (!Watched()) _placed = false;
            _state = _state == State.Facing ? State.Facing : State.Stalking;
        }
        _wasOn = on;
        if (_state == State.Facing) return;
        if (!on)
        {
            Hide();
            return;
        }

        if (_poked)
        {
            _poked = false;
            Glitch(0.35f);
            NextStage();
            if (_state == State.Facing) return;
        }
        if (!_placed)
        {
            if (Raid.Clock < _retryAt || Appear()) return;
            _retryAt = Raid.Clock + 1f;
            // No room for it at this distance here, so try the next.
            if (++_misses % 10 == 0 && _stage > 0) NextStage();
            return;
        }

        CheckGuard();
        if (_state == State.Off) return;
        _figure.Face();
        _figure.Show(Devices.Best);
        Aim(_figure.Feet);

        if (Watched())
        {
            if (_seen <= 0f)
            {
                _stepAt = Raid.Clock + Random.Range(16f, 28f);
                Plugin.Logger.LogInfo($"Unseen: in view at {Distance():0.#} m through {Describe()}.");
            }
            _seen += Raid.Dt;
            _lastSeen = Raid.Clock;
            _closest = Mathf.Min(_closest, Distance());
        }
        Interfere(Watched());
        Flash();

        // Walking up to it.
        if (Distance() < 1.6f)
        {
            Glitch(0.4f);
            Audio.Play("gone", Raid.Head + Raid.Behind(20f) * 1.5f, 0.8f, 2f, 25f);
            Plugin.Logger.LogInfo("Unseen: walked into.");
            Leave();
            return;
        }
        // The device stays on: it uses a glitch to come closer.
        if (_seen >= 0.5f && Raid.Clock >= _stepAt)
        {
            Glitch(0.35f);
            NextStage();
        }
        // The player turned away and has not looked back: be somewhere they do look.
        else if (Raid.Clock - Mathf.Max(_lastSeen, _stageAt) > 14f) _placed = false;
    }

    private void NextStage()
    {
        _stage++;
        _misses = 0;
        _placed = false;
        _seen = 0f;
        Hide();
        if (_stage < LastStage) return;

        _state = State.Facing;
        _placed = true;
        _scoped = Devices.Scope != Sight.None;
        _stageAt = Raid.Clock;
        bool jump = Plugin.JumpScares.Value;
        Audio.Play("breath", Raid.Camera.transform.position + Raid.Direction(0f) * 0.7f, 1f, 2f, 20f, 0.85f, 2f);
        if (jump) Audio.Play("visit", Raid.Camera.transform.position + Raid.Direction(0f) * 0.7f, 0.9f, 3f, 40f, 1f, 3f);
        if (jump && Plugin.FigureStun.Value) Stun();
        Director.Scare(0.1f);
        Plugin.Logger.LogInfo($"Unseen: face to face, through {Describe()}.");
    }

    private void Facing()
    {
        float time = Raid.Clock - _stageAt;
        if (time > FaceTime || !Devices.On)
        {
            Glitch(0.3f);
            Leave();
            return;
        }
        float distance = !Plugin.JumpScares.Value ? 2.6f : _scoped ? 2f : 0.75f;
        var eye = Raid.Camera.transform;
        if (Physics.Raycast(eye.position, eye.forward, out var wall, distance + 0.2f, Raid.Solid, QueryTriggerInteraction.Ignore))
            distance = Mathf.Max(0.45f, wall.distance - 0.2f);
        _figure.Confront(distance);
        if (Random.value < Raid.Dt * 7f) _figure.Twitch();
        _figure.Show(Devices.Best);
        Aim(_figure.Feet);
        Interfere(true);
    }

    /// <summary>Finds a place for it at this stage's distance, in front of the player.</summary>
    private bool Appear()
    {
        bool scope = Devices.Scope != Sight.None;
        var (min, max) = (scope ? Far : Near)[_stage];
        float spread = scope ? 2f : 20f;
        // Never further off than it already was.
        max = Mathf.Min(max, _closest * 0.85f);
        min = Mathf.Min(min, max * 0.8f);
        // Smaller places get a closer figure, down to the next stage's distance.
        float least = _stage + 1 < LastStage ? (scope ? Far : Near)[_stage + 1].Min : min * 0.7f;
        if (!Find(min, max, spread, scope, out var feet) && !Find(least, min, spread * 1.5f, scope, out feet)) return false;

        _figure.Twitch();
        _figure.Place(feet);
        _placed = true;
        _seen = 0f;
        _unguarded = 0f;
        _misses = 0;
        _stageAt = _lastSeen = Raid.Clock;
        _nextFlash = Raid.Clock + Random.Range(0.8f, 1.6f);
        if (_stage > 0) Audio.Play("appear", feet + Vector3.up * 1.7f, 0.5f + 0.15f * _stage, 4f, 60f);
        Detail = $"Stage {_stage + 1} of {LastStage + 1}, {Distance():0.#} m away, through {Describe()}.";
        Plugin.Logger.LogInfo("Unseen: " + Detail);
        return true;
    }

    private static bool Find(float min, float max, float spread, bool scope, out Vector3 feet)
    {
        var eye = Raid.Camera.transform;
        for (int i = 0; i < 30; i++)
        {
            feet = default;
            float distance = Random.Range(min, max);
            Vector3 point;
            if (i % 2 == 0)
            {
                // Where the player looks, which also follows slopes and stairs.
                var way = Quaternion.AngleAxis(Random.Range(-spread, spread) * 0.6f, Vector3.up) * eye.forward;
                if (Physics.Raycast(eye.position, way, out var wall, distance, Raid.Solid, QueryTriggerInteraction.Ignore)) distance = wall.distance - 0.5f;
                if (distance < min * 0.9f) continue;
                point = eye.position + way * distance;
            }
            else
            {
                point = Raid.Head + Raid.Direction(Random.Range(-spread, spread)) * distance;
                if (Raid.Blocked(eye.position, point)) continue;
            }
            if (!Physics.Raycast(point + Vector3.up * 0.3f, Vector3.down, out var ground, 15f, Raid.Solid, QueryTriggerInteraction.Ignore)) continue;
            if (ground.normal.y < 0.75f) continue;
            feet = ground.point;

            var chest = feet + Vector3.up * 1.3f;
            if (Vector3.Distance(chest, eye.position) < min * 0.8f) continue;
            if (scope ? Vector3.Angle(eye.forward, chest - eye.position) > 3.5f : !OnScreen(chest)) continue;
            if (Raid.Blocked(eye.position, chest) || Raid.Blocked(eye.position, feet + Vector3.up * 1.85f)) continue;
            if (Physics.CheckCapsule(feet + Vector3.up * 0.45f, feet + Vector3.up * 1.8f, 0.25f, Raid.Solid, QueryTriggerInteraction.Ignore)) continue;
            if (Raid.BotWithin(feet, 3f)) continue;
            return true;
        }
        feet = default;
        return false;
    }

    private static bool OnScreen(Vector3 point)
    {
        var at = Raid.Camera.WorldToViewportPoint(point);
        return at.z > 0f && at.x > 0.08f && at.x < 0.92f && at.y > 0.02f && at.y < 0.98f;
    }

    /// <summary>The player has it in view, with nothing in between.</summary>
    private bool Watched()
    {
        if (!_placed || !Devices.On) return false;
        var chest = _figure.Feet + Vector3.up * 1.4f;
        var eye = Raid.Camera.transform;
        bool inside = Devices.Goggles != Sight.None ? OnScreen(chest) : Vector3.Angle(eye.forward, chest - eye.position) < 4f;
        return inside && (!Raid.Blocked(eye.position, chest) || !Raid.Blocked(eye.position, chest + Vector3.up * 0.5f));
    }

    private float Distance() => Vector3.Distance(_figure.Feet, Raid.Feet);

    private static string Describe() =>
        (Devices.Best == Sight.Thermal ? "thermal vision" : "night vision") + (Devices.Scope != Sight.None ? " in a scope" : "");

    /// <summary>It is only drawn once the cameras are known to be told apart. If they never are, give up.</summary>
    private void CheckGuard()
    {
        _unguarded = Figure.Guarded ? 0f : _unguarded + Raid.Dt;
        if (_unguarded < 3f) return;
        Plugin.Logger.LogWarning("Unseen: the game's cameras cannot be told apart, so the figure stays hidden.");
        Leave();
    }

    // ---- Interference ----

    /// <summary>Static, louder the closer it is.</summary>
    private void Interfere(bool watched)
    {
        if (!watched)
        {
            Quiet();
            return;
        }
        if (_static == null)
        {
            _static = Audio.Loop("static", Raid.Head, 0.7f, 5f, 20f, 3f);
            if (_static == null) return;
            _static.spatialBlend = 0f;
            _staticVolume = _static.volume;
        }
        _static.volume = _staticVolume * (_state == State.Facing ? 1f : 0.25f + 0.2f * _stage) * Random.Range(0.6f, 1f);
    }

    private void Quiet()
    {
        if (_static != null) Audio.FadeOut(_static);
        _static = null;
    }

    /// <summary>Now and then its head has moved.</summary>
    private void Flash()
    {
        if (Raid.Clock < _nextFlash) return;
        _nextFlash = Raid.Clock + Random.Range(1.5f, 4.5f);
        _figure.Twitch();
    }

    /// <summary>The game's own broken picture effect, cut short.</summary>
    internal static void Glitch(float seconds)
    {
        Audio.Play("glitch", Raid.Head, 0.6f, 5f, 20f, 1f, 3f);
        if (_glitchFailed) return;
        try
        {
            var glitch = EFT.CameraControl.CameraManager.Instance?.EffectsController?.DigitalGlitch;
            if (glitch == null || glitch._isPlaying) return;
            glitch.Play();
            _glitchEnd = Raid.Clock + seconds;
        }
        catch (Exception e)
        {
            _glitchFailed = true;
            Plugin.Logger.LogWarning("The picture does not glitch: " + e.Message);
        }
    }

    private static void EndGlitch()
    {
        if (_glitchEnd <= 0f || Raid.Clock < _glitchEnd) return;
        StopGlitch();
    }

    private static void StopGlitch()
    {
        if (_glitchEnd <= 0f) return;
        _glitchEnd = 0f;
        try { EFT.CameraControl.CameraManager.Instance?.EffectsController?.DigitalGlitch?.Stop(true); }
        catch (Exception e)
        {
            _glitchFailed = true;
            Plugin.Logger.LogWarning("The picture glitch could not be stopped: " + e.Message);
        }
    }

    /// <summary>Called every frame, as a glitch may outlast the event.</summary>
    internal static void Always() => EndGlitch();

    private static void Stun()
    {
        try { Raid.Player.ActiveHealthController?.DoStun(1.5f, 0.5f); }
        catch (Exception e) { Plugin.Logger.LogWarning("No stun: " + e.Message); }
    }

    // ---- Shooting it ----

    private static void Aim(Vector3 feet)
    {
        _target = true;
        _targetFeet = feet;
    }

    /// <summary>A shot by anyone. Only the player's own, through the figure, counts.</summary>
    internal static void HeardShot(Vector3 from, Vector3 way)
    {
        if (!_target || (from - Raid.Head).sqrMagnitude > 9f || way.sqrMagnitude < 0.0001f) return;
        way.Normalize();
        for (float height = 0.2f; height <= 2f; height += 0.3f)
        {
            var to = _targetFeet + Vector3.up * height - from;
            float along = Vector3.Dot(to, way);
            if (along <= 0f || (to - way * along).sqrMagnitude > 0.4f * 0.4f) continue;
            if (Raid.Blocked(from, _targetFeet + Vector3.up * height)) continue;
            _hit = true;
            return;
        }
    }

    private void Shot()
    {
        Plugin.Logger.LogInfo($"Unseen: shot at {Distance():0.#} m.");
        Glitch(0.6f);
        Audio.Play("gone", _figure.Feet + Vector3.up * 1.6f, 1f, 8f, 120f, 1f, 1f);
        Audio.Play("visit", _figure.Feet + Vector3.up * 1.6f, 0.7f, 8f, 120f, 0.9f, 1f);
        Director.Scare(0.15f);
        Leave();
    }

    // ---- Ending ----

    private void Hide()
    {
        _target = false;
        if (_figure != null && _figure.Alive) _figure.Show(Sight.None);
        Quiet();
    }

    private void Leave()
    {
        Hide();
        _state = State.Off;
        _placed = false;
        Figure.Unwatch();
    }

    internal override void Stop()
    {
        Leave();
        StopGlitch();
    }

    protected override void Reset()
    {
        _state = State.Off;
        _placed = _target = _hit = false;
        _static = null;
        _glitchEnd = 0f;
        Figure.Unwatch();
        _figure?.Destroy();
        _figure = null;
    }
}

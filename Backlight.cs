using UnityEngine;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>
/// A light comes on behind the player and throws the shadow of someone right behind them onto the
/// wall in front. It reaches for them. If they turn round, the light goes out and nobody is there.
/// </summary>
internal sealed class Backlight : Haunt
{
    internal override bool ShowsFigure => true;
    private enum State { Off, Waiting, Standing, Reaching, After }

    internal override string Name => "Shadow";
    protected override string About => "When you face a wall in the dark, a light comes on behind you and the wall shows the shadow of someone standing at your back. Turn round and nobody is there.";
    protected override float MinDread => 0.35f;
    protected override float Weight => 1.1f;
    protected override float Cooldown => 360f;
    internal override float Relief => 0.06f;
    internal override bool Running => _state != State.Off;
    internal override bool Busy => _state is State.Standing or State.Reaching or State.After;

    private const float Brightness = 2.4f, StandTime = 1.7f, ReachTime = 1.3f;

    private State _state;
    private Dummy _body;
    private GameObject _lightHolder;
    private Light _light;
    private Vector3 _ahead;
    private float _side, _since, _until, _next;
    private int _tries;
    private string _missing = "";

    protected override bool TryStart(float power)
    {
        if (Raid.InFight)
        {
            Detail = "Not during a fight.";
            return false;
        }
        if (!Raid.Indoors && !Raid.Night)
        {
            Detail = "It is too bright out here. It needs a building or the night.";
            return false;
        }
        _body = Dummy.Make("ParanormalShadow", false, true, true);
        _lightHolder = new GameObject("ParanormalBacklight");
        _light = _lightHolder.AddComponent<Light>();
        _light.enabled = false;
        _light.type = LightType.Spot;
        _light.spotAngle = 100f;
        _light.shadows = LightShadows.Soft;
        _light.shadowStrength = 1f;
        _light.renderMode = LightRenderMode.ForcePixel;
        _light.color = new Color(1f, 0.9f, 0.75f);
        _until = Raid.Clock + 90f;
        _next = 0f;
        _tries = 0;
        Enter(State.Waiting);
        Detail = "Now face a wall 2 to 9 m away, with room behind you.";
        return true;
    }

    internal override bool Poke()
    {
        if (_state == State.Off) return false;
        Detail = _state == State.Waiting ? $"Waiting: {(_missing == "" ? "face a wall" : _missing)}." : "It is happening.";
        return true;
    }

    private void Enter(State state)
    {
        _state = state;
        _since = Raid.Clock;
    }

    protected override void Run()
    {
        if (Raid.InFight || !_body.Alive || _state == State.Waiting && Raid.Clock > _until)
        {
            Plugin.Logger.LogInfo($"Shadow: over, {(Raid.InFight ? "a fight started" : $"no chance came in {_tries} looks, last: {_missing}")}.");
            Reset();
            return;
        }
        float time = Raid.Clock - _since;
        if (_state is State.Standing or State.Reaching && Vector3.Angle(_ahead, Raid.Direction(0f)) > 45f)
        {
            Plugin.Logger.LogInfo("Shadow: you turned round.");
            Dark();
            return;
        }
        switch (_state)
        {
            case State.Waiting:
                if (Raid.Clock < _next) break;
                _next = Raid.Clock + 0.3f;
                _tries++;
                if (!Raid.Indoors && !Raid.Night) _missing = "it is too bright here";
                else if (Raid.Leaving || Raid.NearestBot < 8f) _missing = "someone is near, or this is an extract";
                else if (Place(out float wall))
                {
                    Audio.Play("flick", _lightHolder.transform.position, 0.6f, 3f, 25f, 0.8f, 1f);
                    Plugin.Logger.LogInfo($"Shadow: on a wall {wall:0.#} m ahead, the light {Vector3.Distance(_lightHolder.transform.position, Raid.Head):0.#} m behind you.");
                    Enter(State.Standing);
                }
                break;

            case State.Standing:
                // Stutters on, and once more just before it moves.
                _light.intensity = time < 0.35f && Random.value < 0.45f || time > StandTime - 0.1f ? 0f : Brightness;
                if (time < StandTime) break;
                // Closer, arms out.
                var feet = Raid.Feet - _ahead * 0.95f + Quaternion.AngleAxis(90f, Vector3.up) * _ahead * (_side * 0.45f);
                feet.y = _body.Feet.y;
                _body.Place(feet, Raid.Facing(feet), 4);
                Audio.Play("step", feet, 0.6f, 2f, 20f, 0.75f, 1f);
                Enter(State.Reaching);
                break;

            case State.Reaching:
                _light.intensity = time > ReachTime - 0.35f && Random.value < 0.5f ? Brightness * 0.2f : Brightness;
                if (time < ReachTime) break;
                Plugin.Logger.LogInfo("Shadow: it reached for you.");
                Director.Scare(0.05f);
                Dark();
                break;

            case State.After:
                if (time < 0.9f) break;
                if (Plugin.JumpScares.Value) Audio.Play("breath", Raid.Head + Raid.Behind(20f) * 0.7f, 0.8f, 1.5f, 15f, 0.85f, 1f);
                Reset();
                break;
        }
    }

    private void Dark()
    {
        Audio.Play("pop", _lightHolder.transform.position, 0.6f, 3f, 40f, 1f, 1f);
        _light.enabled = false;
        _body.Hide();
        Enter(State.After);
    }

    /// <summary>A wall ahead, and behind the player room for someone and for a light behind them.</summary>
    private bool Place(out float wall)
    {
        wall = 0f;
        var eye = Raid.Camera.transform.position;
        _ahead = Raid.Direction(0f);
        if (Mathf.Abs(Raid.Camera.transform.forward.y) > 0.5f)
        {
            _missing = "look straight ahead";
            return false;
        }
        if (!Physics.Raycast(eye, _ahead, out var hit, 9f, Raid.Solid, QueryTriggerInteraction.Ignore) || hit.distance < 1.8f ||
            Mathf.Abs(hit.normal.y) > 0.4f || Vector3.Dot(hit.normal, -_ahead) < 0.6f)
        {
            _missing = "no wall 2 to 9 m in front of you";
            return false;
        }
        wall = hit.distance;
        var right = Quaternion.AngleAxis(90f, Vector3.up) * _ahead;
        foreach (float side in Random.value < 0.5f ? new[] { 1f, -1f } : new[] { -1f, 1f })
        {
            var over = eye - _ahead * 1.5f + right * (side * 0.6f);
            if (Raid.Blocked(eye, over) || !Physics.Raycast(over, Vector3.down, out var ground, 2.4f, Raid.Solid, QueryTriggerInteraction.Ignore) || ground.normal.y < 0.95f) continue;
            // As far back as there is room. Too close, and the shadow would fill the whole wall.
            var back = -_ahead + right * (side * 0.12f);
            var low = new Vector3(eye.x, ground.point.y + 1.5f, eye.z);
            float room = Physics.Raycast(low, back, out var behind, 5f, Raid.Solid, QueryTriggerInteraction.Ignore) ? behind.distance - 0.25f : 4.6f;
            if (room < 2.9f) continue;
            _body.Place(ground.point, Raid.Facing(ground.point), 6);
            if (!_body.Fits()) continue;

            _side = side;
            _lightHolder.transform.position = low + back.normalized * room;
            _lightHolder.transform.rotation = Quaternion.LookRotation(_ahead);
            _light.range = room + wall + 5f;
            _light.intensity = 0f;
            _light.enabled = true;
            _body.Show();
            return true;
        }
        _missing = "no room behind you";
        return false;
    }

    protected override void Reset()
    {
        _state = State.Off;
        _body?.Destroy();
        _body = null;
        if (_lightHolder) Object.Destroy(_lightHolder);
        _lightHolder = null;
        _light = null;
    }
}

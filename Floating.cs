using UnityEngine;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>
/// A black figure hangs in the air and drifts towards the player without a sound, through walls, doors and
/// whatever else is in the way. It goes right through the player too, and dissolves behind them.
/// </summary>
internal sealed class Floating : Haunt
{
    internal override bool ShowsFigure => true;
    internal override string Name => "Floating figure";
    protected override string About => "A black figure hangs in the air and floats towards you without a sound, straight through walls and everything else. Shots do nothing to it. It passes through you and is gone. It cannot hurt you.";
    protected override float MinDread => 0.65f;
    protected override float Weight => 1f;
    protected override float Cooldown => 480f;
    internal override float Relief => 0.12f;
    internal override bool Running => _state != State.Off;

    private enum State { Off, Coming, Through, Fading }

    private const float Away = 16f, Pace = 1.35f, Above = 0.32f, Near = 4.5f, Furthest = 34f;

    private State _state;
    private Dummy _body;
    private Vector3 _at, _way;
    private float _since, _until, _shown, _fade, _seen, _closest;
    private bool _inside;

    protected override bool TryStart(float power)
    {
        if (Raid.InFight)
        {
            Detail = "Not during a fight. Wait until 20 seconds after the last shot near you.";
            return false;
        }
        if (Raid.NearestBot < 20f)
        {
            Detail = $"Someone is only {Raid.NearestBot:0} m away.";
            return false;
        }
        // Wherever that is: walls are nothing to it.
        _at = Raid.Feet + Raid.Direction(Random.Range(-28f, 28f)) * Away + Vector3.up * Above;
        _body = Dummy.Make("ParanormalFloating", false, true);
        _shown = _seen = 0f;
        _closest = Away;
        _inside = false;
        _until = Raid.Clock + 50f;
        Enter(State.Coming);
        Draw();
        _body.Show();
        // Not there yet: it fades in.
        Draw();
        bool hidden = Raid.Hidden(Raid.Camera.transform.position, _body.Top);
        Detail = $"It is {_body.Where()}{(hidden ? ", still behind something" : "")}, and it is coming.";
        return true;
    }

    internal override bool Poke()
    {
        if (_state == State.Off) return false;
        Detail = $"It is {_body.Where()}.";
        return true;
    }

    private void Enter(State state)
    {
        _state = state;
        _since = Raid.Clock;
    }

    protected override void Run()
    {
        if (!_body.Alive)
        {
            Reset();
            return;
        }
        if (_state != State.Fading)
        {
            if (Raid.Attacked) Fade(0.4f, "someone shot near you or you were hurt");
            else if (Raid.Leaving) Fade(0.6f, "you are at an extract");
        }
        var to = Raid.Feet - _at;
        float up = to.y + Above + 0.07f * Mathf.Sin(Raid.Clock * 1.1f);
        to.y = 0f;
        float left = to.magnitude;
        switch (_state)
        {
            case State.Coming:
                _shown = Mathf.Min(1f, _shown + Raid.Dt / 1.8f);
                _closest = Mathf.Min(_closest, left);
                if (_body.Watched()) _seen += Raid.Dt;
                if (Raid.Clock > _until) Fade(2f, "its time is up");
                else if (left > Furthest) Fade(1.5f, "you got away");
                if (_state != State.Coming) break;
                if (left > 0.01f) _way = to / left;
                // Always the same pace, and only a little faster for whoever backs away.
                _at += _way * (Pace + (left > Away ? 0.8f : 0f)) * Raid.Dt;
                _at.y += up * (1f - Mathf.Exp(-1.6f * Raid.Dt));
                if (left < 0.45f) Enter(State.Through);
                break;

            case State.Through:
                // Straight on, out of the player's back.
                _at += _way * (Pace * 1.5f) * Raid.Dt;
                if (!_inside)
                {
                    _inside = true;
                    Director.Scare(0.06f);
                    Plugin.Logger.LogInfo($"Floating figure: it goes through you, seen for {_seen:0.0} s.");
                }
                if (Raid.Clock - _since > 1.3f)
                {
                    if (Plugin.JumpScares.Value) Audio.Play("breath", _body.Top, 0.8f, 1.5f, 15f, 0.75f, 1f);
                    Fade(1.6f, "it is through");
                }
                break;

            case State.Fading:
                _at += _way * (Pace * 0.6f) * Raid.Dt;
                _shown -= Raid.Dt / _fade;
                if (_shown > 0f) break;
                Reset();
                return;
        }
        Draw();
    }

    private void Draw()
    {
        var to = Raid.Feet - _at;
        to.y = 0f;
        if (_way == Vector3.zero) _way = to.normalized;
        // Arms out for the player once it is close, and back down behind them.
        float reach = _state == State.Coming ? Mathf.SmoothStep(0f, 1f, (Near - to.magnitude) / 3f) : Mathf.Clamp01(1f - (Raid.Clock - _since));
        if (_state == State.Fading && !_inside) reach = 0f;
        _body.Lean = Mathf.MoveTowards(_body.Lean, reach, 1.6f * Raid.Dt);
        float turn = Mathf.Atan2(_way.x, _way.z) * Mathf.Rad2Deg + 4f * Mathf.Sin(Raid.Clock * 0.7f);
        _body.Place(_at, turn, 13);
        if (!_body.Shown) return;
        _body.Darken(1f, 1f - Mathf.Clamp01(_shown));
        _body.Eyes(_shown > 0.6f);
    }

    private void Fade(float seconds, string why)
    {
        _fade = seconds;
        Plugin.Logger.LogInfo($"Floating figure: gone, {why}. It came as close as {_closest:0.0} m.");
        Enter(State.Fading);
    }

    protected override void Reset()
    {
        _state = State.Off;
        _way = Vector3.zero;
        _body?.Destroy();
        _body = null;
    }
}

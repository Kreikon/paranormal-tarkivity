using UnityEngine;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>
/// A copy of the player stands in the corner of a room with its face to the wall, sobbing. It appears where the
/// player is not looking. Once they come close it falls silent, and only its head turns round to them.
/// </summary>
internal sealed class CornerFigure : Haunt
{
    internal override bool ShowsFigure => true;
    internal override string Name => "Figure in the corner";
    protected override string About => "A copy of you stands in the corner of a room, facing away from you. It is gone when you look back, or turns only its head to you when you come close. Needs a corner nearby. It cannot hurt you.";
    protected override float MinDread => 0.35f;
    protected override float Weight => 1.1f;
    protected override float Cooldown => 420f;
    internal override float Relief => 0.08f;
    internal override bool Running => _state != State.Off;
    internal override bool Busy => _state is State.Standing or State.Turning or State.Fading;

    private enum State { Off, Waiting, Standing, Turning, Fading }

    private const float WaitTime = 45f, StandTime = 75f, Close = 2.4f, Still = 0.7f, TurnTime = 0.55f, StareTime = 0.6f;

    private static CornerFigure _live;

    private State _state;
    private Dummy _body;
    private Vector3 _feet;
    private float _turn, _since, _next, _until, _seen, _lastSeen, _black, _gone, _blackTime, _nextSob;
    private bool _leaves, _struck, _closeBy;

    protected override bool TryStart(float power)
    {
        if (Raid.InFight)
        {
            Detail = "Not during a fight. Wait until 20 seconds after the last shot near you.";
            return false;
        }
        bool found = Corner(true, out _feet, out _turn);
        if (!found && !Corner(false, out _feet, out _turn))
        {
            Detail = "There is no free corner in sight of you. Go into a room.";
            return false;
        }
        _live = this;
        _body = Dummy.Make("ParanormalCornerFigure");
        _body.Hide();
        _seen = _black = _gone = 0f;
        _struck = _closeBy = false;
        // Whether it is still there when they look back.
        _leaves = Random.value < 0.55f;
        _next = 0f;
        _until = Raid.Clock + WaitTime;
        Enter(State.Waiting);
        if (found) Appear();
        else Detail = $"It comes as soon as you look away from the corner {Vector3.Distance(_feet, Raid.Feet):0} m from you. Turn round.";
        return true;
    }

    internal override bool Poke()
    {
        if (_state == State.Off) return false;
        Detail = _state == State.Waiting ? "It waits for you to look away from the corners here." : $"It is {_body.Where()}.";
        return true;
    }

    private void Enter(State state)
    {
        _state = state;
        _since = Raid.Clock;
    }

    private void Appear()
    {
        _body.Place(_feet, _turn, 14);
        _body.Show();
        _until = Raid.Clock + StandTime;
        _lastSeen = Raid.Clock;
        _nextSob = Raid.Clock + 1f;
        Enter(State.Standing);
        Detail = $"It is {_body.Where()}, with its face to the wall.";
        Plugin.Logger.LogInfo($"Figure in the corner: {_body.Where()}.");
    }

    protected override void Run()
    {
        if (!_body.Alive)
        {
            Reset();
            return;
        }
        float time = Raid.Clock - _since;
        if (Raid.Attacked && _state != State.Fading)
        {
            if (_state == State.Waiting) Reset();
            else Fade(0.2f, "someone shot near you or you were hurt");
            if (_state == State.Off) return;
        }
        switch (_state)
        {
            case State.Waiting:
                if (Raid.Clock > _until)
                {
                    Plugin.Logger.LogInfo("Figure in the corner: never came, no corner was out of sight.");
                    Reset();
                    return;
                }
                if (Raid.Clock < _next) return;
                _next = Raid.Clock + 0.5f;
                if (Corner(true, out _feet, out _turn)) Appear();
                return;

            case State.Standing:
                if (Stand()) return;
                break;

            case State.Turning:
                Stare(time);
                break;

            case State.Fading:
                if (_black < 1f) _black = Mathf.Min(1f, _black + Raid.Dt / _blackTime);
                else _gone += Raid.Dt / 0.7f;
                if (_gone >= 1f)
                {
                    Reset();
                    return;
                }
                _body.Darken(_black, _gone);
                break;
        }
    }

    /// <summary>True if it is gone.</summary>
    private bool Stand()
    {
        float away = _body.Distance();
        bool watched = _body.Watched();
        if (watched)
        {
            if (_seen <= 0f) Plugin.Logger.LogInfo($"Figure in the corner: seen, {away:0.0} m away.");
            _seen += Raid.Dt;
            _lastSeen = Raid.Clock;
        }
        // Breathing in sobs, hardly moving.
        _body.Place(_feet, _turn + 1.1f * Mathf.Sin(Raid.Clock * 0.8f), 14);

        if (_struck || watched && away < Close)
        {
            Plugin.Logger.LogInfo($"Figure in the corner: turns its head, {(_struck ? "shot" : "you came close")}.");
            Enter(State.Turning);
            return false;
        }
        if (away < 4.5f) _closeBy = true;
        // Silent for good once someone was close.
        if (!_closeBy && Raid.Clock >= _nextSob)
        {
            _nextSob = Raid.Clock + Random.Range(5f, 9f);
            Audio.Play("whisper7", _body.Top, 0.6f, 2.5f, 25f, 0.9f, 1.2f);
        }
        bool offScreen = _body.OffScreen();
        float unseen = Raid.Clock - _lastSeen;
        if (offScreen && (Raid.Clock > _until || away > 24f || _leaves && _seen > 1f && unseen > 2f && away > 3.5f))
        {
            Plugin.Logger.LogInfo($"Figure in the corner: gone, {(Raid.Clock > _until ? "its time is up" : away > 24f ? "you walked off" : "you looked away")}. Seen for {_seen:0.0} s.");
            Reset();
            return true;
        }
        if (Raid.Clock > _until + 20f || Raid.Leaving) Fade(1.5f, "its time is up");
        return false;
    }

    private void Stare(float time)
    {
        _body.Place(_feet, _turn, 14);
        float turned = Mathf.SmoothStep(0f, 1f, (time - Still) / TurnTime);
        if (turned > 0f)
        {
            var eye = Raid.Camera.transform.position;
            var to = eye - _body.Top;
            float up = to.y;
            to.y = 0f;
            var ahead = Quaternion.Euler(0f, _turn, 0f) * Vector3.forward;
            float round = Vector3.SignedAngle(ahead, to, Vector3.up);
            var way = Quaternion.AngleAxis(round * turned, Vector3.up) * ahead * Mathf.Max(0.3f, to.magnitude);
            // From the floor up to the player's eyes, askew.
            way.y = Mathf.Lerp(-0.5f * way.magnitude, up, turned);
            _body.Stare(_body.Top + way, 22f * turned);
        }
        if (time > Still && !_leaves)
        {
            // Once only.
            _leaves = true;
            Audio.Play("creak", _body.Top, 0.7f, 2f, 20f, 1.4f, 1.2f);
        }
        if (time < Still + TurnTime + StareTime) return;
        if (Plugin.JumpScares.Value) Audio.Play("visit", _body.Top, 0.8f, 3f, 40f, 1f, 1.5f);
        Director.Scare(0.08f);
        Fade(0.15f, "it looked at you");
    }

    private void Fade(float seconds, string why)
    {
        Plugin.Logger.LogInfo($"Figure in the corner: fades, {why}. Seen for {_seen:0.0} s.");
        _blackTime = seconds;
        Enter(State.Fading);
    }

    /// <summary>
    /// Where two walls meet, with room for someone and in sight of the player. Either only where they are not
    /// looking, or anywhere.
    /// </summary>
    private static bool Corner(bool unwatched, out Vector3 feet, out float turn)
    {
        feet = default;
        turn = 0f;
        float best = float.MaxValue, start = Random.Range(0f, 8f);
        var from = Raid.Feet + Vector3.up * 1.25f;
        for (int i = 0; i < 45; i++)
        {
            if (!Wall(from, Raid.Direction(start + i * 8f), 18f, out var wall)) continue;
            foreach (float side in new[] { -1f, 1f })
            {
                var along = Vector3.Cross(Vector3.up, wall.normal).normalized * side;
                var beside = wall.point + wall.normal * 0.45f;
                if (!Wall(beside, along, 7f, out var other) || Mathf.Abs(Vector3.Dot(wall.normal, other.normal)) > 0.35f) continue;
                var spot = beside + along * (other.distance - 0.45f);
                float away = Vector3.Distance(spot, from);
                float order = Mathf.Abs(away - 7f) + Random.Range(0f, 2f);
                if (away is < 3.5f or > 18f || order >= best) continue;
                if (unwatched && Raid.InView(spot)) continue;
                if (!Puddles.Floor(spot, out var floor) || Mathf.Abs(floor.y - Raid.Feet.y) > 2.2f) continue;
                if (Raid.BotWithin(floor, 3f) || Raid.Hidden(Raid.Head, floor + Vector3.up * 1.5f)) continue;
                bool free = true;
                foreach (float high in new[] { 0.42f, 0.8f, 1.2f, 1.6f })
                    free &= !Physics.CheckSphere(floor + Vector3.up * high, 0.26f, Raid.Solid, QueryTriggerInteraction.Ignore);
                if (!free) continue;
                // Both walls are there from the knees to above the head.
                bool whole = true;
                foreach (float high in new[] { 0.5f, 1.1f, 1.85f })
                    whole &= Wall(floor + Vector3.up * high, -wall.normal, 0.8f, out _) && Wall(floor + Vector3.up * high, -other.normal, 0.8f, out _);
                if (!whole) continue;
                best = order;
                feet = floor;
                var into = -(wall.normal + other.normal);
                turn = Mathf.Atan2(into.x, into.z) * Mathf.Rad2Deg;
            }
        }
        return best < float.MaxValue;
    }

    private static bool Wall(Vector3 from, Vector3 way, float reach, out RaycastHit hit) =>
        Physics.Raycast(from, way, out hit, reach, Raid.Solid, QueryTriggerInteraction.Ignore) && Mathf.Abs(hit.normal.y) < 0.2f && Gore.Bare(hit) && !Raid.IsGlass(hit.collider);

    /// <summary>True if the shot was meant for it.</summary>
    internal static bool HeardShot(Vector3 from, Vector3 way)
    {
        var live = _live;
        if (live == null || live._state is State.Off or State.Waiting || !Raid.Ready || live._body is not { Alive: true }) return false;
        if ((from - Raid.Head).sqrMagnitude > 9f || way.sqrMagnitude < 0.0001f || !live._body.Hit(from, way.normalized)) return false;
        live._struck = true;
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

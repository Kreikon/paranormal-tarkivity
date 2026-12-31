using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>
/// Far away someone stands in flames and does not move. Once the player has seen them they point,
/// and stagger closer. Then they scream, the fire goes out, and only a scorched patch is left.
/// </summary>
internal sealed class Burning : Haunt
{
    internal override bool ShowsFigure => true;
    private enum State { Off, Standing, Pointing, Walking, Dying, Embers }

    internal override string Name => "Burning figure";
    protected override string About => "A burning figure appears in the distance. When you look at it, it points at you and staggers closer, then screams and goes out. It never reaches you and cannot hurt you.";
    protected override float MinDread => 0.4f;
    protected override float Weight => 1.2f;
    protected override float Cooldown => 420f;
    internal override float Relief => 0.08f;
    internal override bool Running => _state != State.Off;
    internal override bool Busy => _state is State.Pointing or State.Walking or State.Dying;

    private const float Closest = 14f, Furthest = 70f, Nearest = 9f;
    private const float PointTime = 1.8f, DieTime = 1.5f, EmberTime = 25f, Pace = 0.95f;

    private static Burning _live;

    private State _state;
    private Dummy _body;
    private Flames _flames;
    private Puddle _scorch;
    private GameObject _lightHolder;
    private Light _light;
    private AudioSource _crackle;
    private Vector3 _feet;
    private float _since, _seen, _hidden, _strength, _walked, _walk, _phase, _until;
    private int _moves;

    protected override bool TryStart(float power)
    {
        if (Raid.InFight)
        {
            Detail = "Not during a fight.";
            return false;
        }
        _body = Dummy.Make("ParanormalBurning", false, true);
        _flames = new Flames();
        _lightHolder = new GameObject("ParanormalFire");
        _light = _lightHolder.AddComponent<Light>();
        _light.enabled = false;
        _light.type = LightType.Point;
        _light.shadows = LightShadows.None;
        _light.color = new Color(1f, 0.5f, 0.16f);
        _light.range = 14f;
        _moves = 0;
        _walk = Mathf.Lerp(5f, 9f, power);
        if (!Appear())
        {
            Reset();
            Detail = $"Nothing in the open at least {Closest:0} m away.";
            return false;
        }
        _until = Raid.Clock + 150f;
        _live = this;
        Detail = $"It is burning, {_body.Where()}.";
        return true;
    }

    internal override bool Poke()
    {
        // Only the scorched patch is left, which need not keep a new one waiting.
        if (_state == State.Embers) Reset();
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
        float time = Raid.Clock - _since;
        if (_state == State.Embers)
        {
            // The last smoke, and the patch on the ground.
            if (_body.Alive) _flames.Draw(_body, 0f, time < 4f ? 0.5f : 0f);
            _scorch?.Draw(Mathf.Clamp01((EmberTime - time) / 5f));
            if (time > EmberTime) Reset();
            return;
        }
        if (!_body.Alive)
        {
            Reset();
            return;
        }
        if (_state != State.Dying && (Raid.InFight || Raid.Clock > _until)) Die(Raid.InFight ? "a fight started" : "its time is up", false);
        time = Raid.Clock - _since;

        bool watched = _state != State.Dying && _body.Watched();
        switch (_state)
        {
            case State.Standing:
                _strength = Mathf.MoveTowards(_strength, 1f, Raid.Dt / 1.4f);
                if (watched)
                {
                    _hidden = 0f;
                    _seen += Raid.Dt;
                    if (_body.Distance() < Nearest + 2f) Die("you came too close", true);
                    else if (_seen > 1.6f)
                    {
                        Plugin.Logger.LogInfo($"Burning figure: seen, {_body.Where()}.");
                        _body.Place(_feet, Raid.Facing(_feet), 7);
                        Enter(State.Pointing);
                    }
                    break;
                }
                _hidden += Raid.Dt;
                if (_hidden < 28f) break;
                // Never noticed, or the player has gone elsewhere.
                if (++_moves > 3 || !Appear())
                {
                    Plugin.Logger.LogInfo("Burning figure: gone without being seen.");
                    Reset();
                    return;
                }
                Plugin.Logger.LogInfo($"Burning figure: moved, {_body.Where()}.");
                break;

            case State.Pointing:
                if (time < PointTime) break;
                _walked = _phase = 0f;
                Enter(State.Walking);
                break;

            case State.Walking:
                Walk();
                if (_body.Distance() < Nearest) Die("close enough", true);
                else if (time > _walk) Die("it is done", true);
                break;

            case State.Dying:
                // It flares up once more, and then goes out from one moment to the next.
                _strength = time < DieTime * 0.55f ? Mathf.Lerp(1f, 1.6f, time / (DieTime * 0.55f)) : Mathf.Max(0f, 1.6f * (1f - (time - DieTime * 0.55f) / (DieTime * 0.3f)));
                float gone = Mathf.Clamp01((time - DieTime * 0.6f) / (DieTime * 0.4f));
                if (gone > 0f) _body.Darken(1f, gone);
                if (time < DieTime) break;
                _light.enabled = false;
                _body.Hide();
                if (Physics.Raycast(_feet + Vector3.up * 0.5f, Vector3.down, out var ground, 1.2f, Raid.Solid, QueryTriggerInteraction.Ignore)) _scorch = new Puddle(ground.point, 0.55f);
                Enter(State.Embers);
                return;
        }

        _flames.Draw(_body, _strength, 1f);
        _light.intensity = 3.2f * _strength * (0.7f + 0.5f * Mathf.PerlinNoise(Raid.Clock * 7f, 0.4f));
        // A little towards the player, so that the side they see of the ground is lit.
        var to = (Raid.Camera.transform.position - _body.Middle).normalized;
        _lightHolder.transform.position = _body.Middle + to * 0.5f + Vector3.up * 0.4f;
        if (_crackle) _crackle.transform.position = _body.Middle;
    }

    /// <summary>Stiff, dragging steps. It stops where the way is blocked.</summary>
    private void Walk()
    {
        // In lurches rather than evenly.
        float lurch = 0.45f + 1.1f * Mathf.Abs(Mathf.Sin(_phase * Mathf.PI));
        float step = Pace * lurch * Raid.Dt;
        var way = Raid.Camera.transform.position - _feet;
        way.y = 0f;
        way.Normalize();
        var next = _feet + way * step;
        bool open = !Raid.Blocked(_feet + Vector3.up * 0.7f, _feet + Vector3.up * 0.7f + way * 0.55f) &&
                    Physics.Raycast(next + Vector3.up * 0.6f, Vector3.down, out var ground, 1.3f, Raid.Solid, QueryTriggerInteraction.Ignore) && ground.normal.y > 0.6f;
        if (open)
        {
            Physics.Raycast(next + Vector3.up * 0.6f, Vector3.down, out ground, 1.3f, Raid.Solid, QueryTriggerInteraction.Ignore);
            next.y = Mathf.Lerp(_feet.y, ground.point.y, Mathf.Clamp01(Raid.Dt * 10f));
            _feet = next;
            _walked += step;
            _phase += step / 0.62f;
        }
        _body.Stride = _phase;
        _body.Place(_feet, Raid.Facing(_feet) + 5f * Mathf.Sin(_phase * Mathf.PI), 8);
    }

    private void Die(string why, bool loud)
    {
        Plugin.Logger.LogInfo($"Burning figure: goes out, {why}, {_body.Where()}, walked {_walked:0.#} m.");
        Audio.FadeOut(_crackle);
        _crackle = null;
        Audio.Play("whoosh", _body.Middle, 0.8f, 8f, 110f, 0.8f, 1f);
        if (loud)
        {
            Audio.Play("scream", _body.Top, 0.8f, 9f, 130f, 0.85f, 1f);
            Director.Scare(0.05f);
        }
        Enter(State.Dying);
    }

    // ---- Where it stands ----

    /// <summary>In the open and far off. Out of view if possible, else it catches fire before the player's eyes.</summary>
    private bool Appear()
    {
        var eye = Raid.Camera.transform.position;
        float bestScore = 0f;
        Vector3 best = default;
        int spots = 0;
        for (int i = 0; i < 220 && spots < 14; i++)
        {
            bool aside = i < 130;
            var flat = Raid.Direction(aside ? Random.Range(48f, 150f) * (Random.value < 0.5f ? 1f : -1f) : Random.Range(-45f, 45f));
            var way = Quaternion.AngleAxis(-Random.Range(-7f, 9f), Vector3.Cross(flat, Vector3.up)) * flat;
            bool struck = Physics.Raycast(eye, way, out var hit, Furthest + 10f, Raid.Solid, QueryTriggerInteraction.Ignore);
            float open = Mathf.Min(struck ? hit.distance - 0.8f : Furthest, Furthest);
            if (open < Closest) continue;
            Vector3 feet;
            if (struck && hit.normal.y > 0.8f && hit.distance < Furthest) feet = hit.point;
            else
            {
                var over = eye + way * Random.Range(Mathf.Max(Closest, open * 0.6f), open);
                if (!Physics.Raycast(over, Vector3.down, out var ground, 20f, Raid.Solid, QueryTriggerInteraction.Ignore) || ground.normal.y < 0.8f) continue;
                feet = ground.point;
            }
            float distance = Vector3.Distance(feet, eye);
            if (distance < (aside ? Closest : 25f) || distance > Furthest || Raid.BotWithin(feet, 10f)) continue;
            if (Raid.Hidden(eye, feet + Vector3.up * 1.7f) || Raid.Hidden(eye, feet + Vector3.up * 0.8f)) continue;
            if (Physics.CheckSphere(feet + Vector3.up * 1.1f, 0.4f, Raid.Solid, QueryTriggerInteraction.Ignore)) continue;
            spots++;
            // About 35 m is best: far off, but still a person.
            float score = 1f + (aside ? 1f : 0f) + Mathf.Clamp01(1f - Mathf.Abs(distance - 35f) / 30f);
            if (score <= bestScore) continue;
            bestScore = score;
            best = feet;
        }
        if (spots == 0) return false;

        _feet = best;
        _body.Hide();
        _body.Eyes(false);
        _body.Place(best, Raid.Facing(best), 6);
        _body.Show();
        _flames.Clear();
        _seen = _hidden = _strength = _walked = 0f;
        _light.intensity = 0f;
        _light.enabled = true;
        Audio.FadeOut(_crackle);
        Audio.Play("whoosh", _body.Middle, 0.8f, 8f, 110f, 1f, 1f);
        _crackle = Audio.Loop("burn", _body.Middle, 0.9f, 7f, 90f, 1f);
        Enter(State.Standing);
        return true;
    }

    /// <summary>True if the shot was meant for it, which is no fight.</summary>
    internal static bool HeardShot(Vector3 from, Vector3 way)
    {
        var live = _live;
        if (live is not { _state: State.Standing or State.Pointing or State.Walking } || !Raid.Ready || live._body is not { Alive: true }) return false;
        if ((from - Raid.Head).sqrMagnitude > 9f || way.sqrMagnitude < 0.0001f || !live._body.Hit(from, way.normalized)) return false;
        live.Die("shot at", true);
        return true;
    }

    protected override void Reset()
    {
        _state = State.Off;
        _live = null;
        Audio.FadeOut(_crackle);
        _crackle = null;
        _body?.Destroy();
        _body = null;
        _flames?.Destroy();
        _flames = null;
        _scorch?.Destroy();
        _scorch = null;
        if (_lightHolder) Object.Destroy(_lightHolder);
        _lightHolder = null;
        _light = null;
    }
}

/// <summary>Smoke, flames and sparks that rise from a body, in one mesh. Each is a soft spot turned to the camera.</summary>
internal sealed class Flames
{
    private const int Smoke = 44, Fire = 210, Sparks = 26, All = Smoke + Fire + Sparks, Around = 8, Each = 1 + Around;

    private struct Bit
    {
        internal Vector3 At, Way;
        internal float Age, Life, Size, Phase;
        internal bool Alive;
    }

    private readonly GameObject _object;
    private readonly Mesh _mesh;
    private readonly Material _material;
    private readonly Il2CppStructArray<Vector3> _points = new(All * Each);
    private readonly Il2CppStructArray<Color> _colors = new(All * Each);
    private readonly Bit[] _bits = new Bit[All];
    private readonly Vector2[] _circle = new Vector2[Around];

    internal Flames()
    {
        // Brighter than white, so that it glows.
        _material = Disc.Glowing(3050);
        _material.color = new Color(Bright, Bright, Bright, 1f);
        for (int a = 0; a < Around; a++) _circle[a] = new Vector2(Mathf.Cos(2f * Mathf.PI * a / Around), Mathf.Sin(2f * Mathf.PI * a / Around));
        var triangles = new Il2CppStructArray<int>(All * Around * 3);
        // Drawn in this order: smoke at the back, sparks in front.
        for (int i = 0, t = 0; i < All; i++)
        for (int a = 0; a < Around; a++)
        {
            triangles[t++] = i * Each;
            triangles[t++] = i * Each + 1 + a;
            triangles[t++] = i * Each + 1 + (a + 1) % Around;
        }
        _mesh = new Mesh { name = "ParanormalFlames" };
        _mesh.MarkDynamic();
        _mesh.vertices = _points;
        _mesh.colors = _colors;
        _mesh.triangles = triangles;
        _object = Disc.Make("ParanormalFlames", _mesh, _material);
        Clear();
    }

    private const float Bright = 2.6f;

    internal void Clear()
    {
        for (int i = 0; i < All; i++) _bits[i] = new Bit { Age = -Random.Range(0f, i < Smoke ? 3f : 0.8f) };
    }

    /// <summary>1 = burning well. Smoke has its own strength, as it stays longer.</summary>
    internal void Draw(Dummy body, float fire, float smoke)
    {
        var origin = _object.transform.position = body.Middle;
        var eye = Raid.Camera.transform.position;
        var view = origin - eye;
        // Larger from far off, or it would be a mere speck.
        float far = 1f + view.magnitude / 90f;
        var right = Vector3.Cross(Vector3.up, view).normalized;
        var up = Vector3.Cross(view.normalized, right);
        for (int i = 0; i < All; i++)
        {
            ref var bit = ref _bits[i];
            bool isSmoke = i < Smoke, isSpark = i >= Smoke + Fire;
            bit.Age += Raid.Dt;
            if (bit.Age >= 0f && (!bit.Alive || bit.Age > bit.Life))
            {
                bit.Alive = Random.value < (isSmoke ? smoke : fire);
                if (!bit.Alive) bit.Age = -0.1f;
                else Renew(ref bit, body, isSmoke, isSpark, fire);
            }
            if (!bit.Alive || bit.Age < 0f)
            {
                Shape(i * Each, Vector3.zero, right, up, 0f, 0f, 0f, Color.clear, Color.clear);
                continue;
            }
            float age = bit.Age / bit.Life;
            bit.At += bit.Way * Raid.Dt;
            float sway = Mathf.Sin(bit.Phase + bit.Age * (isSmoke ? 1.4f : 9f)) * (isSmoke ? 0.16f : 0.045f) * age;
            var at = bit.At + right * sway - origin;
            if (isSmoke)
            {
                float alpha = 0.2f * Mathf.Clamp01(age * 5f) * (1f - age);
                Shape(i * Each, at, right, up, bit.Size * (0.5f + 2.4f * age) * far, 1f, 0f, new Color(0.012f, 0.011f, 0.01f, alpha), new Color(0.012f, 0.011f, 0.01f, 0f));
            }
            else if (isSpark)
            {
                var glow = new Color(1f, 0.5f - 0.3f * age, 0.12f, 1f - age);
                Shape(i * Each, at, right, up, 0.013f * far, 1f, 0f, glow, glow);
            }
            else
            {
                // Pale yellow at first, then orange, and dark red at the tip.
                var core = age < 0.35f
                    ? Color.Lerp(new Color(1f, 0.82f, 0.42f), new Color(1f, 0.42f, 0.08f), age / 0.35f)
                    : Color.Lerp(new Color(1f, 0.42f, 0.08f), new Color(0.45f, 0.07f, 0.01f), (age - 0.35f) / 0.65f);
                core.a = 0.62f * Mathf.Clamp01(age * 8f + 0.2f) * (1f - age * age);
                var rim = new Color(core.r * 0.8f, core.g * 0.4f, core.b * 0.2f, 0f);
                Shape(i * Each, at, right, up, bit.Size * (1f - 0.65f * age) * Mathf.Lerp(0.7f, 1.15f, fire) * far, 1.35f, 0.9f, core, rim);
            }
        }
        _mesh.vertices = _points;
        _mesh.colors = _colors;
        _mesh.bounds = new Bounds(Vector3.up * 2f, Vector3.one * 14f);
    }

    private static void Renew(ref Bit bit, Dummy body, bool smoke, bool spark, float fire)
    {
        bit.Age = 0f;
        bit.Phase = Random.Range(0f, 6.28f);
        bit.At = body.Somewhere() + Random.insideUnitSphere * 0.08f;
        if (smoke)
        {
            bit.At += Vector3.up * 0.5f;
            bit.Life = Random.Range(2.2f, 3.6f);
            bit.Size = Random.Range(0.18f, 0.3f);
            bit.Way = new Vector3(0.22f, Random.Range(0.9f, 1.4f), 0.1f);
        }
        else if (spark)
        {
            bit.Life = Random.Range(0.7f, 1.6f);
            bit.Way = new Vector3(Random.Range(-0.5f, 0.6f), Random.Range(1.2f, 2.6f), Random.Range(-0.5f, 0.5f));
        }
        else
        {
            bit.Life = Random.Range(0.35f, 0.85f);
            bit.Size = Random.Range(0.08f, 0.17f);
            bit.Way = new Vector3(Random.Range(-0.1f, 0.14f), Random.Range(0.7f, 1.5f) * Mathf.Max(0.6f, fire), Random.Range(-0.1f, 0.1f));
        }
    }

    /// <summary>A round spot, or a tongue with its tip upwards.</summary>
    private void Shape(int first, Vector3 at, Vector3 right, Vector3 up, float size, float tall, float tip, Color core, Color rim)
    {
        _points[first] = at;
        _colors[first] = core;
        for (int a = 0; a < Around; a++)
        {
            float x = _circle[a].x, y = _circle[a].y, high = Mathf.Max(0f, y) * tip;
            _points[first + 1 + a] = at + right * (x * size * (1f - 0.5f * high)) + up * (y * size * tall * (1f + 1.1f * high));
            _colors[first + 1 + a] = rim;
        }
    }

    internal void Destroy()
    {
        if (_object) Object.Destroy(_object);
        if (_mesh) Object.Destroy(_mesh);
        if (_material) Object.Destroy(_material);
    }
}

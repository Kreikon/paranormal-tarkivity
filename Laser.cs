using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>
/// A red laser sight from somewhere far off searches for the player, finds them and stays on them.
/// Behind cover it waits on the wall. Nobody is at the other end.
/// </summary>
internal sealed class Laser : Haunt
{
    private enum State { Off, Searching, Locked, Silence }

    internal override string Name => "Laser";
    protected override string About => "A red laser sight finds you from somewhere in the distance and stays on you. It goes out if you hide, look straight at where it comes from, or shoot at it. Nobody is there and it cannot hurt you.";
    protected override float MinDread => 0.25f;
    protected override float Weight => 1.2f;
    protected override float Cooldown => 320f;
    internal override float Relief => 0.05f;
    internal override bool Running => _state != State.Off;

    private const float Closest = 7f, Furthest = 60f, SearchTime = 3.8f;

    private static Laser _live;

    private State _state;
    private Ray3 _beam;
    private Disc _dot, _glare;
    private GameObject _lightHolder;
    private Light _light;
    private Vector3 _source, _aim, _from;
    private float _since, _lockTime, _covered, _stared, _strength;
    private bool _hit, _clicked, _found;

    protected override bool TryStart(float power)
    {
        if (Raid.InFight)
        {
            Detail = "Not during a fight.";
            return false;
        }
        if (!FindSource(out _source, out string kind))
        {
            Detail = $"No place at least {Closest:0} m away that can see you.";
            return false;
        }
        _beam = new Ray3();
        _dot = new Disc("ParanormalDot");
        _glare = new Disc("ParanormalGlare");
        _lightHolder = new GameObject("ParanormalRed");
        _light = _lightHolder.AddComponent<Light>();
        _light.enabled = false;
        _light.type = LightType.Point;
        _light.shadows = LightShadows.None;
        _light.color = new Color(1f, 0.05f, 0.03f);
        _light.range = 1.4f;

        // It begins on the ground before the player, where they will notice it.
        _from = Raid.Direction(Random.Range(-28f, 28f)) * Random.Range(3.5f, 5f);
        _aim = Raid.Feet + _from;
        _lockTime = Mathf.Lerp(7f, 13f, power);
        _covered = _stared = 0f;
        _hit = _clicked = _found = false;
        _live = this;
        Enter(State.Searching);
        Audio.Play("flick", _source, 0.4f, 6f, 60f, 1.2f, 1.5f);
        Detail = $"From {Where()} ({kind}).";
        return true;
    }

    internal override bool Poke()
    {
        if (_state is State.Off or State.Silence) return false;
        Detail = $"It comes from {Where()}.";
        return true;
    }

    private void Enter(State state)
    {
        _state = state;
        _since = Raid.Clock;
    }

    protected override void Run()
    {
        if (Raid.InFight)
        {
            Plugin.Logger.LogInfo("Laser: off, a fight started.");
            Reset();
            return;
        }
        float time = Raid.Clock - _since;
        if (_state == State.Silence)
        {
            // It had them all that time, and then the trigger is pulled right behind them.
            if (!_clicked && time > 1.6f)
            {
                _clicked = true;
                Audio.Play("flick", Raid.Head + Raid.Behind(15f) * 0.8f, 0.9f, 1.5f, 15f, 0.6f, 1f);
                Director.Scare(0.04f);
            }
            if (time < 2.6f) return;
            Audio.Play("breath", Raid.Head + Raid.Behind(20f) * 0.7f, 0.8f, 1.5f, 15f, 0.8f, 1f);
            Reset();
            return;
        }

        var eye = Raid.Camera.transform.position;
        Aim(time, eye);
        Draw(eye);
        Judge(time, eye);
    }

    private void Aim(float time, Vector3 eye)
    {
        var chest = eye - Vector3.up * 0.32f;
        Vector3 goal;
        float sway;
        if (_state == State.Searching)
        {
            float way = Mathf.SmoothStep(0f, 1f, time / SearchTime);
            goal = Vector3.Lerp(Raid.Feet + _from, chest, way);
            sway = Mathf.Lerp(0.5f, 0.08f, way);
        }
        else
        {
            // From the chest slowly up to the eyes.
            goal = Vector3.Lerp(chest, eye - Vector3.up * 0.04f, Mathf.SmoothStep(0f, 1f, (time - 1.5f) / 2.5f));
            sway = 0.07f;
        }
        goal += new Vector3(Mathf.PerlinNoise(Raid.Clock * 1.3f, 0.3f) - 0.5f, Mathf.PerlinNoise(0.7f, Raid.Clock * 1.6f) - 0.5f, Mathf.PerlinNoise(Raid.Clock * 1.1f, 5.1f) - 0.5f) * (2f * sway);
        // A hand holds it, so it lags behind someone who moves.
        _aim = Vector3.Lerp(_aim, goal, 1f - Mathf.Exp(-7f * Raid.Dt));
    }

    private void Draw(Vector3 eye)
    {
        var way = (_aim - _source).normalized;
        // Where the beam passes the player's body.
        float along = Vector3.Dot(eye - Vector3.up * 0.3f - _source, way);
        var pass = _source + way * along;
        var aside = pass - eye;
        aside.y = 0f;
        _hit = along > 1f && aside.magnitude < 0.24f && pass.y > Raid.Feet.y && pass.y < eye.y + 0.12f;
        var end = _hit ? pass - way * 0.22f : _source + way * 90f;
        var normal = -way;
        if (Raid.Strike(_source, end, out var struck))
        {
            _hit = false;
            end = struck.point;
            normal = struck.normal;
        }

        float flicker = 0.82f + 0.18f * Mathf.PerlinNoise(Raid.Clock * 9f, 2f);
        // Settles in when it comes on.
        _strength = Mathf.MoveTowards(_strength, 1f, Raid.Dt * 3f);
        float alpha = flicker * _strength;
        _beam.Draw(_source, end, eye, (Raid.Night || Raid.Indoors ? 0.3f : 0.14f) * alpha);

        float far = Vector3.Distance(end, eye);
        _dot.Draw(end + normal * 0.012f, Vector3.Slerp(normal, (eye - end).normalized, 0.35f), Mathf.Max(0.014f, far * 0.0032f), far > 0.3f ? alpha : 0f);

        // Blinding when it points at the eyes.
        var miss = eye - _source;
        miss -= way * Vector3.Dot(miss, way);
        float blind = _hit ? Mathf.Clamp01(1f - miss.magnitude / 0.35f) : 0f;
        var back = eye - _source;
        float size = back.magnitude * Mathf.Lerp(0.004f, 0.045f, blind * blind) * Mathf.Lerp(0.85f, 1.1f, flicker);
        _glare.Draw(_source + back.normalized * 0.15f, back, size, alpha);

        _light.enabled = _hit;
        if (!_hit) return;
        _lightHolder.transform.position = end - way * 0.15f;
        _light.intensity = 0.7f * alpha;
    }

    private void Judge(float time, Vector3 eye)
    {
        if (_state == State.Searching)
        {
            if (time < SearchTime) return;
            Enter(State.Locked);
            Plugin.Logger.LogInfo($"Laser: {(_hit ? "on you" : "waits for you to come out")}, from {Where()}.");
            return;
        }
        if (_hit)
        {
            _covered = 0f;
            if (!_found)
            {
                _found = true;
                Director.Scare(0.04f);
            }
        }
        else _covered += Raid.Dt;

        var to = _source - eye;
        bool stares = Vector3.Angle(Raid.Camera.transform.forward, to) < 5f && !Raid.Hidden(eye, _source);
        // Everyone looks there first, so it only counts once the beam has been on them for a while.
        _stared = stares && time > 4f ? _stared + Raid.Dt : Mathf.Max(0f, _stared - Raid.Dt);

        if (_stared > 2.5f) Out("you looked at where it came from", false);
        else if (to.magnitude < 4f) Out("you walked up to it", false);
        else if (_covered > 6f) Out("it lost you", false);
        else if (time > _lockTime + 8f) Out("its time is up", false);
        else if (time > _lockTime && _hit) Out("it had you the whole time", Plugin.JumpScares.Value);
    }

    private void Out(string why, bool ending)
    {
        Plugin.Logger.LogInfo($"Laser: off, {why}, from {Where()}.");
        Audio.Play("flick", _source, 0.4f, 6f, 60f, 0.9f, 1.5f);
        if (!ending)
        {
            Reset();
            return;
        }
        Hide();
        _clicked = false;
        Enter(State.Silence);
    }

    // ---- Where it comes from ----

    /// <summary>A window or a far corner, rather high up, with a clear line to the player.</summary>
    private static bool FindSource(out Vector3 source, out string kind)
    {
        var chest = Raid.Camera.transform.position - Vector3.up * 0.3f;
        source = default;
        kind = "";
        float best = 0f;
        foreach (var pane in Raid.Windows)
        {
            var to = pane.center - chest;
            float distance = to.magnitude;
            if (distance < Closest + 2f || distance > Furthest) continue;
            float score = 1.6f + Mathf.Min(1.5f, distance / 20f) + (to.y > 2f ? 0.6f : 0f) + Ahead(to) + Random.Range(0f, 1f);
            if (score <= best) continue;
            var spot = pane.center + to / distance * 0.5f;
            if (Raid.Hidden(chest, spot) || Raid.BotWithin(spot, 6f)) continue;
            best = score;
            source = spot;
            kind = "a window";
        }
        for (int i = 0; i < 120; i++)
        {
            var way = Quaternion.AngleAxis(Random.Range(-180f, 180f), Vector3.up) * Quaternion.AngleAxis(-Random.Range(-4f, 28f), Vector3.right) * Vector3.forward;
            if (!Physics.Raycast(chest, way, out var wall, Furthest, Raid.Solid, QueryTriggerInteraction.Ignore) || wall.distance < Closest) continue;
            var spot = wall.point + wall.normal * 0.25f + (wall.normal.y > 0.7f ? Vector3.up * 1.3f : Vector3.zero);
            var to = spot - chest;
            float score = Mathf.Min(1.5f, to.magnitude / 20f) + (to.y > 2f ? 0.6f : 0f) + Ahead(to) + Random.Range(0f, 1f);
            if (score <= best || Raid.Hidden(chest, spot) || Raid.BotWithin(spot, 6f)) continue;
            best = score;
            source = spot;
            kind = "a dark corner";
        }
        return best > 0f;
    }

    /// <summary>From the front or the side the beam itself can be seen. Not from right where they look.</summary>
    private static float Ahead(Vector3 to)
    {
        to.y = 0f;
        float angle = Vector3.Angle(Raid.Direction(0f), to);
        return angle is > 15f and < 100f ? 0.8f : 0f;
    }

    private string Where()
    {
        var to = _source - Raid.Camera.transform.position;
        float up = to.y;
        float metres = to.magnitude;
        to.y = 0f;
        float angle = Vector3.SignedAngle(Raid.Direction(0f), to, Vector3.up);
        string side = Mathf.Abs(angle) < 45f ? "in front of you" : Mathf.Abs(angle) > 135f ? "behind you" : angle < 0f ? "to your left" : "to your right";
        return $"{metres:0} m away, {side}{(Mathf.Abs(up) > 1.5f ? $", {Mathf.Abs(up):0} m {(up > 0f ? "higher" : "lower")}" : "")}";
    }

    /// <summary>True if the shot was meant for it, which is no fight.</summary>
    internal static bool HeardShot(Vector3 from, Vector3 way)
    {
        var live = _live;
        if (live is not { _state: State.Searching or State.Locked } || !Raid.Ready) return false;
        if ((from - Raid.Head).sqrMagnitude > 9f || way.sqrMagnitude < 0.0001f) return false;
        way = way.normalized;
        var to = live._source - from;
        float along = Vector3.Dot(to, way);
        if (along < 0f || (to - way * along).magnitude > 0.5f + along * 0.02f) return false;
        Audio.Play("pop", live._source, 0.6f, 5f, 60f, 1.2f, 1.5f);
        live.Out("shot out", false);
        return true;
    }

    private void Hide()
    {
        _beam?.Destroy();
        _dot?.Destroy();
        _glare?.Destroy();
        _beam = null;
        _dot = _glare = null;
        if (_lightHolder) Object.Destroy(_lightHolder);
        _lightHolder = null;
        _light = null;
        _strength = 0f;
    }

    protected override void Reset()
    {
        _state = State.Off;
        _live = null;
        Hide();
    }
}

/// <summary>A thin red line through the air that always turns its side to the camera.</summary>
internal sealed class Ray3
{
    private const int Steps = 14;
    private readonly GameObject _object;
    private readonly Mesh _mesh;
    private readonly Material _material;
    private readonly Il2CppStructArray<Vector3> _points = new((Steps + 1) * 2);

    internal Ray3()
    {
        _material = Disc.Glowing(3101);
        _mesh = new Mesh { name = "ParanormalBeam" };
        _mesh.MarkDynamic();
        _mesh.vertices = _points;
        var triangles = new Il2CppStructArray<int>(Steps * 6);
        for (int i = 0, t = 0; i < Steps; i++)
        {
            int a = i * 2;
            triangles[t++] = a;
            triangles[t++] = a + 1;
            triangles[t++] = a + 2;
            triangles[t++] = a + 2;
            triangles[t++] = a + 1;
            triangles[t++] = a + 3;
        }
        _mesh.triangles = triangles;
        _object = Disc.Make("ParanormalBeam", _mesh, _material);
    }

    internal void Draw(Vector3 from, Vector3 to, Vector3 eye, float alpha)
    {
        var line = to - from;
        for (int i = 0; i <= Steps; i++)
        {
            // Closer together near the end, which is where the player is.
            float part = 1f - Mathf.Pow(1f - (float)i / Steps, 2f);
            var at = line * part;
            var view = from + at - eye;
            var side = Vector3.Cross(line, view);
            if (side.sqrMagnitude < 0.000001f) side = Vector3.up;
            // About as wide on screen everywhere, or it would fall apart in the distance.
            side = side.normalized * Mathf.Clamp(view.magnitude * 0.0009f, 0.0012f, 0.05f);
            _points[i * 2] = at - side;
            _points[i * 2 + 1] = at + side;
        }
        // Relative to its start, as large numbers are less exact.
        _object.transform.position = from;
        _mesh.vertices = _points;
        _mesh.bounds = new Bounds(line * 0.5f, new Vector3(Mathf.Abs(line.x), Mathf.Abs(line.y), Mathf.Abs(line.z)) + Vector3.one);
        _material.color = new Color(1f, 0.04f, 0.02f, alpha);
    }

    internal void Destroy()
    {
        if (_object) Object.Destroy(_object);
        if (_mesh) Object.Destroy(_mesh);
        if (_material) Object.Destroy(_material);
    }
}

/// <summary>A round spot that is bright in the middle and has no edge. Red, or pale like an eye.</summary>
internal sealed class Disc
{
    private const int Around = 20;
    private readonly GameObject _object;
    private readonly Mesh _mesh;
    private readonly Material _material;

    internal Disc(string name, bool pale = false)
    {
        _material = Glowing(3102);
        var points = new Il2CppStructArray<Vector3>(1 + Around * 3);
        var colors = new Il2CppStructArray<Color>(points.Length);
        points[0] = Vector3.zero;
        colors[0] = pale ? new Color(0.8f, 0.86f, 0.82f, 1f) : new Color(1f, 0.85f, 0.8f, 1f);
        for (int ring = 0; ring < 3; ring++)
        for (int a = 0; a < Around; a++)
        {
            float turn = 2f * Mathf.PI * a / Around, radius = ring == 0 ? 0.18f : ring == 1 ? 0.42f : 1f;
            points[1 + ring * Around + a] = new Vector3(Mathf.Cos(turn), Mathf.Sin(turn), 0f) * radius;
            colors[1 + ring * Around + a] = pale ? new Color(0.8f, 0.86f, 0.82f, ring == 0 ? 1f : ring == 1 ? 0.75f : 0f) : ring == 0 ? new Color(1f, 0.25f, 0.2f, 0.95f) : ring == 1 ? new Color(1f, 0.03f, 0.02f, 0.4f) : new Color(1f, 0f, 0f, 0f);
        }
        var triangles = new Il2CppStructArray<int>(Around * 3 + Around * 12);
        int t = 0;
        for (int a = 0; a < Around; a++)
        {
            int next = (a + 1) % Around;
            triangles[t++] = 0;
            triangles[t++] = 1 + a;
            triangles[t++] = 1 + next;
            for (int ring = 0; ring < 2; ring++)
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
        _mesh = new Mesh { name = name };
        _mesh.vertices = points;
        _mesh.colors = colors;
        _mesh.triangles = triangles;
        _mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 2f);
        _object = Make(name, _mesh, _material);
    }

    internal static Material Glowing(int queue)
    {
        var shader = Shader.Find("Sprites/Default");
        if (!shader) throw new System.InvalidOperationException("Shader Sprites/Default is missing.");
        return new Material(shader) { color = Color.clear, renderQueue = queue };
    }

    internal static GameObject Make(string name, Mesh mesh, Material material)
    {
        var thing = new GameObject(name);
        thing.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = thing.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return thing;
    }

    internal void Draw(Vector3 at, Vector3 facing, float radius, float alpha)
    {
        var place = _object.transform;
        place.position = at;
        if (facing.sqrMagnitude > 0.0001f) place.rotation = Quaternion.LookRotation(facing);
        place.localScale = Vector3.one * radius;
        _material.color = new Color(1f, 1f, 1f, alpha);
    }

    internal void Destroy()
    {
        if (_object) Object.Destroy(_object);
        if (_mesh) Object.Destroy(_mesh);
        if (_material) Object.Destroy(_material);
    }
}

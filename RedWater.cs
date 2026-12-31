using System;
using System.Collections.Generic;
using EFT;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using RenderStackStructure.Core;
using UnityEngine;
using NewWater = RenderStackStructure.WaterStructure.Water;
using WaterLook = RenderStackStructure.WaterStructure.WaterSettings;
using WaterObject = RenderStackStructure.WaterStructure.WaterObject;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>
/// Red water comes up through the floor, first in the hollows, until it stands at the player's shins.
/// It stays around them wherever they go, and drains away again.
/// </summary>
internal sealed class RedWater : Haunt
{
    internal override string Name => "Red water";
    protected override string About => "At high dread, red water comes up through the floor all around you until it reaches your shins, then drains away. Your steps splash in it. Lakes and rivers turn red as well while it lasts. It does nothing to you and does not slow you down.";
    protected override float MinDread => 0.6f;
    protected override float Weight => 0.9f;
    protected override float Cooldown => 720f;
    internal override float Relief => 0.12f;
    internal override bool Running => _state != State.Off;

    private enum State { Off, Rising, Standing, Draining }

    private const float RiseTime = 15f, StandTime = 18f, Hidden = -0.12f;

    private State _state;
    private Flood _flood;
    private Splashes _splashes;
    // Two at a time, from different sides.
    private readonly (AudioSource Source, Vector3 From, float Loud)[] _laps = new (AudioSource, Vector3, float)[2];
    private float _nextLap, _since, _level, _start, _drainTime, _nextSound;

    protected override bool TryStart(float power)
    {
        if (Raid.InFight)
        {
            Detail = "Not during a fight. Wait until 20 seconds after the last shot near you.";
            return false;
        }
        if (!Physics.Raycast(Raid.Feet + Vector3.up, Vector3.down, 1.6f, Raid.Solid, QueryTriggerInteraction.Ignore))
        {
            Detail = "You are not standing on a floor.";
            return false;
        }
        _flood = new Flood();
        Plugin.Logger.LogInfo("Red water: " + _flood.Look);
        _splashes = new Splashes();
        _level = _start = Hidden;
        _nextLap = 0f;
        _nextSound = Raid.Clock + 9f;
        Enter(State.Rising);
        Detail = $"It is at your shins in {RiseTime:0} seconds. Look at the floor.";
        return true;
    }

    private void Enter(State state)
    {
        _state = state;
        _since = Raid.Clock;
    }

    protected override void Run()
    {
        if (_state != State.Draining)
        {
            if (Raid.Attacked) Drain(1.5f, "someone shot near you or you were hurt");
            else if (Raid.Leaving) Drain(2f, "you are at an extract");
        }
        float time = Raid.Clock - _since, depth = Plugin.WaterDepth.Value;
        switch (_state)
        {
            case State.Rising:
                // Nothing rises before there is something to rise.
                if (!_flood.Ready) _since = Raid.Clock;
                _level = Mathf.Lerp(Hidden, depth, Mathf.SmoothStep(0f, 1f, time / RiseTime));
                if (time < RiseTime) break;
                Plugin.Logger.LogInfo($"Red water: at your shins. {_flood.Work}, {_splashes.Count} steps splashed.");
                Enter(State.Standing);
                break;

            case State.Standing:
                _level = depth + 0.012f * Mathf.Sin(time * 0.9f);
                if (time < StandTime) break;
                Director.Scare(0.03f);
                Drain(6f, "its time is up");
                break;

            case State.Draining:
                _level = Mathf.Lerp(_start, Hidden, Mathf.SmoothStep(0f, 1f, time / _drainTime));
                if (time < _drainTime) break;
                Reset();
                return;
        }

        if (_state != State.Draining && Raid.Clock >= _nextSound)
        {
            Audio.Play(Random.value < 0.6f ? "drip" : "whisper", Raid.Head + Raid.Behind(80f) * Random.Range(2f, 5f), 0.4f, 2f, 20f, 0.75f);
            _nextSound = Raid.Clock + Random.Range(3f, 7f);
        }
        Lap(time);
        float red = _state == State.Draining ? Mathf.Clamp01((_drainTime - time) / Mathf.Min(1f, _drainTime)) : _state == State.Standing ? 1f : Mathf.Clamp01(time / 4f);
        _flood.Draw(_level, red);
        _splashes.Tick(_flood.Depth);
    }

    /// <summary>Water against the walls and around the legs.</summary>
    private void Lap(float time)
    {
        if (_state == State.Draining && time > _drainTime - 1.2f)
        {
            Hush();
            return;
        }
        float share = _state == State.Standing ? 0.6f : 1f;
        for (int i = 0; i < _laps.Length; i++)
        {
            var (source, from, loud) = _laps[i];
            if (source)
            {
                source.transform.position = Raid.Feet + from;
                source.volume = Mathf.MoveTowards(source.volume, loud * share, loud * Raid.Dt * 0.6f);
            }
            else if (_flood.Ready && _state != State.Draining && Raid.Clock >= _nextLap)
            {
                from = Raid.Direction(Random.Range(0f, 180f) + 180f * i) * Random.Range(1.2f, 3f) + Vector3.up * 0.2f;
                source = Audio.Source("lap", Raid.Feet + from, 0.7f, 2f, 20f, Random.Range(0.8f, 1f), 3.5f);
                _laps[i] = (source, from, source ? source.volume : 0f);
                // It comes in softly.
                if (source) source.volume = 0f;
                _nextLap = Raid.Clock + 1.5f;
            }
        }
    }

    private void Hush()
    {
        for (int i = 0; i < _laps.Length; i++)
        {
            Audio.FadeOut(_laps[i].Source);
            _laps[i] = default;
        }
    }

    private void Drain(float seconds, string why)
    {
        Plugin.Logger.LogInfo($"Red water: drains, {why}. {_flood.Work}, {_splashes.Count} steps splashed.");
        _start = _level;
        _drainTime = seconds;
        Enter(State.Draining);
    }

    protected override void Reset()
    {
        _state = State.Off;
        Hush();
        _flood?.Destroy();
        _flood = null;
        _splashes?.End();
        _splashes = null;
    }
}

/// <summary>
/// A sheet of water that follows the floor around the player, over stairs and slopes as well. Its rim lies below the
/// floor, so no edge of it is ever seen. Drawn with the game's own water where the map has that, or else a plain red one.
/// </summary>
internal sealed class Flood
{
    /// <summary>Metres, and one corner of the sheet in each.</summary>
    private const int Reach = 22, Side = 2 * Reach + 1;
    private const int RaysEachFrame = 260;

    /// <summary>How high the floor is in each square metre.</summary>
    private readonly Dictionary<(int X, int Z), float> _floor = new();
    private readonly Queue<(int X, int Z)> _next = new();
    private readonly HashSet<(int X, int Z)> _seen = new();
    private readonly float[] _smooth = new float[Side * Side];
    private readonly Il2CppStructArray<Vector3> _points = new(Side * Side);
    private readonly Il2CppStructArray<Color> _colors = new(Side * Side);
    private readonly GameObject _object;
    private readonly Mesh _mesh;
    /// <summary>
    /// The body of the water: solid, red and lit by the map's lamps. The game's own water on top of it is nearly clear
    /// when it is this shallow, and gives it its ripples and reflections.
    /// </summary>
    private readonly GameObject _body;
    private readonly Material _red;
    /// <summary>Only if nothing better is there. It has no light of its own to go by.</summary>
    private readonly Material _plain;
    /// <summary>How far the solid part lies below the surface.</summary>
    private const float Clear = 0.07f;
    private readonly NewWater _water;
    private readonly WaterLook _look;
    private readonly Color[] _wasColors;
    private readonly float[] _wasNumbers;

    private (int X, int Z) _middle, _wanted;
    private bool _filling;
    private int _rays, _sheets;
    /// <summary>The whole sheet is this much lower, right after the player came to another storey.</summary>
    private float _behind;
    private float _lower;
    private Vector3 _restarted;

    internal bool Ready { get; private set; }
    /// <summary>Of the water where the player stands.</summary>
    internal float Depth { get; private set; }
    /// <summary>For the log.</summary>
    internal string Look { get; }
    internal string Work => $"{_rays} rays, {_sheets} sheets, {Depth:0.00} m deep";

    internal Flood()
    {
        string look = "";
        if (Plugin.GameWater.Value)
        {
            var features = RenderStackInstance.Instance?._features?._features;
            for (int i = 0; features != null && i < features.Count && _water == null; i++) _water = features[i]?.TryCast<NewWater>();
            _look = _water?.WaterSettings;
            if (_look == null) _water = null;
        }

        _mesh = new Mesh { name = "ParanormalWater" };
        _mesh.MarkDynamic();
        _object = new GameObject("ParanormalWater");
        // It registers itself once it is active, and needs the rest by then.
        _object.SetActive(false);
        // Out of sight until the floor is known.
        _object.transform.position = Vector3.down * 2000f;
        try
        {
            Shape();
            _object.AddComponent<MeshFilter>().sharedMesh = _mesh;
            var renderer = _object.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            if (_water != null)
            {
                int before = _water.Objects.Count;
                if (before > 0 && _water.Objects[0] is { } other && other && other.Mesh)
                    look = $", the map's first has layer {other.gameObject.layer}, colors {other.Mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Color)}, uv {other.Mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord0)}, tangents {other.Mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Tangent)}";
                // The water is drawn by the game's own water painter, not by this.
                renderer.sharedMaterials = new Il2CppReferenceArray<Material>(0);
                renderer.forceRenderingOff = true;
                var own = _object.AddComponent<WaterObject>();
                _wasColors = new[] { _look._depthColorDeep, _look._depthColorShallow, _look._diffuseColor, _look._reflectionColor, _look._foamColor };
                _wasNumbers = new[] { _look._depthFade, _look._depthColorFade, _look._edgeFadeDepth };
                _object.SetActive(true);
                if (_water.Objects.Count <= before)
                {
                    // Not taken, so nobody would draw it.
                    Object.Destroy(own);
                    _water = null;
                    _wasNumbers = null;
                    renderer.forceRenderingOff = false;
                }
                else Look = $"the game's own water, {before} on the map, {_water.Objects.Count} with this{look}. Deep {_wasColors[0]}, shallow {_wasColors[1]}, diffuse {_wasColors[2]}, reflection {_wasColors[3]}, foam {_wasColors[4]}, fade {_look._depthFade:0.###}, color fade {_look._depthColorFade:0.###}, edge {_look._edgeFadeDepth:0.###}, border {_look._borderFade:0.###} from {_look._borderFadeDistStart:0.#} over {_look._borderFadeDistRange:0.#}, refraction {_look._depthRefractions:0.###}.";
            }
            string lit = null;
            // The game's stains and dirt are painted onto whatever is there and marked as scenery. Its own shaders can be
            // marked as a person instead. The last one cannot, so stains show on it.
            foreach (string name in new[] { "p0/Bumped Specular", "p0/Reflective/Bumped Specular", "p0/Reflective/Bumped Specular SMap", "p0/Reflective/Specular", "Legacy Shaders/Diffuse" })
            {
                var shader = Shader.Find(name);
                if (!shader || !shader.isSupported) continue;
                var made = new Material(shader) { color = new Color(0.55f, 0.02f, 0.02f, 1f) };
                bool clean = made.HasProperty("_StencilType");
                if (!clean && !name.StartsWith("Legacy"))
                {
                    Object.Destroy(made);
                    continue;
                }
                if (clean) made.SetFloat("_StencilType", 1f);
                lit = name + (clean ? ", without stains" : ", with stains");
                _red = made;
                _body = new GameObject("ParanormalWaterBody");
                _body.transform.position = _object.transform.position;
                _body.AddComponent<MeshFilter>().sharedMesh = _mesh;
                var solid = _body.AddComponent<MeshRenderer>();
                solid.sharedMaterial = _red;
                solid.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                break;
            }
            if (_water == null)
            {
                if (_body) _object.SetActive(false);
                else
                {
                    _plain = Disc.Glowing(2985);
                    renderer.sharedMaterial = _plain;
                    _object.SetActive(true);
                }
                Look = "a plain one, " + (!Plugin.GameWater.Value ? "as set." : _look == null ? "as this map has no water of the game's own kind." : "as the game did not take its own kind.");
            }
            Look += $" Its body: {lit ?? "missing"}.";
            Restart();
        }
        catch
        {
            Destroy();
            throw;
        }
    }

    /// <summary>What never changes: which corners belong together, and that it faces up.</summary>
    private void Shape()
    {
        var up = new Il2CppStructArray<Vector3>(Side * Side);
        var along = new Il2CppStructArray<Vector4>(Side * Side);
        var flat = new Il2CppStructArray<Vector2>(Side * Side);
        for (int z = 0; z < Side; z++)
        for (int x = 0; x < Side; x++)
        {
            int i = z * Side + x;
            _points[i] = new Vector3(x - Reach, 0f, z - Reach);
            up[i] = Vector3.up;
            along[i] = new Vector4(1f, 0f, 0f, -1f);
            flat[i] = new Vector2(x, z) / (Side - 1f);
            _colors[i] = Color.white;
        }
        var triangles = new Il2CppStructArray<int>((Side - 1) * (Side - 1) * 6);
        int t = 0;
        for (int z = 0; z < Side - 1; z++)
        for (int x = 0; x < Side - 1; x++)
        {
            int i = z * Side + x;
            triangles[t++] = i;
            triangles[t++] = i + Side;
            triangles[t++] = i + 1;
            triangles[t++] = i + 1;
            triangles[t++] = i + Side;
            triangles[t++] = i + Side + 1;
        }
        _mesh.vertices = _points;
        _mesh.normals = up;
        _mesh.tangents = along;
        _mesh.uv = flat;
        _mesh.colors = _colors;
        _mesh.triangles = triangles;
        _mesh.bounds = new Bounds(Vector3.zero, new Vector3(Side, 40f, Side));
    }

    private static (int X, int Z) Cell(Vector3 at) => (Mathf.RoundToInt(at.x), Mathf.RoundToInt(at.z));

    /// <summary>Begins anew at the player's own floor.</summary>
    private void Restart()
    {
        _floor.Clear();
        _restarted = Raid.Feet;
        _behind = Ready ? 0.5f : 0f;
        float floor = Physics.Raycast(Raid.Feet + Vector3.up, Vector3.down, out var under, 1.6f, Raid.Solid, QueryTriggerInteraction.Ignore) ? under.point.y : Raid.Feet.y;
        _floor[Cell(Raid.Feet)] = floor;
        Fill();
    }

    private void Fill()
    {
        _wanted = Cell(Raid.Feet);
        _filling = true;
        _next.Clear();
        _seen.Clear();
        if (!_floor.ContainsKey(_wanted)) _floor[_wanted] = Raid.Feet.y;
        _next.Enqueue(_wanted);
        _seen.Add(_wanted);
    }

    /// <summary>
    /// From each square to those beside it, always measured from a little above the last floor. That way it gets
    /// up and down stairs and through doors, but not onto the roof.
    /// </summary>
    private void Spread()
    {
        int rays = 0;
        while (_next.Count > 0 && rays < RaysEachFrame)
        {
            var cell = _next.Dequeue();
            float floor = _floor[cell];
            for (int side = 0; side < 4; side++)
            {
                (int X, int Z) beside = (cell.X + (side == 0 ? 1 : side == 1 ? -1 : 0), cell.Z + (side == 2 ? 1 : side == 3 ? -1 : 0));
                if (Mathf.Abs(beside.X - _wanted.X) > Reach || Mathf.Abs(beside.Z - _wanted.Z) > Reach || !_seen.Add(beside)) continue;
                if (!_floor.ContainsKey(beside))
                {
                    rays++;
                    bool hit = Physics.Raycast(new Vector3(beside.X, floor + 1.3f, beside.Z), Vector3.down, out var ground, 3f, Raid.Solid, QueryTriggerInteraction.Ignore);
                    _floor[beside] = hit ? ground.point.y : floor;
                }
                _next.Enqueue(beside);
            }
        }
        _rays += rays;
        if (_next.Count == 0) Lay();
    }

    /// <summary>The floor without what stands on it, such as tables and boxes, and without its small bumps.</summary>
    private void Lay()
    {
        _filling = false;
        _middle = _wanted;
        var middling = new float[Side * Side];
        Span<float> near = stackalloc float[25];
        for (int z = 0; z < Side; z++)
        for (int x = 0; x < Side; x++)
        {
            int count = 0;
            for (int dz = -2; dz <= 2; dz++)
            for (int dx = -2; dx <= 2; dx++)
                if (x + dx is >= 0 and < Side && z + dz is >= 0 and < Side) near[count++] = _floor[(_middle.X - Reach + x + dx, _middle.Z - Reach + z + dz)];
            var some = near[..count];
            some.Sort();
            middling[z * Side + x] = some[count / 2];
        }
        for (int z = 0; z < Side; z++)
        for (int x = 0; x < Side; x++)
        {
            float sum = 0f;
            int count = 0;
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
                if (x + dx is >= 0 and < Side && z + dz is >= 0 and < Side)
                {
                    sum += middling[(z + dz) * Side + x + dx];
                    count++;
                }
            int i = z * Side + x;
            _smooth[i] = sum / count;
            // Down under the floor towards the rim.
            float out_ = new Vector2(x - Reach, z - Reach).magnitude / Reach;
            _points[i] = new Vector3(x - Reach, _smooth[i] - 1.5f * Mathf.SmoothStep(0f, 1f, (out_ - 0.8f) / 0.2f), z - Reach);
        }
        _mesh.vertices = _points;
        _mesh.bounds = new Bounds(new Vector3(0f, _smooth[Reach * Side + Reach], 0f), new Vector3(Side, 60f, Side));
        _sheets++;
        Ready = true;
    }

    /// <summary>The smoothed floor where the player is.</summary>
    private float Under(Vector3 at)
    {
        float x = Mathf.Clamp(at.x - _middle.X + Reach, 0f, Side - 1.001f), z = Mathf.Clamp(at.z - _middle.Z + Reach, 0f, Side - 1.001f);
        int left = (int)x, back = (int)z, i = back * Side + left;
        return Mathf.Lerp(Mathf.Lerp(_smooth[i], _smooth[i + 1], x - left), Mathf.Lerp(_smooth[i + Side], _smooth[i + Side + 1], x - left), z - back);
    }

    /// <summary>The water so high above the floor, and so red.</summary>
    internal void Draw(float level, float red)
    {
        if (!_object) throw new InvalidOperationException("The water is gone.");
        if (_filling) Spread();
        if (!Ready) return;

        var here = Cell(Raid.Feet);
        float under = Under(Raid.Feet);
        if (!_filling)
        {
            // Another storey, not just a table or a jump. Once for each place, as they may stand on something high.
            if (Mathf.Abs(under - Raid.Feet.y) > 1.7f && (Raid.Feet - _restarted).sqrMagnitude > 4f) Restart();
            else if (Mathf.Abs(here.X - _middle.X) > 5 || Mathf.Abs(here.Z - _middle.Z) > 5) Fill();
        }
        _behind = Mathf.MoveTowards(_behind, 0f, Raid.Dt * 0.16f);
        // Never over the eyes of someone lying down.
        float most = Raid.Camera.transform.position.y - 0.16f - under;
        // Nor much deeper than meant for someone in a pit that the sheet runs straight across.
        most = Mathf.Min(most, Raid.Feet.y + level + 0.12f - under);
        _lower = Mathf.MoveTowards(_lower, Mathf.Max(0f, level - most), Raid.Dt * 1.5f);
        float height = level - _behind - _lower;
        Depth = under + height - Raid.Feet.y;
        _object.transform.position = new Vector3(_middle.X, height, _middle.Z);
        if (_body) _body.transform.position = new Vector3(_middle.X, height - (_water != null ? Clear : 0f), _middle.Z);
        if (_water != null) Tint(red);
        else if (_plain) Plain(red);
    }

    private void Tint(float red)
    {
        _look._depthColorDeep = Color.Lerp(_wasColors[0], new Color(0.09f, 0.001f, 0.001f, _wasColors[0].a), red);
        _look._depthColorShallow = Color.Lerp(_wasColors[1], new Color(0.24f, 0.004f, 0.003f, _wasColors[1].a), red);
        _look._diffuseColor = Color.Lerp(_wasColors[2], new Color(0.3f, 0.004f, 0.003f, _wasColors[2].a), red);
        _look._reflectionColor = Color.Lerp(_wasColors[3], _wasColors[3] * new Color(1f, 0.28f, 0.25f, 1f), red);
        _look._foamColor = Color.Lerp(_wasColors[4], new Color(0.35f, 0.03f, 0.03f, _wasColors[4].a), red);
        float thick = Mathf.Lerp(1f, Plugin.WaterThickness.Value, red);
        _look._depthFade = _wasNumbers[0] * thick;
        _look._depthColorFade = _wasNumbers[1] * thick;
        _look._edgeFadeDepth = Mathf.Lerp(_wasNumbers[2], Mathf.Min(_wasNumbers[2], 0.06f), red);
        // It is only drawn anew if told so.
        _water.MarkObjectDirty();
    }

    /// <summary>Dark red with a slow sheen. It has no light of its own to go by, so it goes by the time of day.</summary>
    private void Plain(float red)
    {
        float light = Raid.Night ? 0.3f : Raid.Indoors ? 0.55f : 1f, time = Raid.Clock;
        var eye = Raid.Camera.transform.position;
        for (int z = 0; z < Side; z++)
        for (int x = 0; x < Side; x++)
        {
            int i = z * Side + x;
            float wx = _middle.X + x - Reach, wz = _middle.Z + z - Reach;
            float wave = Mathf.Sin(wx * 0.9f + time * 0.8f) * Mathf.Cos(wz * 1.1f - time * 0.6f) + 0.5f * Mathf.Sin(wx * 2.3f - wz * 1.7f + time * 1.3f);
            // Lighter where it is seen from the side.
            float away = Mathf.Sqrt((wx - eye.x) * (wx - eye.x) + (wz - eye.z) * (wz - eye.z));
            float shine = 0.05f + 0.05f * Mathf.Clamp01(away / 12f) + 0.018f * wave;
            _colors[i] = new Color(shine * light, shine * light * 0.05f, shine * light * 0.045f, 0.93f);
        }
        _mesh.colors = _colors;
        _plain.color = new Color(1f, 1f, 1f, Mathf.Clamp01(red * 3f));
    }

    internal void Destroy()
    {
        if (_look != null && _wasNumbers != null)
        {
            _look._depthColorDeep = _wasColors[0];
            _look._depthColorShallow = _wasColors[1];
            _look._diffuseColor = _wasColors[2];
            _look._reflectionColor = _wasColors[3];
            _look._foamColor = _wasColors[4];
            _look._depthFade = _wasNumbers[0];
            _look._depthColorFade = _wasNumbers[1];
            _look._edgeFadeDepth = _wasNumbers[2];
        }
        if (_object)
        {
            // It takes itself off the game's list with this.
            _object.SetActive(false);
            Object.Destroy(_object);
        }
        if (_body) Object.Destroy(_body);
        if (_red) Object.Destroy(_red);
        if (_mesh) Object.Destroy(_mesh);
        if (_plain) Object.Destroy(_plain);
    }
}

/// <summary>The game's own puddle steps on top of the player's, or else the mod's own wet ones.</summary>
internal sealed class Splashes
{
    private readonly SoundBank _bank;
    private Vector3 _at;
    private float _walked, _speed;
    private int _own;
    private string _why = "";
    private bool _failed;

    private int _count;
    /// <summary>For the log.</summary>
    internal string Count => $"{_count}{(_own > 0 ? $" ({_own} with the mod's own sound, {_why})" : "")}";

    internal Splashes()
    {
        _at = Raid.Feet;
        try
        {
            var all = Raid.Player._soundBySurface;
            foreach (var kind in new[] { BaseBallistic.ESurfaceSound.Puddle, BaseBallistic.ESurfaceSound.Swamp })
            {
                if (all == null || !all.ContainsKey(kind)) continue;
                _bank = all[kind]?.RunSoundBank;
                if (!_bank) continue;
                _bank.LoadAudioData();
                break;
            }
        }
        catch (Exception e) { Fail(e); }
    }

    internal void Tick(float depth)
    {
        var moved = Raid.Feet - _at;
        _at = Raid.Feet;
        moved.y = 0f;
        // Not when something puts the player elsewhere.
        if (moved.magnitude > 1f || Raid.Dt <= 0f) return;
        _speed = Mathf.Lerp(_speed, moved.magnitude / Raid.Dt, 1f - Mathf.Exp(-8f * Raid.Dt));
        if (_speed < 0.25f || depth < 0.04f)
        {
            // The first step comes soon.
            _walked = 0.5f;
            return;
        }
        _walked += moved.magnitude;
        if (_walked < Mathf.Lerp(0.6f, 1.25f, _speed / 5f)) return;
        _walked = 0f;
        _count++;
        float loud = Mathf.Lerp(0.2f, 0.75f, _speed / 4.5f) * Mathf.Lerp(0.5f, 1f, depth / 0.25f);
        var from = Raid.Feet + Vector3.up * 0.1f;
        var clip = Clip();
        if (clip) Audio.Play(clip, from, loud, 2f, 20f, Mathf.Lerp(1f, 0.88f, depth / 0.3f));
        else
        {
            _own++;
            Audio.Play("splat", from, loud * 0.45f, 2f, 20f, 1.25f, 1.5f);
        }
    }

    private AudioClip Clip()
    {
        if (_failed || !_bank)
        {
            _why = "the game has none";
            return null;
        }
        try
        {
            var clip = _bank.PickSingleClip(Raid.Indoors ? Mathf.Min(1, _bank.Environments.Length - 1) : 0);
            // The bank does not always find its own.
            for (int kind = 0; !clip && kind < _bank.Environments.Length; kind++)
            {
                var ranges = _bank.Environments[kind]?.Clips;
                for (int range = 0; ranges != null && !clip && range < ranges.Length; range++)
                {
                    var clips = ranges[range]?.Clips;
                    if (clips != null && clips.Length > 0) clip = clips[Random.Range(0, clips.Length)];
                }
            }
            if (!clip)
            {
                _why = "the game gave none";
                return null;
            }
            var state = clip.loadState;
            if (state == AudioDataLoadState.Loaded) return clip;
            // Ready for the next step, then.
            _why = $"the game's were {state}";
            if (state == AudioDataLoadState.Unloaded) clip.LoadAudioData();
        }
        catch (Exception e) { Fail(e); }
        return null;
    }

    // Not worth ending the water for.
    private void Fail(Exception e)
    {
        _failed = true;
        Plugin.Logger.LogWarning("Red water: the game's own splashes do not work: " + e);
    }

    internal void End()
    {
        try
        {
            if (_bank) _bank.UnloadAudioData();
        }
        catch (Exception e) { Fail(e); }
    }
}

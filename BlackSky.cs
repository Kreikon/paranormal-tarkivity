using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using EFT.Weather;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using RenderStackStructure.Core;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using NewAmbient = RenderStackStructure.AmbientLightStructure.AmbientLight;
using NewHighlight = RenderStackStructure.AmbientHighlightStructure.AmbientHighlight;
using NewSky = RenderStackStructure.PbrSkyStructure.PbrSky;
using NewWater = RenderStackStructure.WaterStructure.Water;
using WaterLook = RenderStackStructure.WaterStructure.WaterSettings;
using StillSky = RenderStackStructure.StaticSkyStructure.StaticSky;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>
/// Blackness spreads across the sky like ink until nothing of it is left, and the daylight goes with it.
/// </summary>
internal sealed class BlackSky : Haunt
{
    internal override string Name => "Black sky";
    protected override string About => "Outdoors at high dread, blackness spreads across the sky until it is pitch black, and the sunlight or moonlight goes with it. Lamps and flashlights still work. The sky comes back after about half a minute, or at once if someone shoots near you, you are hurt or someone comes near.";
    protected override float MinDread => 0.7f;
    protected override float Weight => 0.9f;
    protected override float Cooldown => 900f;
    internal override float Relief => 0.15f;
    internal override bool Running => _state != State.Off;

    private enum State { Off, Spreading, Black, Leaving }

    private const float SpreadTime = 12f;

    private State _state;
    private Dome _dome;
    private Daylight _light;
    private float _amount, _reached, _leaveTime, _until, _nextSound;
    private bool _screamed;

    protected override bool TryStart(float power)
    {
        if (Raid.InFight)
        {
            Detail = "Not during a fight. Wait until 20 seconds after the last shot near you.";
            return false;
        }
        if (Raid.Indoors)
        {
            Detail = "You have to be outdoors.";
            return false;
        }
        string map = Raid.World.LocationId?.ToLowerInvariant() ?? "";
        if (map.StartsWith("factory") || map.StartsWith("lab"))
        {
            Detail = "No sky can be seen on this map. Try an outdoor map, such as Customs or Woods.";
            return false;
        }
        // Whoever is out there is not blind.
        if (Raid.NearestBot < 35f)
        {
            Detail = $"Someone is only {Raid.NearestBot:0} m away.";
            return false;
        }
        _light = Daylight.Find(out string found);
        Plugin.Logger.LogInfo("Black sky: " + found);
        if (_light == null)
        {
            Detail = "This map has no sky. Try an outdoor map, such as Customs or Woods.";
            return false;
        }
        _dome = new Dome();
        _amount = 0f;
        _screamed = false;
        _state = State.Spreading;
        _until = Raid.Clock + SpreadTime + Random.Range(25f, 40f);
        Audio.Play("gone", Raid.Head + Vector3.up * 12f, 0.7f, 6f, 60f, 0.45f);
        Detail = $"It is black within {SpreadTime:0} seconds. Look up.";
        Follow();
        return true;
    }

    protected override void Run()
    {
        if (_light.Error != null) throw new InvalidOperationException("The light cannot be changed.", _light.Error);
        if (!_dome.Alive)
        {
            Reset();
            return;
        }
        if (_state != State.Leaving)
        {
            if (Raid.Attacked) Leave(1f, "someone shot near you or you were hurt");
            else if (Raid.NearestBot < 15f) Leave(2f, "someone is near");
            else if (Raid.Leaving) Leave(2f, "you are at an extract");
            else if (Raid.Clock > _until) Leave(8f, "its time is up");
        }
        switch (_state)
        {
            case State.Spreading:
                _amount = Mathf.Min(1f, _amount + Raid.Dt / SpreadTime);
                if (_amount < 1f) break;
                _state = State.Black;
                _nextSound = Raid.Clock + 4f;
                Plugin.Logger.LogInfo($"Black sky: it is pitch black, {_light.Work}.");
                break;
            case State.Black when Raid.Clock >= _nextSound:
                // First something far away, then something close.
                if (!_screamed) Audio.Play("scream", Raid.Head + Raid.Direction(Random.Range(90f, 270f)) * 45f, 0.8f, 12f, 120f, 0.7f);
                else Audio.Play(Random.value < 0.5f ? "whisper" : "breath", Raid.Head + Raid.Behind(70f) * Random.Range(2.5f, 5f), 0.5f, 2f, 25f, 0.8f);
                _screamed = true;
                _nextSound = Raid.Clock + Random.Range(6f, 11f);
                break;
            case State.Leaving:
                _amount -= Raid.Dt / _leaveTime * _reached;
                if (_amount > 0f) break;
                Reset();
                return;
        }
        Follow();
    }

    private void Leave(float seconds, string why)
    {
        _state = State.Leaving;
        _leaveTime = seconds;
        _reached = Mathf.Max(_amount, 0.001f);
        Plugin.Logger.LogInfo($"Black sky: it comes back, {why}.");
    }

    private void Follow()
    {
        float shown = Mathf.SmoothStep(0f, 1f, _amount);
        if (_state == State.Leaving) _dome.Place(_reached, Mathf.Clamp01(_amount / _reached));
        else _dome.Place(_amount, 1f);
        _light.Dark = shown;
    }

    protected override void Reset()
    {
        _state = State.Off;
        _light?.End();
        _light = null;
        _dome?.Destroy();
        _dome = null;
    }
}

/// <summary>A black shell behind everything but the sky.</summary>
internal sealed class Dome
{
    private const int Around = 48, Rows = 32;
    /// <summary>How soft the edge of the blackness is.</summary>
    private const float Soft = 0.22f;

    private readonly GameObject _object;
    private readonly Mesh _mesh;
    private readonly Material _material;
    /// <summary>When the blackness reaches each point, 0 to 1.</summary>
    private readonly float[] _when;
    private readonly Il2CppStructArray<Color32> _colors;
    private float _spread = -1f;

    internal Dome()
    {
        var shader = Shader.Find("Sprites/Default");
        if (!shader) throw new InvalidOperationException("Shader Sprites/Default is missing.");
        // After the sky, the clouds and the haze, but before glass, smoke and water.
        _material = new Material(shader) { color = Color.white, renderQueue = 2600 };

        int ring = Around + 1, count = ring * (Rows + 1);
        var points = new Il2CppStructArray<Vector3>(count);
        var triangles = new Il2CppStructArray<int>(Around * Rows * 6);
        _when = new float[count];
        _colors = new Il2CppStructArray<Color32>(count);
        // It starts high up in front of the player, where they can see it.
        var origin = (Raid.Direction(Random.Range(-35f, 35f)) + Vector3.up * 0.7f).normalized;
        float seed = Random.Range(0f, 50f);
        for (int r = 0; r <= Rows; r++)
        for (int a = 0; a <= Around; a++)
        {
            float tilt = Mathf.PI * r / Rows, turn = 2f * Mathf.PI * (a % Around) / Around;
            var way = new Vector3(Mathf.Sin(tilt) * Mathf.Cos(turn), Mathf.Cos(tilt), Mathf.Sin(tilt) * Mathf.Sin(turn));
            int i = r * ring + a;
            points[i] = way;
            // Uneven, so that it runs out in fingers.
            float uneven = 0.09f * Mathf.Sin(way.x * 7f + seed) * Mathf.Cos(way.z * 6f + seed) + 0.05f * Mathf.Sin(way.y * 13f + way.x * 11f + seed);
            _when[i] = Mathf.Clamp01(Vector3.Angle(way, origin) / 180f + uneven);
        }
        int t = 0;
        for (int r = 0; r < Rows; r++)
        for (int a = 0; a < Around; a++)
        {
            int i = r * ring + a;
            triangles[t++] = i;
            triangles[t++] = i + ring;
            triangles[t++] = i + 1;
            triangles[t++] = i + 1;
            triangles[t++] = i + ring;
            triangles[t++] = i + ring + 1;
        }
        _mesh = new Mesh { name = "ParanormalSky" };
        _mesh.vertices = points;
        _mesh.triangles = triangles;
        _mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 2f);

        _object = new GameObject("ParanormalSky");
        _object.AddComponent<MeshFilter>().sharedMesh = _mesh;
        var renderer = _object.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = _material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
    }

    internal bool Alive => _object;

    /// <summary>So much of the sky is covered, and so densely.</summary>
    internal void Place(float spread, float dense)
    {
        _object.transform.position = Raid.Camera.transform.position;
        _object.transform.localScale = Vector3.one * (Raid.Camera.farClipPlane * 0.93f);
        _material.color = new Color(1f, 1f, 1f, dense);
        if (spread == _spread) return;
        _spread = spread;
        float reach = spread * (1f + Soft);
        for (int i = 0; i < _when.Length; i++) _colors[i] = new Color32(0, 0, 0, (byte)(255f * Mathf.SmoothStep(0f, 1f, (reach - _when[i]) / Soft)));
        _mesh.colors32 = _colors;
    }

    internal void Destroy()
    {
        if (_object) Object.Destroy(_object);
        if (_mesh) Object.Destroy(_mesh);
        if (_material) Object.Destroy(_material);
    }
}

/// <summary>
/// Everything that lights the world from the sky. It is turned down just before each frame is drawn and put back
/// before the next, so the game's own weather and time of day carry on as if nothing happened.
/// </summary>
internal sealed class Daylight
{
    private static Daylight _now;
    private static bool _listening;

    private readonly List<Light> _lights = new();
    private readonly List<(Light Light, float Intensity)> _dimmed = new();
    private TOD_Sky _sky;
    private TODSkySimple _simple;
    private WeatherControllerMono _weather;
    private Color[] _skyColors;
    private Color _ambient, _above, _around, _below, _fog;
    private float _strength, _reflection;
    private AmbientLight _reflecting;
    private bool _applied;

    // Newer maps draw their sky with these instead.
    private NewSky _newSky;
    private StillSky _stillSky;
    private NewAmbient _newAmbient;
    private NewHighlight _newHighlight;
    private SphericalHarmonicsL2 _newAll, _newBright;
    private float _newReflection;
    /// <summary>Lakes and rivers have a picture of a bright sky of their own to reflect.</summary>
    private WaterLook _water;
    private Color[] _waterColors;
    private float _waterFresnel, _waterDry, _waterWet;
    private int _frames, _undone;
    private float _sunBefore, _sunAfter;

    /// <summary>0 = as it is, 1 = as dark as it gets.</summary>
    internal float Dark;
    internal Exception Error { get; private set; }

    internal static Daylight Find(out string found)
    {
        var light = new Daylight
        {
            _sky = Object.FindFirstObjectByType(Il2CppType.Of<TOD_Sky>())?.TryCast<TOD_Sky>(),
            _simple = Object.FindFirstObjectByType(Il2CppType.Of<TODSkySimple>())?.TryCast<TODSkySimple>(),
            _weather = Object.FindFirstObjectByType(Il2CppType.Of<WeatherControllerMono>())?.TryCast<WeatherControllerMono>(),
        };
        foreach (var each in Object.FindObjectsByType(Il2CppType.Of<Light>(), FindObjectsInactive.Exclude))
            if (each.TryCast<Light>() is { } lamp && lamp.type == LightType.Directional) light._lights.Add(lamp);
        // A stack that is being taken down has none of these.
        var features = RenderStackInstance.Instance?._features?._features;
        for (int i = 0; features != null && i < features.Count; i++)
        {
            var feature = features[i];
            if (feature == null) continue;
            light._newSky ??= feature.TryCast<NewSky>();
            light._stillSky ??= feature.TryCast<StillSky>();
            light._newAmbient ??= feature.TryCast<NewAmbient>();
            light._newHighlight ??= feature.TryCast<NewHighlight>();
            light._water ??= feature.TryCast<NewWater>()?.WaterSettings;
        }
        string Has(object it) => it != null ? "found" : "missing";
        found = $"new sky {Has(light._newSky)}, still sky {Has(light._stillSky)}, its ambient light {Has(light._newAmbient)} and highlight {Has(light._newHighlight)}, water {Has(light._water)}, {features?.Count ?? 0} features. Old sky {(light._sky ? "found" : "missing")}, simple sky {(light._simple ? "found" : "missing")}, weather {(light._weather ? "found" : "missing")}, {light._lights.Count} suns or moons, view {Raid.Camera.farClipPlane:0} m.";
        if (!light._sky && !light._simple && !light._weather && light._newSky == null && light._stillSky == null) return null;
        if (!_listening)
        {
            Application.onBeforeRender += new Action(BeforeDrawing);
            _listening = true;
        }
        return _now = light;
    }

    private static void BeforeDrawing()
    {
        var now = _now;
        if (now == null || now._applied || now.Error != null || now.Dark <= 0f) return;
        try { now.Apply(); }
        catch (Exception e)
        {
            now.Error = e;
            PutBack();
        }
    }

    /// <summary>First thing in every frame.</summary>
    internal static void PutBack()
    {
        var now = _now;
        if (now == null || !now._applied) return;
        now._applied = false;
        try { now.Undo(); }
        catch (Exception e) { now.Error ??= e; }
    }

    private void Apply()
    {
        // The light that is left. Of the sky itself and the haze, nothing is.
        float left = Mathf.Lerp(1f, Plugin.SkyLight.Value, Dark), glow = 1f - Dark;

        _dimmed.Clear();
        foreach (var light in _lights)
            if (light) _dimmed.Add((light, light.intensity));
        _ambient = RenderSettings.ambientLight;
        _above = RenderSettings.ambientSkyColor;
        _around = RenderSettings.ambientEquatorColor;
        _below = RenderSettings.ambientGroundColor;
        _strength = RenderSettings.ambientIntensity;
        _fog = RenderSettings.fogColor;
        _skyColors = _sky ? Colors(_sky) : null;
        var time = _weather ? _weather._timeOfDayController : null;
        _reflecting = time?.AmbientLightScript;
        if (!_reflecting && _simple) _reflecting = _simple.AmbientLight;
        if (_reflecting) _reflection = _reflecting.ReflectionIntensity;
        if (_newAmbient != null)
        {
            _newAll = _newAmbient._Harmonics_k__BackingField;
            _newReflection = _newAmbient.ReflectionIntensity;
        }
        if (_newHighlight != null) _newBright = _newHighlight._harmonics;
        if (_water != null)
        {
            _waterColors = new[] { _water._reflectionColor, _water._diffuseColor, _water._depthColorDeep, _water._depthColorShallow, _water._foamColor };
            (_waterFresnel, _waterDry, _waterWet) = (_water._fresnelIntensity, _water._additionalCubemapReflectionMinWetting, _water._additionalCubemapReflectionMaxWetting);
        }
        _applied = true;
        _frames++;
        if (_dimmed.Count > 0) (_sunBefore, _sunAfter) = (_dimmed[0].Intensity, _dimmed[0].Intensity * left);

        foreach (var (light, intensity) in _dimmed) light.intensity = intensity * left;
        RenderSettings.ambientLight = _ambient * left;
        RenderSettings.ambientSkyColor = _above * left;
        RenderSettings.ambientEquatorColor = _around * left;
        RenderSettings.ambientGroundColor = _below * left;
        RenderSettings.ambientIntensity = _strength * left;
        RenderSettings.fogColor = _fog * glow;
        if (_reflecting) _reflecting.ReflectionIntensity = _reflection * left;
        Around(left);
        if (_newAmbient != null)
        {
            _newAmbient._Harmonics_k__BackingField = _newAll * left;
            _newAmbient.SetReflectionIntensity(_newReflection * left);
            _newAmbient.UpdateSh();
        }
        if (_newHighlight != null) _newHighlight._harmonics = _newBright * left;
        if (_newSky != null) Paint(_newSky, glow);
        // It looks for changes itself when it is drawn.
        if (_water != null) Paint(_water, left);
        if (_sky)
        {
            var colors = new Color[_skyColors.Length];
            for (int i = 0; i < colors.Length; i++)
            {
                colors[i] = _skyColors[i] * glow;
                colors[i].a = _skyColors[i].a;
            }
            Paint(_sky, colors);
            _sky.UpdateShaderProperties();
        }
    }

    private void Undo()
    {
        // Did the game set the light itself between that and drawing?
        if (_dimmed.Count > 0 && _dimmed[0].Light && Mathf.Abs(_dimmed[0].Light.intensity - _sunAfter) > 0.001f) _undone++;
        foreach (var (light, intensity) in _dimmed)
            if (light) light.intensity = intensity;
        _dimmed.Clear();
        RenderSettings.ambientLight = _ambient;
        RenderSettings.ambientSkyColor = _above;
        RenderSettings.ambientEquatorColor = _around;
        RenderSettings.ambientGroundColor = _below;
        RenderSettings.ambientIntensity = _strength;
        RenderSettings.fogColor = _fog;
        if (_reflecting) _reflecting.ReflectionIntensity = _reflection;
        if (_sky && _skyColors != null) Paint(_sky, _skyColors);
        if (_newAmbient != null)
        {
            _newAmbient._Harmonics_k__BackingField = _newAll;
            _newAmbient.SetReflectionIntensity(_newReflection);
        }
        if (_newHighlight != null) _newHighlight._harmonics = _newBright;
        if (_water != null) Paint(_water, 1f);
    }

    private void Paint(WaterLook water, float left)
    {
        Color Less(Color color) => new(color.r * left, color.g * left, color.b * left, color.a);
        water._reflectionColor = Less(_waterColors[0]);
        water._diffuseColor = Less(_waterColors[1]);
        water._depthColorDeep = Less(_waterColors[2]);
        water._depthColorShallow = Less(_waterColors[3]);
        water._foamColor = Less(_waterColors[4]);
        water._fresnelIntensity = _waterFresnel * left;
        water._additionalCubemapReflectionMinWetting = _waterDry * left;
        water._additionalCubemapReflectionMaxWetting = _waterWet * left;
    }

    /// <summary>For the log.</summary>
    internal string Work => $"light changed in {_frames} frames, set again by the game in {_undone}, sun {_sunBefore:0.00} -> {_sunAfter:0.00}" + (_water == null ? "" : $", water reflects {_waterColors[0]}, fresnel {_waterFresnel:0.00}, picture {_waterDry:0.00} to {_waterWet:0.00} before");

    /// <summary>
    /// The colors that the new sky, its haze, fog and clouds are drawn with, so much of them left. These are copies: the sky's
    /// own ones stay as they are, and it sends those again in its next update.
    /// </summary>
    private static void Paint(NewSky sky, float glow)
    {
        void Less(in Color color) => Unsafe.AsRef(in color) = new Color(color.r * glow, color.g * glow, color.b * glow, color.a);
        var scattering = sky._scatteringValues;
        var air = sky._atmosphereValues;
        var colors = sky._colorValues;
        Less(in colors._SunSkyColor_k__BackingField);
        Less(in colors._MoonSkyColor_k__BackingField);
        Less(in colors._SunLightColor_k__BackingField);
        Less(in colors._MoonLightColor_k__BackingField);
        Less(in colors._SunMeshColor_k__BackingField);
        Less(in colors._MoonMeshColor_k__BackingField);
        Less(in colors._GroundColor_k__BackingField);
        Less(in colors._AmbientColor_k__BackingField);
        Less(in colors._MoonHaloColor_k__BackingField);
        var lights = sky._lightSourcesValues;
        Less(in lights._LightColor_k__BackingField);
        sky.UpdateShaderParams(ref scattering, ref colors, ref lights, ref air);
    }

    /// <summary>The light that comes from everywhere. The game works it out again and again, so its own value is always there.</summary>
    private void Around(float left)
    {
        var time = _weather ? _weather._timeOfDayController : null;
        if (time != null)
        {
            var all = time.SH * left;
            if (time.AmbientLightScript) time.AmbientLightScript.SetSH(all);
            if (time.AmbientHighlightScript) time.AmbientHighlightScript.SetSH(all);
            Shader.SetGlobalColor(WeatherControllerMono._topHorizontSkyColor, time.TopHorizontSkyColor * left);
        }
        else if (_simple && _simple.AmbientLight) _simple.AmbientLight.SetSH(_simple.SH * left);
    }

    internal void End()
    {
        PutBack();
        _now = null;
        try
        {
            Around(1f);
            if (_sky) _sky.UpdateShaderProperties();
            _newAmbient?.UpdateSh();
            if (_newSky != null) Paint(_newSky, 1f);
        }
        // The map may be gone already.
        catch (Exception e) { Plugin.Logger.LogInfo("Black sky: nothing left to put back: " + e.Message); }
    }

    private static Color[] Colors(TOD_Sky sky) => new[]
    {
        sky.SunLightColor, sky.MoonLightColor, sky.SunRayColor, sky.MoonRayColor, sky.RayColor, sky.SunSkyColor, sky.MoonSkyColor,
        sky.SunMeshColor, sky.MoonMeshColor, sky.GroundColor, sky.AmbientColor, sky.MoonHaloColor,
    };

    private static void Paint(TOD_Sky sky, Color[] colors)
    {
        int i = 0;
        sky.SunLightColor = colors[i++];
        sky.MoonLightColor = colors[i++];
        sky.SunRayColor = colors[i++];
        sky.MoonRayColor = colors[i++];
        sky.RayColor = colors[i++];
        sky.SunSkyColor = colors[i++];
        sky.MoonSkyColor = colors[i++];
        sky.SunMeshColor = colors[i++];
        sky.MoonMeshColor = colors[i++];
        sky.GroundColor = colors[i++];
        sky.AmbientColor = colors[i++];
        sky.MoonHaloColor = colors[i];
    }
}

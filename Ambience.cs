using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using BepInEx.Unity.IL2CPP;
using UnityEngine;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace Paranormal;

/// <summary>
/// Quiet, uneasy music once dread is high enough. It makes way for the Dynamic Combat Music mod as long as
/// that plays anything.
/// </summary>
internal static class Ambience
{
    private sealed class Voice
    {
        internal AudioSource Source;
        internal AudioClip Clip;
        internal string Name;
        internal float Level, Wanted, Fade, EndsAt, StartedAt;
    }

    /// <summary>Seconds one track fades into the next, and roughly how long each of them goes on.</summary>
    private const float Cross = 4f, Stretch = 50f;
    /// <summary>It ends a little lower than it starts, or it would come and go.</summary>
    private const float Slack = 0.07f;

    private static readonly List<Voice> Voices = new();
    private static readonly List<string> Bag = new();
    private static Func<bool> _combat;
    private static Task<Wav> _loading;
    private static string _loadingFile, _last;
    private static bool _wanted, _failed;
    private static float _combatAt = float.MinValue, _nextLook, _restUntil;
    private static bool _combatOn;
    private static int _broken;

    internal static void Tick()
    {
        if (_failed) return;
        try { Run(); }
        catch (Exception e)
        {
            _failed = true;
            Plugin.Logger.LogError("The ambient music is off until the game restarts: " + e);
            foreach (var voice in Voices) Drop(voice);
            Voices.Clear();
        }
    }

    private static void Run()
    {
        float now = Time.unscaledTime, step = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        bool raid = Raid.Ready && Plugin.Enabled.Value && Plugin.Ambient.Value;
        if (raid && now >= _nextLook)
        {
            _nextLook = now + 0.2f;
            _combatOn = Combat();
            if (_combatOn) _combatAt = now;
        }
        float from = Plugin.AmbientFrom.Value;
        bool dread = raid && Director.Dread >= (_wanted ? from - Slack : from);
        // The combat music first, and a breath of silence after it.
        bool free = !_combatOn && now - _combatAt > 5f;
        bool wanted = dread && free;
        if (wanted != _wanted)
        {
            _wanted = wanted;
            if (wanted) Plugin.Logger.LogInfo($"Ambient music: on at dread {Director.Dread:0.00}.");
            else
            {
                Plugin.Logger.LogInfo($"Ambient music: off, {(!raid ? "no raid" : !dread ? $"dread is down to {Director.Dread:0.00}" : "the combat music plays")}.");
                foreach (var voice in Voices) Leave(voice, !raid ? 1.5f : !dread ? 6f : 1f);
            }
        }

        float volume = Voices.Count > 0 ? Plugin.AmbientVolume.Value * Audio.GameVolume() : 0f;
        bool going = false;
        for (int i = Voices.Count - 1; i >= 0; i--)
        {
            var voice = Voices[i];
            voice.Level = Mathf.MoveTowards(voice.Level, voice.Wanted, step / voice.Fade);
            bool alive = voice.Source && (voice.Source.isPlaying || now - voice.StartedAt < 0.5f);
            if (!alive || voice.Wanted <= 0f && voice.Level <= 0f)
            {
                // The game resets its audio now and then, which empties the clip. Another one starts, but not for ever.
                if (!alive && voice.Wanted > 0f && now - voice.StartedAt < 5f && ++_broken >= 3)
                {
                    _broken = 0;
                    _restUntil = now + 60f;
                    Plugin.Logger.LogWarning("Ambient music: does not keep playing, trying again in a minute.");
                }
                Drop(voice);
                Voices.RemoveAt(i);
                continue;
            }
            voice.Source.volume = volume * Mathf.Sqrt(voice.Level);
            if (voice.Wanted <= 0f) continue;
            if (now >= voice.EndsAt) Leave(voice, Cross);
            else going = true;
        }
        if (_wanted && !going && now >= _restUntil) Next(now);
    }

    private static void Leave(Voice voice, float fade)
    {
        voice.Wanted = 0f;
        voice.Fade = fade;
    }

    /// <summary>Read on another thread, as these are long. Then it starts at the next look.</summary>
    private static void Next(float now)
    {
        if (_loading == null)
        {
            if (Bag.Count == 0)
            {
                Bag.AddRange(Directory.GetFiles(Path.Combine(Plugin.Folder, "Sounds"), "ambient*.wav"));
                if (Bag.Count == 0)
                {
                    Plugin.Logger.LogWarning("No ambient*.wav in the Sounds folder, so there is no ambient music.");
                    _restUntil = float.MaxValue;
                    return;
                }
            }
            int pick = Random.Range(0, Bag.Count);
            if (Bag[pick] == _last && Bag.Count > 1) pick = (pick + 1) % Bag.Count;
            string file = _last = _loadingFile = Bag[pick];
            Bag.RemoveAt(pick);
            _loading = Task.Run(() => Wav.Parse(File.ReadAllBytes(file), Path.GetFileName(file), false));
            return;
        }
        if (!_loading.IsCompleted) return;
        var done = _loading;
        _loading = null;
        if (done.IsFaulted)
        {
            Plugin.Logger.LogWarning($"Ambient music: {Path.GetFileName(_loadingFile)} is left out: {done.Exception?.GetBaseException().Message}");
            _restUntil = now + 5f;
            return;
        }
        var wav = done.Result;
        string name = Path.GetFileNameWithoutExtension(_loadingFile);
        int length = wav.Samples.Length / wav.Channels;
        var clip = AudioClip.Create(name, length, wav.Channels, wav.Rate, false);
        clip.SetData(wav.Samples, 0);
        clip.hideFlags = HideFlags.DontUnloadUnusedAsset;
        var holder = new GameObject("ParanormalMusic");
        Object.DontDestroyOnLoad(holder);
        var source = holder.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.clip = clip;
        source.loop = true;
        // In the head, not at a place.
        source.spatialBlend = 0f;
        source.dopplerLevel = 0f;
        source.priority = 16;
        source.bypassReverbZones = true;
        source.volume = 0f;
        source.Play();
        float seconds = length / (float)wav.Rate;
        float whole = Mathf.Max(1f, Mathf.Round(Stretch / seconds)) * seconds;
        Voices.Add(new Voice { Source = source, Clip = clip, Name = name, Wanted = 1f, Fade = Cross, StartedAt = now, EndsAt = now + whole - Cross });
        Plugin.Logger.LogInfo($"Ambient music: {name} for {whole:0} s, volume {Plugin.AmbientVolume.Value * Audio.GameVolume():0.00}, dread {Director.Dread:0.00}.");
    }

    private static void Drop(Voice voice)
    {
        if (voice.Source) Object.Destroy(voice.Source.gameObject);
        if (voice.Clip) Object.Destroy(voice.Clip);
    }

    /// <summary>The other mod plays something, or is still fading it out.</summary>
    private static bool Combat()
    {
        if (_combat != null) return _combat();
        _combat = () => false;
        if (!IL2CPPChainloader.Instance.Plugins.TryGetValue("natha.dynamicmusic", out var other) || other.Instance == null)
        {
            Plugin.Logger.LogInfo("Ambient music: Dynamic Combat Music is not installed, so it never has to wait.");
            return false;
        }
        var mixer = other.Instance.GetType().Assembly.GetType("DynamicMusic.Music")?.GetField("Mixer", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(null);
        var silent = mixer?.GetType().GetProperty("Silent");
        if (silent == null || silent.PropertyType != typeof(bool))
        {
            Plugin.Logger.LogWarning("Ambient music: cannot tell when Dynamic Combat Music plays, so it makes way during fights instead.");
            _combat = () => Raid.InFight;
        }
        else _combat = () => !(bool)silent.GetValue(mixer);
        return _combat();
    }
}

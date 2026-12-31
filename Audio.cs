using System;
using System.Collections.Generic;
using System.IO;
using Comfort.Common;
using EFT.Settings;
using UnityEngine;

namespace Paranormal;

/// <summary>
/// Plays sounds at a point in the world. Clips are made anew for each play, because the game
/// resets its audio engine now and then, which empties clips made earlier.
/// Every file in the Sounds folder whose name starts with the wanted word may be picked, so
/// adding whisper7.wav adds a whisper.
/// </summary>
internal static class Audio
{
    private sealed class Voice
    {
        internal AudioSource Source;
        internal AudioClip Own;
        internal float CheckAt;
        internal bool Checked;
        internal bool Fading, Muffled;
    }

    private static readonly List<Voice> Voices = new();
    private static readonly Dictionary<string, Wav> Loaded = new();
    private static readonly HashSet<string> Reported = new();
    private static string _lastFile;

    /// <summary>
    /// Picks one of the mod's own sounds. Full volume up to <paramref name="near"/> metres.
    /// Whatever is within <paramref name="clear"/> metres of the source does not muffle it.
    /// </summary>
    internal static bool Play(string word, Vector3 at, float volume, float near, float far, float pitch = 1f, float clear = 0.6f) =>
        Pick(word, at, volume, near, far, pitch, clear) != null;

    /// <summary>The same, for those who want to move it. It is gone once it has played.</summary>
    internal static AudioSource Source(string word, Vector3 at, float volume, float near, float far, float pitch, float clear) =>
        Pick(word, at, volume, near, far, pitch, clear);

    /// <summary>Goes on until <see cref="FadeOut"/>.</summary>
    internal static AudioSource Loop(string word, Vector3 at, float volume, float near, float far, float clear = 0.6f)
    {
        var source = Pick(word, at, volume, near, far, 1f, clear);
        if (source != null) source.loop = true;
        return source;
    }

    internal static void FadeOut(AudioSource source)
    {
        if (source == null) return;
        foreach (var voice in Voices)
            if (voice.Source == source) voice.Fading = true;
    }

    private static AudioSource Pick(string word, Vector3 at, float volume, float near, float far, float pitch, float clear)
    {
        var files = Directory.GetFiles(Path.Combine(Plugin.Folder, "Sounds"), word + "*.wav");
        if (files.Length == 0)
        {
            if (Reported.Add(word)) Plugin.Logger.LogWarning($"No {word}*.wav in the Sounds folder.");
            return null;
        }
        string file = files[UnityEngine.Random.Range(0, files.Length)];
        if (file == _lastFile) file = files[UnityEngine.Random.Range(0, files.Length)];
        _lastFile = file;

        if (!Loaded.TryGetValue(file, out var wav))
            Loaded[file] = wav = Wav.Parse(File.ReadAllBytes(file), Path.GetFileName(file));
        var clip = AudioClip.Create(Path.GetFileNameWithoutExtension(file), wav.Samples.Length, 1, wav.Rate, false);
        clip.SetData(wav.Samples, 0);
        clip.hideFlags = HideFlags.DontUnloadUnusedAsset;
        return Start(clip, clip, at, volume, near, far, pitch, clear);
    }

    /// <summary>Plays one of the game's own clips.</summary>
    internal static AudioSource Play(AudioClip clip, Vector3 at, float volume, float near, float far, float pitch = 1f) =>
        Start(clip, null, at, volume, near, far, pitch, 0.6f);

    private static AudioSource Start(AudioClip clip, AudioClip own, Vector3 at, float volume, float near, float far, float pitch, float clear)
    {
        var holder = new GameObject("ParanormalSound");
        holder.transform.position = at;
        var source = holder.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.clip = clip;
        source.spatialBlend = 1f;
        source.dopplerLevel = 0f;
        source.priority = 32;
        source.rolloffMode = AudioRolloffMode.Logarithmic;
        source.minDistance = near;
        source.maxDistance = far;
        source.pitch = pitch * UnityEngine.Random.Range(0.95f, 1.05f);
        source.bypassReverbZones = true;

        // Behind a wall it is duller and quieter.
        // Measured a little short of the source, which may itself sit inside a door frame or a lamp.
        bool muffled = Raid.Blocked(Raid.Head, Vector3.MoveTowards(at, Raid.Head, clear));
        if (muffled)
        {
            volume *= 0.7f;
            var muffle = holder.AddComponent<AudioLowPassFilter>();
            if (muffle) muffle.cutoffFrequency = 1400f;
        }
        source.volume = Mathf.Clamp01(volume * Plugin.Volume.Value * GameVolume());
        source.Play();
        Voices.Add(new Voice { Source = source, Own = own, Muffled = muffled, CheckAt = Time.unscaledTime + 0.4f });
        return source;
    }

    internal static void Tick()
    {
        for (int i = Voices.Count - 1; i >= 0; i--)
        {
            var voice = Voices[i];
            if (voice.Source)
            {
                if (voice.Own && !voice.Checked && Time.unscaledTime >= voice.CheckAt - 0.3f)
                {
                    voice.Checked = true;
                    // Say once per sound whether it is really running, since silence is hard to report.
                    if (Reported.Add(voice.Own.name))
                        Plugin.Logger.LogInfo($"Sound {voice.Own.name}: {(voice.Source.isPlaying ? "playing" : voice.Own.length < 0.15f ? "already over, too short to check" : "NOT playing")}, volume {voice.Source.volume:0.##}, {Vector3.Distance(voice.Source.transform.position, Raid.Head):0.#} m away{(voice.Muffled ? ", behind something" : "")}");
                }
                if (voice.Fading)
                {
                    voice.Source.volume -= Time.unscaledDeltaTime * 4f;
                    if (voice.Source.volume <= 0f) voice.Source.Stop();
                }
                if (voice.Source.isPlaying || Time.unscaledTime < voice.CheckAt) continue;
                UnityEngine.Object.Destroy(voice.Source.gameObject);
            }
            if (voice.Own) UnityEngine.Object.Destroy(voice.Own);
            Voices.RemoveAt(i);
        }
    }

    /// <summary>The game's overall volume runs from 0 to 10, with its own table of decibels.</summary>
    internal static float GameVolume()
    {
        var settings = Singleton<SettingsManager>.Instantiated ? Singleton<SettingsManager>.Instance.Sound?.Settings : null;
        if (settings == null) return 1f;
        int step = Mathf.Clamp(settings.OverallVolume.Value, 0, 10);
        return step == 0 ? 0f : Mathf.Clamp01(Mathf.Pow(10f, settings.GetRealSoundValue(step) / 20f));
    }
}

/// <summary>A 16-bit WAV file, mixed down to one channel so it can come from a single point.</summary>
public readonly record struct Wav(float[] Samples, int Rate, int Channels = 1)
{
    public static Wav Parse(byte[] data, string name, bool mix = true)
    {
        if (data.Length < 12 || Tag(data, 0) != "RIFF" || Tag(data, 8) != "WAVE")
            throw new InvalidDataException(name + " is not a WAV file.");

        int channels = 0, rate = 0;
        for (int pos = 12; pos + 8 <= data.Length;)
        {
            string tag = Tag(data, pos);
            int size = BitConverter.ToInt32(data, pos + 4);
            int body = pos + 8;
            if (size < 0 || size > data.Length - body) size = data.Length - body;

            if (tag == "fmt ")
            {
                // 1 = plain PCM, -2 = the extended header some editors write for the same thing.
                short format = size < 16 ? (short)0 : BitConverter.ToInt16(data, body);
                if ((format != 1 && format != -2) || BitConverter.ToInt16(data, body + 14) != 16)
                    throw new InvalidDataException(name + " must be 16-bit PCM.");
                channels = BitConverter.ToInt16(data, body + 2);
                rate = BitConverter.ToInt32(data, body + 4);
            }
            else if (tag == "data" && channels > 0)
            {
                if (!mix)
                {
                    var all = new float[size / 2 / channels * channels];
                    for (int i = 0; i < all.Length; i++) all[i] = BitConverter.ToInt16(data, body + i * 2) / 32768f;
                    return new Wav(all, rate, channels);
                }
                var samples = new float[size / 2 / channels];
                for (int i = 0; i < samples.Length; i++)
                {
                    float sum = 0f;
                    for (int c = 0; c < channels; c++) sum += BitConverter.ToInt16(data, body + (i * channels + c) * 2);
                    samples[i] = sum / channels / 32768f;
                }
                return new Wav(samples, rate);
            }
            pos = body + size + (size & 1);
        }
        throw new InvalidDataException(name + " contains no audio.");
    }

    private static string Tag(byte[] data, int at) => System.Text.Encoding.ASCII.GetString(data, at, 4);
}

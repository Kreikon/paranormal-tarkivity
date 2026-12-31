using System.Collections.Generic;
using EFT;
using UnityEngine;

namespace Paranormal;

/// <summary>Someone walks up behind the player, and stops the moment they turn round.</summary>
internal sealed class Footsteps : Haunt
{
    internal override string Name => "Footsteps";
    protected override string About => "Footsteps come up behind you and stop when you turn round.";
    protected override float Weight => 1.3f;
    protected override float Cooldown => 100f;

    private int _left;
    private float _nextStep, _distance, _pace;
    private Vector3 _from;
    private SoundBank _steps;
    private int _environment;

    internal override bool Running => _left > 0;

    protected override bool TryStart(float power)
    {
        // Straight behind if there is room, otherwise whichever side is most open.
        float best = 0f;
        for (int i = 0; i < 8; i++)
        {
            var direction = Raid.Behind(i == 0 ? 0f : 60f);
            float room = Physics.Raycast(Raid.Head, direction, out var hit, 10f, Raid.Solid, QueryTriggerInteraction.Ignore) ? hit.distance - 0.5f : 10f;
            if (room <= best + 0.5f) continue;
            best = room;
            _from = direction;
        }
        if (best < 3f)
        {
            Detail = "No room behind you.";
            return false;
        }

        _distance = Mathf.Min(best, Random.Range(6f, 10f));
        _pace = Random.Range(0.42f, 0.62f);
        _left = 4 + Mathf.RoundToInt(power * 5f);
        _nextStep = Raid.Clock;
        _steps = StepsHere();
        Detail = $"{_left} steps from {_distance:0.#} m, {(_steps != null ? "the game's own sounds for this surface" : "fallback sounds")}.";
        return true;
    }

    /// <summary>What the player's own boots sound like on this surface, as the game last looked it up.</summary>
    private SoundBank StepsHere()
    {
        try
        {
            _environment = (int)Raid.Player.Environment;
            var set = Raid.Player._currentSet;
            if (set == null) return Missing("no surface known");
            foreach (var bank in new[] { set.RunSoundBank, set.SprintSoundBank })
                if (bank != null && bank.PickSingleClip(_environment) != null) return bank;
            return Missing($"no clips for {set.Surface}, place {_environment}");
        }
        catch (System.Exception e)
        {
            return Missing(e.Message);
        }
    }

    private static SoundBank Missing(string why)
    {
        Plugin.Logger.LogWarning("The game's footsteps are unavailable here, using the mod's own: " + why);
        return null;
    }

    protected override void Run()
    {
        var at = Raid.Feet + _from * _distance;
        // Caught: silence.
        var look = Raid.Camera.transform.forward;
        look.y = 0f;
        if (Vector3.Angle(look, _from) < 55f)
        {
            _left = 0;
            return;
        }
        if (Raid.Clock < _nextStep) return;

        float volume = Random.Range(0.55f, 0.75f);
        var clip = _steps != null ? _steps.PickSingleClip(_environment) : null;
        if (clip) Audio.Play(clip, at, volume, 2.5f, 40f, 0.95f);
        else Audio.Play("step", at, volume, 2.5f, 40f);

        _left--;
        _nextStep = Raid.Clock + _pace * Random.Range(0.92f, 1.08f);
        float closest = Plugin.JumpScares.Value ? 1.2f : 3f;
        _distance = Mathf.Max(closest, _distance - 0.75f);
    }

    protected override void Reset()
    {
        _left = 0;
        _steps = null;
    }
}

internal sealed class Whispers : Haunt
{
    internal override string Name => "Whispers";
    protected override string About => "Someone whispers near you.";
    protected override float MinDread => 0.15f;
    protected override float Cooldown => 150f;
    internal override float Relief => 0.04f;

    protected override bool TryStart(float power)
    {
        // Over the shoulder. The more dread, the closer.
        float side = Random.value < 0.5f ? 115f : -115f;
        float distance = Plugin.JumpScares.Value ? Mathf.Lerp(3f, 0.7f, power) : 5f;
        var at = Raid.Head + Raid.Direction(side + Random.Range(-20f, 20f)) * distance;
        Detail = $"{distance:0.#} m away.";
        return Audio.Play("whisper", at, 0.55f, 0.9f, 15f);
    }
}

internal sealed class Screams : Haunt
{
    internal override string Name => "Screams";
    protected override string About => "A scream, far away.";
    protected override float MinDread => 0.12f;
    protected override float Weight => 0.6f;
    protected override float Cooldown => 300f;

    protected override bool TryStart(float power)
    {
        float distance = Mathf.Lerp(90f, 50f, power) * Random.Range(0.85f, 1.15f);
        var at = Raid.Head + Raid.Direction(Random.Range(0f, 360f)) * distance + Vector3.up * 3f;
        Detail = $"{distance:0} m away.";
        // The recordings already sound far off, so walls do not muffle them a second time.
        return Audio.Play("scream", at, 0.8f, 30f, 400f, 1f, float.MaxValue);
    }
}

/// <summary>
/// A PMC speaks right behind the player, with nobody there. The game's own voice lines, in the
/// player's own voice or that of another PMC in the raid. Only the player can hear it.
/// </summary>
internal sealed class Speech : Haunt
{
    internal override string Name => "Voices";
    protected override string About => "A PMC says something right behind you, sometimes in your own voice. Nobody is there. Bots do not hear it.";
    protected override float MinDread => 0.2f;
    protected override float Weight => 1.2f;
    protected override float Cooldown => 160f;
    internal override float Relief => 0.05f;
    internal override bool Running => _lines != null;

    // One of these at a time. Each line comes from closer than the one before.
    private static readonly EPhraseTrigger[][] Talks =
    {
        new[] { EPhraseTrigger.OnSix },
        new[] { EPhraseTrigger.FollowMe },
        new[] { EPhraseTrigger.Look, EPhraseTrigger.OnSix },
        new[] { EPhraseTrigger.NeedHelp, EPhraseTrigger.HurtNearDeath },
        new[] { EPhraseTrigger.Silence },
        new[] { EPhraseTrigger.Stop, EPhraseTrigger.GetBack },
        new[] { EPhraseTrigger.OnMutter, EPhraseTrigger.OnMutter },
        new[] { EPhraseTrigger.CheckHim, EPhraseTrigger.LootBody },
        new[] { EPhraseTrigger.Greetings },
        new[] { EPhraseTrigger.HoldPosition, EPhraseTrigger.Clear },
        new[] { EPhraseTrigger.LostVisual, EPhraseTrigger.InTheFront },
        new[] { EPhraseTrigger.MumblePhrase, EPhraseTrigger.OnAgony },
        new[] { EPhraseTrigger.Regroup, EPhraseTrigger.OnYourOwn },
        new[] { EPhraseTrigger.DontKnow, EPhraseTrigger.Negative },
    };

    private readonly List<int> _order = new();
    private List<(EPhraseTrigger Phrase, AudioClip Clip, float Volume)> _lines;
    private AudioSource _source;
    private string _playing;
    private int _next;
    private float _nextAt, _checkAt, _distance;

    protected override bool TryStart(float power)
    {
        if (Raid.InFight)
        {
            Detail = "Not during a fight.";
            return false;
        }
        var speakers = Speakers();
        if (speakers.Count == 0)
        {
            Detail = "No PMC voice is loaded.";
            return false;
        }

        // Not every voice has every line, so go on until one has.
        for (int tries = 0; tries < Talks.Length; tries++)
        {
            if (_order.Count == 0)
                for (int i = 0; i < Talks.Length; i++) _order.Insert(Random.Range(0, i + 1), i);
            var talk = Talks[_order[0]];
            _order.RemoveAt(0);
            var (name, speaker) = speakers[Random.Range(0, speakers.Count)];
            var lines = new List<(EPhraseTrigger, AudioClip, float)>();
            foreach (var phrase in talk)
                if (Find(speaker, phrase, lines) is { } line) lines.Add(line);
            if (lines.Count == 0) continue;

            // The game may not have used them yet in this raid.
            foreach (var (_, clip, _) in lines)
                if (clip.loadState != AudioDataLoadState.Loaded) clip.LoadAudioData();
            _lines = lines;
            _next = 0;
            _nextAt = Raid.Clock;
            _checkAt = 0f;
            _distance = Plugin.JumpScares.Value ? Mathf.Lerp(6f, 2.5f, power) : 7f;
            Detail = $"{name}, {string.Join(" and ", lines.ConvertAll(line => line.Item1))}.";
            return true;
        }
        Detail = "The PMC voices here have none of the lines.";
        return false;
    }

    /// <summary>The player as often as all the others together.</summary>
    private static List<(string Name, BaseSpeaker Speaker)> Speakers()
    {
        var others = new List<(string, BaseSpeaker)>();
        var alive = Raid.World.AllAlivePlayersList;
        for (int i = 0; alive != null && i < alive.Count; i++)
        {
            var other = alive[i];
            if (other == null || other.Pointer == Raid.Player.Pointer || other.Side == EPlayerSide.Savage) continue;
            if (other.Speaker?.PhrasesBanks != null) others.Add(($"Voice {other.Speaker.PlayerVoice}", other.Speaker));
        }
        var mine = Raid.Player.Speaker;
        if (mine?.PhrasesBanks != null && Raid.Player.Side != EPlayerSide.Savage && (others.Count == 0 || Random.value < 0.5f))
            return new() { ("Your own voice", mine) };
        return others;
    }

    private static (EPhraseTrigger, AudioClip, float)? Find(BaseSpeaker speaker, EPhraseTrigger phrase, List<(EPhraseTrigger, AudioClip Clip, float)> used)
    {
        if (!speaker.PhrasesBanks.TryGetValue(phrase, out var bank) || !bank) return null;
        var found = new List<(EPhraseTrigger, AudioClip Clip, float)>();
        void Add(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<TaggedClip> clips)
        {
            if (clips == null) return;
            foreach (var line in clips)
                if (line != null && line.Clip && !used.Exists(other => other.Clip.Pointer == line.Clip.Pointer))
                    found.Add((phrase, line.Clip, line.Volume > 0f ? Mathf.Min(line.Volume, 1f) : 1f));
        }
        Add(bank.Clips);
        if (found.Count == 0 && bank.SpreadGroups != null)
            foreach (var group in bank.SpreadGroups) Add(group?.Clips);
        return found.Count == 0 ? null : found[Random.Range(0, found.Count)];
    }

    protected override void Run()
    {
        if (Raid.InFight)
        {
            Reset();
            return;
        }
        if (_checkAt > 0f && Raid.Clock >= _checkAt)
        {
            _checkAt = 0f;
            bool on = _source && _source.isPlaying;
            Plugin.Logger.LogInfo($"Voices: {_playing}, {(on ? "playing" : "NOT playing")}{(on ? $", volume {_source.volume:0.##}" : "")}, {_distance:0.#} m behind you.");
        }
        if (Raid.Clock < _nextAt) return;
        if (_next >= _lines.Count)
        {
            _source = null;
            _lines = null;
            return;
        }

        var (phrase, clip, volume) = _lines[_next++];
        if (_next > 1) _distance = Mathf.Max(Plugin.JumpScares.Value ? 1f : 5f, _distance * 0.5f);
        // Behind the player as they stand now, and on this side of the wall.
        var way = Raid.Behind(25f);
        if (Physics.Raycast(Raid.Head, way, out var wall, _distance + 0.3f, Raid.Solid, QueryTriggerInteraction.Ignore))
            _distance = Mathf.Max(0.5f, wall.distance - 0.3f);
        _source = Audio.Play(clip, Raid.Head + way * _distance, 0.85f * volume, 2f, 35f, 0.97f);
        _playing = $"{phrase} \"{clip.name}\", {clip.length:0.#} s";
        _checkAt = Raid.Clock + Mathf.Min(0.25f, clip.length * 0.5f);
        _nextAt = Raid.Clock + clip.length + Random.Range(1f, 2.2f);
    }

    protected override void Reset()
    {
        Audio.FadeOut(_source ? _source : null);
        _source = null;
        _lines = null;
    }
}

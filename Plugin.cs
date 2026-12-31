using System;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using UnityEngine;
using KeyboardShortcut = BepInEx.Unity.IL2CPP.Configuration.KeyboardShortcut;

namespace Paranormal;

public enum TestChoice { Next, Lights, Doors, Footsteps, Whispers, Screams, Blood, BloodTrail, Unseen, Paranoia, FalseDeath, WeepingCorpse, BlackFog, Flashlight, Radio, DeadBodies, Voices, Visitor, Window, Laser, Shadow, Puddles, BurningFigure, OwnHands, Knocking, RedNightVision, Void, LeaningFigure, SmallFigure, Crawler, CeilingCrawler, CensorBars, BehindTheDoor, Surrounded, Surprise, BlackSky, BlackHands, DrippingBlood, FloatingFigure, RedWater, BloodRain, CornerFigure, VanishingItem, Mannequins, FlashlightFigure, ScreenEdge, LootingFigure, ScopeFigure }

[BepInPlugin(Guid, "Paranormal", "0.6.50")]
public class Plugin : BasePlugin
{
    public const string Guid = "com.kureikon.paranormal";

    internal static ManualLogSource Logger;
    internal static string Folder;
    internal static bool Fika;

    internal static ConfigEntry<bool> Enabled, JumpScares, ShowDread, FigureStun, UnfairLies, Crackle, Flicker, Blackout, Ambient, ShowMessages, GameWater, Follower;
    internal static ConfigEntry<float> Frequency, DreadSpeed, DamageDread, Volume, BloodAmount, TestDread, FigureGlow, RedChance, AmbientVolume, AmbientFrom, SurroundedFinale, SmokingCalm, FoodCalm, SkyLight, WaterDepth, WaterThickness, FollowerPause, BeamChance, LootChance, ScopeChance;
    internal static ConfigEntry<int> BloodLimit, Crowd;
    internal static ConfigEntry<KeyboardShortcut> TestKey;
    internal static ConfigEntry<TestChoice> TestEvent;

    /// <summary>Up to 0.6.49 the mod's ID, and so its settings file, had another name. The first start takes those settings over.</summary>
    private void KeepSettings()
    {
        try
        {
            string old = Path.Combine(BepInEx.Paths.ConfigPath, "natha.paranormal.cfg");
            if (File.Exists(Config.ConfigFilePath) || !File.Exists(old)) return;
            File.Copy(old, Config.ConfigFilePath);
            Config.Reload();
            Logger.LogInfo("Settings taken over from " + old);
        }
        catch (System.Exception e) { Logger.LogWarning("The settings of the earlier version could not be taken over: " + e.Message); }
    }

    public override void Load()
    {
        Logger = Log;
        Folder = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
        KeepSettings();

        Enabled = Config.Bind("1. General", "Enabled", true, "Turns every paranormal event on or off.");
        Frequency = Range("1. General", "Frequency", 1f, 0.2f, 5f, "How often events happen. 2 = twice as often.");
        DreadSpeed = Range("1. General", "Dread speed", 1f, 0.2f, 5f, "How quickly dread builds during a raid. Higher dread unlocks stronger events and brings them closer together.");
        DamageDread = Range("1. General", "Dread from damage", 1f, 0f, 3f, "How much dread you gain when you are hurt. It grows exponentially: a graze does little, heavy or repeated damage a lot. 0 = none.");
        JumpScares = Config.Bind("1. General", "Jump scares", true, "Allows sudden loud or very close events, such as a door slamming next to you or a whisper in your ear.");
        Volume = Range("1. General", "Sound volume", 0.8f, 0f, 1f, "Volume of the mod's own sounds. The game's overall volume applies too.");

        Crackle = Config.Bind("1. General", "Radio crackle", true, "A radio crackles for about a second before an event. Never for one that shows a figure, nor for red night vision.");
        Flicker = Config.Bind("1. General", "HUD flicker", true, "The interface flickers just before an event and as it begins. Never for one that shows a figure, nor for red night vision.");

        Haunts.Bind(Config);

        BloodAmount = Range("3. Blood", "Amount", 1f, 0.2f, 3f, "Size of each splatter.");
        BloodLimit = Config.Bind("3. Blood", "Marks per raid", 120, new ConfigDescription("The game recycles old marks, such as bullet holes and real blood, when there are too many. This caps how many the mod adds in one raid.", new AcceptableValueRange<int>(0, 400)));

        TestKey = Config.Bind("4. Testing", "Test key", new KeyboardShortcut(KeyCode.F10), "Triggers an event at once, ignoring dread, and tells you what happened.");
        TestEvent = Config.Bind("4. Testing", "Test event", TestChoice.Next, "Which event the test key triggers. Next = a different one each press.");
        TestDread = Range("4. Testing", "Test dread", 0.7f, 0f, 1f, "How strong an event triggered by the test key is.");
        ShowMessages = Config.Bind("4. Testing", "Show test messages", true, "Shows a message on screen that says what the test key did. Off = they are only written to the log.");
        ShowDread = Config.Bind("4. Testing", "Show dread", false, "Shows the hidden dread level and the time to the next event in the corner of the screen.");

        FigureGlow = Range("5. The Unseen", "Brightness in night vision", 1f, 0f, 5f, "How pale the figure and its eyes are in night vision. Applies from the next raid.");
        FigureStun = Config.Bind("5. The Unseen", "Stun", false, "The last time you see it, you are stunned for a moment. Off = it only frightens you.");

        UnfairLies = Config.Bind("6. Paranoia", "Unfair lies", false, "Also allows lies that could get you killed if you believe them: a wrong answer when you check your magazine, and an extract with another name.");

        Blackout = Config.Bind("7. The Visitor", "Blackout", true, "After you have seen the figure, the lights fail for about 15 seconds, with four bright flashes. Off = you only see it from a distance.");

        RedChance = Range("8. Night vision", "Chance of red", 20f, 0f, 100f, "In percent, each time you switch on night vision. It is a little lower while you are calm and higher at high dread. 100 = always, 0 = never.");

        Ambient = Config.Bind("9. Ambient music", "Enabled", true, "Quiet, uneasy music while dread is high. It stops whenever the Dynamic Combat Music mod plays something.");
        AmbientVolume = Range("9. Ambient music", "Volume", 0.4f, 0f, 1f, "Volume of the ambient music. The game's overall volume applies too.");
        AmbientFrom = Range("9. Ambient music", "From dread", 0.3f, 0f, 1f, "How high dread has to be. 0 = always, for example to hear it at once.");

        SurroundedFinale = Range("10. Surrounded", "Finale", 9f, 2f, 30f, "Seconds the last and closest ring stands around you, from when you first see it until it ends.");

        SmokingCalm = Range("11. Smoking", "Calm per cigarette", 0.4f, 0f, 1f, "Only with the Smoker mod: how much dread one whole cigarette takes away, bit by bit while it burns. Dread does not build up by itself meanwhile, but wounds still raise it. It never falls below the unease that slowly grows during a raid. 0 = smoking changes nothing.");

        GameWater = Config.Bind("13. Red water", "Use game water", true, "On = drawn like the game's lakes, with ripples and reflections, where the map allows it. Off = a plain red surface.");
        WaterDepth = Range("13. Red water", "Depth", 0.3f, 0.05f, 0.6f, "How high the water stands, in metres. 0.3 = up to your shins.");
        WaterThickness = Range("13. Red water", "Thickness", 12f, 0.25f, 30f, "How hard it is to see through the game's own water while it is red. 1 = like the map's lakes.");
        SkyLight = Range("12. Black sky", "Light left", 0.02f, 0f, 1f, "How much of the sunlight or moonlight is left while the sky is black. 0 = none at all, 1 = only the sky turns black.");

        Crowd = Config.Bind("14. Mannequins", "Crowd", 6, new ConfigDescription("How many mannequins gather before they are gone. 0 = no crowd, only the one that follows you.", new AcceptableValueRange<int>(0, 8)));
        Follower = Config.Bind("14. Mannequins", "Follower", true, "After the crowd is gone, one mannequin follows you for the rest of the raid. It stands there when you turn round, and is gone when you look away.");
        FollowerPause = Range("14. Mannequins", "Follower pause", 35f, 0f, 300f, "About how many seconds pass before the follower shows itself again. Varies, and gets shorter at high dread. 0 = nearly every time you turn.");

        BeamChance = Range("15. Flashlight figure", "Chance", 8f, 0f, 100f, "In percent, each time you switch on a flashlight at night or indoors. It is a little lower while you are calm and higher at high dread. After one figure there is none for two and a half minutes. 100 = always, 0 = never.");

        FoodCalm = Range("16. Food and drink", "Calm per item", 0.2f, 0f, 1f, "How much dread one whole item of food or drink takes away, bit by bit while you consume it. Part of one takes away part of that. It works even if you are not hungry or thirsty. Dread never falls below the unease that slowly grows during a raid. 0 = food and drink change nothing.");

        LootChance = Range("17. Looting figure", "Chance", 8f, 0f, 100f, "In percent, each time you loot a container or a body. It is a little lower while you are calm and higher at high dread. If there is no room behind you, it comes at your next loot instead. After one figure there is none for four minutes. 100 = always, 0 = never.");

        ScopeChance = Range("18. Scope figure", "Chance", 8f, 0f, 100f, "In percent, each time you look through a scope that magnifies. Red dots and iron sights do not count. It is a little lower while you are calm and higher at high dread. If there is no open ground in the scope, it comes the next time you look instead. After one figure there is none for three minutes. 100 = always, 0 = never.");

        Fika = IL2CPPChainloader.Instance.Plugins.ContainsKey("com.fika.core");
        if (Fika) Logger.LogWarning("Fika is installed. Doors moved by this mod would not match for other players, so door events are off.");

        AddComponent<ParanormalBehaviour>();

        var harmony = new Harmony(Guid);
        try
        {
            var shot = AccessTools.Method(typeof(EFT.Player.FirearmController), "InitiateShot");
            if (shot == null) throw new MissingMethodException("FirearmController.InitiateShot");
            harmony.Patch(shot, postfix: new HarmonyMethod(typeof(ShotPatch).GetMethod("Postfix")));
        }
        catch (Exception e)
        {
            Logger.LogWarning("Gunfire is not noticed, so events may happen during a firefight: " + e.Message);
        }

        try
        {
            var check = AccessTools.Method(typeof(EFT.UI.EftBattleUIScreen.EftBattleUIScreenController), "ShowAmmoDetails");
            if (check == null) throw new MissingMethodException("EftBattleUIScreenController.ShowAmmoDetails");
            harmony.Patch(check, postfix: new HarmonyMethod(typeof(AmmoPatch).GetMethod("Postfix")));
            AmmoPatch.Works = true;
        }
        catch (Exception e)
        {
            Logger.LogWarning("Magazine checks are not noticed, so they never lie: " + e.Message);
        }

        try
        {
            var kills = AccessTools.FirstMethod(typeof(EFT.UI.SessionEnd.SessionResultKillList), m => m.Name == "Show" && m.GetParameters().Length == 3);
            if (kills == null) throw new MissingMethodException("SessionResultKillList.Show");
            harmony.Patch(kills, postfix: new HarmonyMethod(typeof(KillListPatch).GetMethod("Postfix")));
        }
        catch (Exception e)
        {
            Logger.LogWarning("A false death does not show in the list of kills: " + e.Message);
        }

        try
        {
            var trigger = AccessTools.Method(typeof(EFT.Player.FirearmController), "SetTriggerPressed", new[] { typeof(bool) });
            var camera = AccessTools.Method(typeof(EFT.CameraControl.PlayerCameraController), "LateUpdate");
            if (trigger == null || camera == null) throw new MissingMethodException(trigger == null ? "FirearmController.SetTriggerPressed" : "PlayerCameraController.LateUpdate");
            var fire = AccessTools.Method(typeof(EFT.Player.FirearmController), "InitiateShot");
            if (fire == null) throw new MissingMethodException("FirearmController.InitiateShot");
            harmony.Patch(fire, prefix: new HarmonyMethod(typeof(GuardPatch).GetMethod("Prefix")));
            harmony.Patch(trigger, prefix: new HarmonyMethod(typeof(TriggerPatch).GetMethod("Prefix")));
            harmony.Patch(camera, postfix: new HarmonyMethod(typeof(HandsPatch).GetMethod("Postfix")));
            Possessed.Works = true;
        }
        catch (Exception e)
        {
            Logger.LogWarning("Your own hands always obey: " + e.Message);
        }

        try
        {
            var camera = AccessTools.Method(typeof(EFT.CameraControl.PlayerCameraController), "LateUpdate");
            if (camera == null) throw new MissingMethodException("PlayerCameraController.LateUpdate");
            harmony.Patch(camera, postfix: new HarmonyMethod(typeof(ViewPatch).GetMethod("Postfix")));
            Censor.Follows = true;
        }
        catch (Exception e)
        {
            Logger.LogWarning("Censor bars trail a little behind the view: " + e.Message);
        }

        try
        {
            var weapon = AccessTools.Method(typeof(EFT.Player.FirearmController), "SetLightsState");
            var helmet = AccessTools.Method(typeof(EFT.Player), "SwitchHeadLights");
            var beams = AccessTools.Method(typeof(TacticalComboVisualController), "UpdateBeams");
            if (weapon == null || helmet == null || beams == null) throw new MissingMethodException(weapon == null ? "FirearmController.SetLightsState" : helmet == null ? "Player.SwitchHeadLights" : "TacticalComboVisualController.UpdateBeams");
            harmony.Patch(weapon, prefix: new HarmonyMethod(typeof(BeamPatches).GetMethod("Weapon")));
            harmony.Patch(helmet, prefix: new HarmonyMethod(typeof(BeamPatches).GetMethod("Helmet")));
            harmony.Patch(beams, prefix: new HarmonyMethod(typeof(BeamPatches).GetMethod("Before")), postfix: new HarmonyMethod(typeof(BeamPatches).GetMethod("After")));
            BeamPatches.Works = true;
        }
        catch (Exception e)
        {
            Logger.LogWarning("Flashlights are not noticed, so no figure stands in their light: " + e.Message);
        }

        Logger.LogInfo("Loaded. Test key: " + TestKey.Value);
    }

    private ConfigEntry<float> Range(string section, string name, float value, float min, float max, string text) =>
        Config.Bind(section, name, value, new ConfigDescription(text, new AcceptableValueRange<float>(min, max)));
}

/// <summary>Any shot, by anyone. 2 = where it was fired from, 3 = which way.</summary>
public static class ShotPatch
{
    public static void Postfix(EFT.Player.FirearmController __instance, Vector3 __2, Vector3 __3)
    {
        // Shooting at a corpse is no fight, and must not chase it away.
        if (!WeepingCorpse.HeardShot(__2, __3) && !Visitor.HeardShot(__2, __3) && !Watcher.HeardShot(__2, __3) && !Laser.HeardShot(__2, __3) && !Burning.HeardShot(__2, __3) && !Leaner.HeardShot(__2, __3) && !Creature.HeardShot(__2, __3) && !Surrounded.HeardShot(__2, __3) && !CornerFigure.HeardShot(__2, __3) && !Mannequins.HeardShot(__2, __3) && !BeamFigure.HeardShot(__2, __3) && !LootFigure.HeardShot(__2, __3) && !ScopeFigure.HeardShot(__2, __3)) Raid.HeardShot(__2, Raid.Ready && __instance._player is { } shooter && shooter.Pointer == Raid.Player.Pointer);
        Unseen.HeardShot(__2, __3);
    }
}

/// <summary>The camera is where it will be in this frame.</summary>
public static class ViewPatch
{
    public static void Postfix() => Censor.CameraMoved();
}

public class ParanormalBehaviour : MonoBehaviour
{
    private bool _failed;

    public ParanormalBehaviour(IntPtr ptr) : base(ptr) { }

    private void Update()
    {
        Possessed.PutBack();
        Daylight.PutBack();
        Ambience.Tick();
        if (_failed) return;
        try { Director.Tick(); }
        catch (Exception e)
        {
            _failed = true;
            Plugin.Logger.LogError("Paranormal events stopped after an error: " + e);
            try { Haunts.StopAll(); }
            catch (Exception inner) { Plugin.Logger.LogError(inner); }
        }
    }

    // After the game has updated its interface.
    private void LateUpdate()
    {
        if (_failed || !Raid.Ready || FalseDeath.Dark) Censor.HideAll();
        if (_failed) return;
        LastWords.Keep();
        try { Lies.Keep(); }
        catch (Exception e)
        {
            Plugin.Logger.LogError("Paranoia: the interface tells the truth again after an error: " + e);
            try { Lies.End(); }
            catch (Exception inner) { Plugin.Logger.LogError(inner); }
        }
    }

    private void OnGUI()
    {
        if (!_failed && !FalseDeath.Dark && Plugin.ShowDread.Value && Raid.Ready) GUI.Label(new Rect(20f, 20f, 700f, 30f), Director.Status());
    }
}

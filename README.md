# paranormal-tarkivity

A horror mod for SPT 5.0.0. Raids slowly stop being normal: lamps flicker, someone knocks on a closed door, and something stands where nobody should be.

There are 47 events. What you see depends on a hidden level of **dread**, which builds up during the raid and rises when you get hurt. The higher it is, the stronger the events and the closer together they come. Eating, drinking and smoking calm you down.

Everything is for show. The mod doesn't hurt you, lock doors, block extracts, or change your profile or your real inventory.

## Content warning

- Blood, jump scares, and sudden loud sounds (when jumpscare is turned one).
- Flickering and flashing lights.
- In the event **Own hands**, your character slowly lifts their own gun towards their head. It never fires.

Every event has its own switch in the settings, and **Jump scares**, **HUD flicker** and **Blackout** can be turned off separately.

## Install

1. Download the mod zip from [Releases](https://github.com/Kreikon/paranormal-tarkivity/releases). The green **Code** button only gives you the source code.
2. Extract it into your SPT folder. You should end up with `BepInEx\plugins\Paranormal\Paranormal.dll`.
3. Start the game.

It only runs on the client. Nothing needs to be installed on the server.

To uninstall, delete `BepInEx\plugins\Paranormal`.

## Settings

Change them in the in-game settings window, or in `BepInEx\config\com.kureikon.paranormal.cfg` after the first start. The most useful ones:

| Setting | What it does |
|---|---|
| Frequency | How often events happen |
| Dread speed | How quickly dread builds up |
| Jump scares | Allows sudden loud or very close events |
| Sound volume | Volume of the mod's own sounds |
| 2. Events | Turns single events on or off |
| Test key (F10) and Test event | Triggers an event right away |
| Show dread | Shows the dread level and the time to the next event |

## Works with other mods

None of these are required.

- **Smoker**: smoking a cigarette lowers dread.
- **Dynamic Combat Music**: the ambient music here stops while combat music plays. Use version 1.2.2 or later.
- **Fika**: door events are off, because moved doors wouldn't match for other players. The mod has not been tested in co-op.

## Events

<details>
<summary>Spoilers: the full list</summary>

- **Sounds:** Footsteps, Whispers, Screams, Knocking, Voices, Radio
- **Lights and doors:** Lights, Flashlight, Doors, Void, Red night vision, Laser, Shadow
- **Blood:** Blood, Blood trail, Dripping blood, Blood rain, Red water
- **Figures:** Visitor, Window, Leaning figure, Behind the door, Figure in the corner, Figure at the screen edge, Flashlight figure, Looting figure, Scope figure, Floating figure, Burning figure, Small figure, Crawler, Ceiling crawler, Mannequins
- **Thermal and night vision:** Unseen, Surrounded
- **The dead:** Dead bodies, Weeping corpse, Censor bars, Surprise
- **The world:** Black fog, Black sky, Black hands, Puddles
- **Your mind:** Paranoia, False death, Own hands, Vanishing item

</details>

## Build from source

You need:

- Windows with [Git Bash](https://git-scm.com/downloads)
- the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- Python 3
- an SPT 5.0.0 install that has been started at least once, because BepInEx creates the files in `BepInEx\interop` on the first start

Clone the repository into a `ModSource` folder inside your SPT folder. The build script looks for the game two levels up.

```bash
cd /c/SPT        # your SPT folder
mkdir -p ModSource
git clone https://github.com/Kreikon/paranormal-tarkivity ModSource/Paranormal
cd ModSource/Paranormal
bash build.sh
```

This compiles `Paranormal.dll` and installs it to `BepInEx\plugins\Paranormal`. Use `bash build.sh check` to compile without installing.

### Sounds

The sounds are not in this repository, because most of them are cut from F.E.A.R. and are not ours to share. Without them the mod loads, but it is silent, and events that are only a sound don't happen.

To add sounds, do one of these before you build:

- put the `Sounds` folder from the released mod next to `build.sh`
- put your own `.wav` files (16-bit PCM) in a `Sounds` folder. The mod picks any file whose name starts with the word it needs, for example `whisper1.wav` or `whisper2.wav`
- run `bash build.sh sounds`, which makes a few plain ones in `Tools/GeneratedSounds`, and copy them into `Sounds`

`Tools/fear-sounds.sh` shows how the F.E.A.R. sounds were cut.

## Problems

Look for lines with `Paranormal` in `BepInEx\LogOutput.log` and include them when you [open an issue](https://github.com/Kreikon/paranormal-tarkivity/issues). If an event breaks, only that one switches off until you restart the game.

## Licence

The code is released under [CC0 1.0](LICENSE). This doesn't cover the sounds, which belong to their owners.

This is an unofficial fan project. It isn't connected to Battlestate Games or Monolith Games.

## AI Disclosure

AI has been extensively used in the codebase, nothing is generated on launch.

#!/bin/bash
# Builds Paranormal.dll and installs it with its sounds. Run it in Git Bash.
#   ./build.sh          build and install into the SPT folder two levels up
#   ./build.sh sounds   the same, and make a few plain synthesized sounds in Tools/GeneratedSounds
#   ./build.sh check    only compile, install nothing
# Sounds are taken from the Sounds folder, if there is one. Most of those in the released mod were cut by Tools/fear-sounds.sh.
# If the game is running it keeps the old version until it is restarted.
set -e
root="$(cd "$(dirname "$0")" && pwd -W)"
game="$(cd "$root/../.." && pwd -W)"
out="$game/BepInEx/plugins/Paranormal"
sdk="$(cygpath -m "$(dirname "$(command -v dotnet)")")"
csc="$(ls -d "$sdk"/sdk/10.*/Roslyn/bincore/csc.dll | sort -V | tail -1)"
ref="$(ls -d "$sdk"/packs/Microsoft.NETCore.App.Ref/10.*/ref/net10.0 | sort -V | tail -1)"
mkdir -p "$root/obj" "$out/Sounds"

compile() { # target, output, then references and sources from the arguments
  local target=$1 dll=$2; shift 2
  { printf '%s\n' "/target:$target" "/out:\"$dll\"" /nologo /noconfig /nostdlib+ /optimize+ /deterministic+ /langversion:latest /nowarn:1701
    for f in "$ref"/*.dll; do echo "/r:\"$f\""; done
    printf '"%s"\n' "$@" | sed 's#^"/r:#/r:"#'; } > "$dll.rsp"
  MSYS_NO_PATHCONV=1 dotnet exec "$csc" "@$dll.rsp"
}

if [ "$1" = sounds ]; then
  compile exe "$root/obj/MakeSounds.dll" "$root/Tools/MakeSounds.cs"
  echo '{"runtimeOptions":{"tfm":"net10.0","framework":{"name":"Microsoft.NETCore.App","version":"10.0.0"}}}' > "$root/obj/MakeSounds.runtimeconfig.json"
  dotnet "$root/obj/MakeSounds.dll" "$root/Tools/GeneratedSounds"
fi

refs=()
for name in Il2Cppmscorlib Il2CppSystem Il2CppSystem.Core UnityEngine.CoreModule UnityEngine.AudioModule UnityEngine.IMGUIModule UnityEngine.InputLegacyModule UnityEngine.PhysicsModule Comfort Comfort.Unity CoreServices Sirenix.Serialization BSG.GameSettings PlayerEnums ItemComponent.Types ItemTemplate.Types NetworkPackets RenderStack Diz.Binding Diz.Jobs Diz.Resources BitPacking UnityEngine.UI UnityEngine.UIModule Unity.TextMeshPro UnityEngine.TextRenderingModule Assembly-CSharp; do
  refs+=("/r:$game/BepInEx/interop/$name.dll")
done
for name in Il2CppInterop.Runtime Il2CppInterop.Common BepInEx.Core BepInEx.Unity.IL2CPP 0Harmony; do
  refs+=("/r:$game/BepInEx/core/$name.dll")
done
python "$root/Tools/check-names.py" "$root"
compile library "$root/obj/Paranormal.dll" "${refs[@]}" "$root"/*.cs

if [ "$1" = check ]; then echo "Compiled, not installed."; exit; fi

# Windows lets a DLL in use be moved, but not overwritten.
if [ -f "$out/Paranormal.dll" ]; then mv -f "$out/Paranormal.dll" "$root/obj/Paranormal.previous.$(date +%s).dll"; fi
cp "$root/obj/Paranormal.dll" "$out/"
if ls "$root"/Sounds/*.wav > /dev/null 2>&1; then
  cp "$root"/Sounds/*.wav "$out/Sounds/"
else
  echo "No Sounds folder here, so only the DLL was installed. Without sounds the mod is silent."
fi
echo "Installed to $out"

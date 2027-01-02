#!/usr/bin/env bash
# Usage: build.sh MANAGED_DIR MELONLOADER_DIR [OUT_DIR]
# MANAGED_DIR is the game's DQ8MR_Data/Managed folder, MELONLOADER_DIR its MelonLoader folder.
set -euo pipefail
managed=${1:?game Managed directory}
melon=${2:?MelonLoader directory}
out=${3:-.}
here=$(cd "$(dirname "$0")" && pwd)
mkdir -p "$out/ref"

# A build-only copy of the game's code with everything public, so the options page can implement the toolkit's
# ISubScreen (the same trick as the Save Manager). Never shipped.
mcs -nowarn:1701,1702 -r:"$melon/Mono.Cecil.dll" -out:"$out/ref/Publicize.exe" "$here/tools/Publicize.cs"
cp "$melon/Mono.Cecil.dll" "$out/ref/"
mono "$out/ref/Publicize.exe" "$managed/Assembly-CSharp.dll" "$out/ref/Assembly-CSharp.dll"

mcs -target:library -nostdlib -noconfig -nowarn:1701,1702 -out:"$out/MapHaacks.dll" \
  -r:"$managed/mscorlib.dll" -r:"$managed/System.dll" -r:"$managed/System.Core.dll" \
  -r:"$managed/UnityEngine.dll" -r:"$managed/UnityEngine.CoreModule.dll" \
  -r:"$managed/UnityEngine.ImageConversionModule.dll" -r:"$managed/UnityEngine.ScreenCaptureModule.dll" \
  -r:"$managed/UnityEngine.IMGUIModule.dll" -r:"$managed/UnityEngine.ParticleSystemModule.dll" -r:"$managed/UnityEngine.TextRenderingModule.dll" -r:"$managed/UnityEngine.PhysicsModule.dll" -r:"$managed/UnityEngine.AnimationModule.dll" \
  -r:"$out/ref/Assembly-CSharp.dll" \
  -r:"$melon/MelonLoader.dll" -r:"$melon/0Harmony.dll" \
  -resource:"$here/field_marks.bin",field_marks.bin -resource:"$here/patches.bin",patches.bin \
  "$here"/*.cs

#!/usr/bin/env bash
# Runs the mod's FieldPaint.cs outside the game. Usage: run.sh photo.rgba W H map.rgb|- MAPW MAPH OUT_DIR
# photo.rgba / map.rgb are raw pixel rows (from a Field_blocks PNG, and from map tiles a3..c6 at 512 px each). Never commit pictures.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd); src=$here/../../../DualScreenBridge; tmp=$(mktemp -d)
mcs -out:"$tmp/test.exe" "$src/FieldPaint.cs" "$here/Test.cs"
mono "$tmp/test.exe" "$1" "$2" "$3" "$4" "$5" "$6" "$src/field_marks.bin" "$7"

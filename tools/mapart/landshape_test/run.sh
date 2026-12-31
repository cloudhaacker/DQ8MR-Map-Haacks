#!/usr/bin/env bash
# Tries the mod's LandShape.cs outside the game on made-up land.
set -euo pipefail
here=$(cd "$(dirname "$0")" && pwd); tmp=$(mktemp -d)
mcs -nowarn:649 -out:"$tmp/test.exe" "$here/../../../DualScreenBridge/LandShape.cs" "$here/Test.cs"
mono "$tmp/test.exe"

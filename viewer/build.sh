#!/bin/sh
# Builds DualScreenViewer.exe (Windows, .NET Framework 4.x, which ships with Windows 10 and 11) with Mono's compiler.
set -e
cd "$(dirname "$0")"
mkdir -p out
mcs -target:winexe -sdk:4.5 -optimize+ -out:out/DualScreenViewer.exe \
  -r:System.dll -r:System.Drawing.dll -r:System.Windows.Forms.dll DualScreenViewer.cs
echo "built out/DualScreenViewer.exe"

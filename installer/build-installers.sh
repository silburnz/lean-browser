#!/bin/bash
# Builds both editions and their NSIS installers. Usage: installer/build-installers.sh 0.4.0
set -e
VER=${1:-0.4.0}
ROOT=$(cd "$(dirname "$0")/.." && pwd)
cd "$ROOT/src/LeanBrowser.App"
for e in Standard Total; do
  echo "== build $e"
  dotnet build -c Release -p:Edition=$e --no-incremental -v q -nologo 2>&1 | grep -E ' error ' | sort -u || true
  S=bin/Release/net48/win-x86
  test -f $S/LeanBrowser.exe
  d="$ROOT/release/editions/$e"; rm -rf "$d"; mkdir -p "$d/locales"
  ( cd $S && find . -type f ! -name '*.pdb' ! -name '*.xml' ! -path './locales/*' -print0 | xargs -0 -I{} cp --parents {} "$d/" )
  cp $S/locales/en-GB.pak $S/locales/en-US.pak "$d/locales/"
  cp lean-browser.ico "$d/"
  rm -f "$d/CefSharp.BrowserSubprocess.exe"
done
mkdir -p "$ROOT/release/installers"
cd "$ROOT/installer"
for e in Standard Total; do
  echo "== makensis $e"
  makensis -V2 -DEDITION=$e -DVER=$VER -DSRC="$ROOT/release/editions/$e" -DOUTDIR="$ROOT/release/installers" leanbrowser.nsi
done
ls -l "$ROOT/release/installers"

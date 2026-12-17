#!/bin/bash
# Builds both editions and their NSIS installers. Usage: installer/build-installers.sh 0.4.0
set -e
VER=${1:-0.4.0}
ROOT=$(cd "$(dirname "$0")/.." && pwd)
STAMP=$(date +%Y%m%d-%H%M%S)
cd "$ROOT/src/LeanBrowser.App"
for e in Standard Total; do
  echo "== build $e"
  dotnet build -c Release -p:Edition=$e --no-incremental -v q -nologo 2>&1 | grep -E ' error ' | sort -u || true
  S=bin/Release/net48/win-x64
  test -f $S/LeanBrowser.exe
  test -f $S/LeanBrowser.IeHost.exe
  d="$ROOT/release/editions/$e"
  # Never lose an older build: move the previous edition folder into release-archive/<its version>/ first.
  if [ -d "$d" ]; then
    OLDV=$(cat "$d/.version" 2>/dev/null || echo "before-$VER-$(date +%Y%m%d-%H%M%S)")
    A="$ROOT/release-archive/$OLDV/editions/$e"
    if [ -e "$A" ]; then A="$A-$(date +%Y%m%d-%H%M%S)"; fi
    mkdir -p "$(dirname "$A")"; mv "$d" "$A"; echo "archived previous $e build to $A"
  fi
  mkdir -p "$d/locales"
  ( cd $S && find . -type f ! -name '*.pdb' ! -name '*.xml' ! -path './locales/*' -print0 | xargs -0 -I{} cp --parents {} "$d/" )
  cp $S/locales/en-GB.pak $S/locales/en-US.pak "$d/locales/"
  cp lean-browser.ico "$d/"
  test ! -e "$d/CefSharp.BrowserSubprocess.exe" || mv "$d/CefSharp.BrowserSubprocess.exe" "$ROOT/release-archive/"
  echo "$VER" > "$d/.version"
done
mkdir -p "$ROOT/release/installers"
cd "$ROOT/installer"
for e in Standard Total; do
  echo "== makensis $e"
  for f in "$ROOT/release/installers/LeanBrowser-Setup-$VER.exe" "$ROOT/release/installers/LeanBrowserTotal-Setup-$VER.exe"; do
    if [ -e "$f" ] && [ "$e" = Standard ]; then R="$ROOT/release-archive/$VER/replaced-$STAMP"; mkdir -p "$R"; cp -a "$f" "$R/"; echo "archived existing $f to $R"; fi
  done
  makensis -V2 -DEDITION=$e -DVER=$VER -DSRC="$ROOT/release/editions/$e" -DOUTDIR="$ROOT/release/installers" leanbrowser.nsi
done
ls -l "$ROOT/release/installers"

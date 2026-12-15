#!/usr/bin/env bash
# Unit tests, Release build, then release/LeanBrowser-<ver>/ + zip (no pdb/xml, en-GB/en-US locales only).
set -euo pipefail
cd "$(dirname "$0")"
VER=0.2.0
( cd src/LeanBrowser.Tests && dotnet run -c Release -f net10.0 )
( cd src/LeanBrowser.App && dotnet build -c Release )
S=src/LeanBrowser.App/bin/Release/net48/win-x86
R=release/LeanBrowser-$VER
rm -rf release && mkdir -p "$R/locales"
( cd "$S" && find . -type f ! -name '*.pdb' ! -name '*.xml' ! -path './locales/*' -print0 | xargs -0 -I{} cp --parents {} "$OLDPWD/$R/" )
cp "$S/locales/en-GB.pak" "$S/locales/en-US.pak" "$R/locales/"
( cd release && python3 -c "import shutil,sys; shutil.make_archive(sys.argv[1], 'zip', '.', sys.argv[1])" "LeanBrowser-$VER" )
du -sh "$R" release/*.zip

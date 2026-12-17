#!/usr/bin/env bash
# Full build: lbadblock (Brave adblock-rust) for Linux tests + 32-bit Windows, scriptlet resources, unit tests, app,
# then release/LeanBrowser-<ver>/ (no pdb/xml, en-GB/en-US locales only) + 7z split into parts of 23,000,000 bytes (under 24,000,000) + update archive.
# Needs: rustup with target x86_64-pc-windows-gnu, gcc-mingw-w64-x86-64, p7zip-full, node, dotnet.
set -euo pipefail
cd "$(dirname "$0")"
VER=0.4.0
PREV=0.3.1
export PATH="$HOME/.cargo/bin:$PATH"
WORK=/workspace/lean-browser-work/res

# 1. Brave's adblock-rust wrapper
# 0.6.0+: the app is 64-bit, so the Windows DLL is x86_64 (needs rustup target x86_64-pc-windows-gnu + gcc-mingw-w64-x86-64)
( cd native/lbadblock && cargo build --release && cargo build --release --target x86_64-pc-windows-gnu --lib )
cp native/lbadblock/target/x86_64-pc-windows-gnu/release/lbadblock.dll src/LeanBrowser.App/native64/lbadblock.dll

# 2. Scriptlet + redirect resources (uBlock Origin + Brave), adblock-rust Resource JSON
mkdir -p "$WORK"
[ -d "$WORK/uBlock" ] || git clone -q --depth 1 https://github.com/gorhill/uBlock.git "$WORK/uBlock"
[ -d "$WORK/adblock-resources" ] || git clone -q --depth 1 https://github.com/brave/adblock-resources.git "$WORK/adblock-resources"
mkdir -p src/LeanBrowser.App/adblock
node native/gen-resources.mjs "$WORK/uBlock" "$WORK/adblock-resources" src/LeanBrowser.App/adblock/adblock-resources.json

# 3. Unit tests (the Linux build of the same crate stands in for lbadblock.dll), then the app
( cd src/LeanBrowser.Tests && dotnet build -c Release -f net10.0 -v q -nologo \
  && cp ../../native/lbadblock/target/release/liblbadblock.so bin/Release/net10.0/lbadblock.dll \
  && dotnet bin/Release/net10.0/LeanBrowser.Tests.dll | tail -3 )
( cd src/LeanBrowser.App && dotnet build -c Release -v q -nologo )

# 4. Package
S=src/LeanBrowser.App/bin/Release/net48/win-x64
R=release/LeanBrowser-$VER
# never delete earlier outputs: anything already there for this version is moved to release-archive/ first
for old in "$R" release/split/LeanBrowser-$VER.7z.* release/LeanBrowser-$VER-update*; do
  [ -e "$old" ] || continue; A="release-archive/$VER/replaced-$(date +%Y%m%d-%H%M%S)"; mkdir -p "$A"; mv "$old" "$A/"
done
mkdir -p "$R/locales" release/split
( cd "$S" && find . -type f ! -name '*.pdb' ! -name '*.xml' ! -path './locales/*' -print0 | xargs -0 -I{} cp --parents {} "$OLDPWD/$R/" )
cp "$S/locales/en-GB.pak" "$S/locales/en-US.pak" "$R/locales/"
( cd release && 7z a -t7z -mx=9 -v23000000b "split/LeanBrowser-$VER.7z" "LeanBrowser-$VER" > /dev/null )

# 5. Update archive: only files that differ from the previous release folder (drop over LeanBrowser-$PREV)
if [ -d "release/LeanBrowser-$PREV" ]; then
  CHANGED=$(cd "$R" && find . -type f | while read -r f; do cmp -s "$f" "../LeanBrowser-$PREV/$f" || echo "$f"; done)
  echo "$CHANGED" | sed 's#^\./##' > "release/LeanBrowser-$VER-update-files.txt"
  ( cd "$R" && echo "$CHANGED" | xargs 7z a -t7z -mx=9 "../LeanBrowser-$VER-update.7z" > /dev/null )
fi
du -sh "$R"; ls -la release/split release/*.7z 2>/dev/null || true

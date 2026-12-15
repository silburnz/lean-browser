#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
( cd src/LeanBrowser.Tests && dotnet run -c Release -f net10.0 )
( cd src/LeanBrowser.App && dotnet build -c Release )
echo "Built: src/LeanBrowser.App/bin/Release/net48/"

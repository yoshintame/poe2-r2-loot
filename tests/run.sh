#!/usr/bin/env bash
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
script="${SCRIPT:-$here/../PoE2-R2-Loot.ps1}"
filter="${1:-}"

if ! command -v mcs >/dev/null || ! command -v pwsh >/dev/null; then
  exec nix shell nixpkgs#mono nixpkgs#powershell -c "${BASH_SOURCE[0]}" "$@"
fi

work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

cim_url=https://api.nuget.org/v3-flatcontainer/microsoft.management.infrastructure/3.0.0/microsoft.management.infrastructure.3.0.0.nupkg
cim_sha=bd5a6b8baf5985de61f01ef03fdb240ec817e55ed3b0a237f722d78d65eab272
curl -sSLf -o "$work/cim.nupkg" "$cim_url"
echo "$cim_sha  $work/cim.nupkg" | shasum -a 256 -c - >/dev/null
unzip -qj "$work/cim.nupkg" 'ref/net451/*.dll' -d "$work/cim"

pwsh -NoProfile -File "$here/extract.ps1" -Script "$script" -Out "$work/Source.cs"

api="$(dirname "$(dirname "$(readlink -f "$(command -v mono)")")")/lib/mono/4.8-api"
csc -nologo -noconfig -nostdlib -langversion:5 -target:library -out:"$work/real.dll" \
  -r:"$api/mscorlib.dll" -r:"$api/System.dll" -r:"$work/cim/Microsoft.Management.Infrastructure.dll" "$work/Source.cs"
echo "PASS  C# 5 build against .NET Framework 4.8 and the real CIM reference assembly"

mcs -nologo -langversion:5 -debug -r:System.Core -out:"$work/EngineTests.exe" "$work/Source.cs" "$here/FakeCim.cs" "$here/EngineTests.cs"

status=0
if [ "$filter" != script ]; then mono --debug "$work/EngineTests.exe" "$filter" || status=1; fi
if [ -z "$filter" ] || [ "$filter" = script ]; then
  pwsh -NoProfile -File "$here/ScriptTests.ps1" -Script "$script" -Assembly "$work/EngineTests.exe" || status=1
fi
exit $status

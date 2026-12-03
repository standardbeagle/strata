#!/usr/bin/env bash
# Dry-runs a release's versioning without a tag: packs every library and builds the PowerShell
# module with MinVerVersionOverride=<version> (what tag v<version> would give MinVer), then checks
# every .nupkg carries <version> and the module manifest the matching ModuleVersion/Prerelease.
# With pwsh on PATH it also packs the module as the Gallery would (New-StrataModulePackage.ps1).
#
#   scripts/check-release-version.sh 1.0.0         # stable: no Prerelease in the manifest
#   scripts/check-release-version.sh 1.0.0-rc.1    # prerelease: Prerelease = 'rc1'
#
# Nothing is published. Output goes to ./artifacts/version-check/<version>.
set -euo pipefail

version="${1:?usage: $0 <version, e.g. 1.0.0 or 1.0.0-rc.1>}"
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
OUT="$ROOT/artifacts/version-check/$version"
rm -rf "$OUT"
mkdir -p "$OUT"

core="${version%%-*}"
label=""
if [[ "$version" == *-* ]]; then
  label="${version#*-}"
  label="${label//[^A-Za-z0-9]/}"
fi

fail() { echo "FAIL: $*" >&2; exit 1; }

echo "== pack with MinVerVersionOverride=$version"
dotnet pack "$ROOT/Strata.sln" -c Release -p:MinVerVersionOverride="$version" -o "$OUT/nupkg"

expected=$(grep -l '<IsPackable>true</IsPackable>' "$ROOT"/src/*/*.csproj | wc -l)
mapfile -t packages < <(cd "$OUT/nupkg" && ls -1 ./*.nupkg | sed 's|^\./||')
echo "packages (${#packages[@]}, expected $expected):"
printf '  %s\n' "${packages[@]}"
[[ ${#packages[@]} -eq $expected ]] || fail "expected $expected packages, got ${#packages[@]}"
for p in "${packages[@]}"; do
  [[ "$p" == StandardBeagle.Strata.*".$version.nupkg" ]] || fail "$p does not carry version $version"
done
[[ -n "$(ls "$OUT"/nupkg/*."$version".snupkg 2>/dev/null)" ]] || fail "no symbol packages for $version"

echo "== module manifest"
# dotnet pack skips projects that are not packable, so the module is built on its own.
dotnet build "$ROOT/src/Strata.PowerShell/Strata.PowerShell.csproj" -c Release -p:MinVerVersionOverride="$version"
psd1="$ROOT/src/Strata.PowerShell/bin/Release/net8.0/Strata.PowerShell.psd1"
[[ -f "$psd1" ]] || fail "$psd1 was not built"
grep -q "ModuleVersion        = '$core'" "$psd1" || fail "ModuleVersion is not '$core': $(grep ModuleVersion "$psd1")"
if [[ -n "$label" ]]; then
  grep -q "^ *Prerelease = '$label'" "$psd1" || fail "Prerelease is not '$label'"
else
  if grep -q "^ *Prerelease = " "$psd1"; then fail "a stable version must not set Prerelease"; fi
fi
grep -E "ModuleVersion|Prerelease" "$psd1"

if command -v pwsh >/dev/null; then
  echo "== module package"
  mkdir -p "$OUT/module"
  cp -r "$ROOT/src/Strata.PowerShell/bin/Release/net8.0" "$OUT/module/Strata.PowerShell"
  pwsh -NoProfile -NonInteractive -File "$ROOT/scripts/New-StrataModulePackage.ps1" \
    -ModulePath "$OUT/module/Strata.PowerShell" -OutputPath "$OUT/psgallery" >/dev/null
  want="Strata.PowerShell.$core${label:+-$label}.nupkg"
  [[ -f "$OUT/psgallery/$want" ]] || fail "expected $want, got: $(ls "$OUT/psgallery")"
  echo "  $want"
else
  echo "(pwsh not on PATH: skipped the Gallery package check)"
fi

echo "OK: $version"

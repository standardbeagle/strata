# Contributing to Strata

Thanks for helping. Bug reports, fixes and focused features are all welcome; for a larger change,
open an issue first so the design can be agreed before the code.

## Build and test

Strata needs the .NET SDK pinned in `global.json` (it rolls forward to a newer feature band).
Libraries target `net8.0;net10.0`; tests and samples target `net10.0`.

```bash
dotnet restore Strata.sln
dotnet build Strata.sln -c Release
dotnet test Strata.sln -c Release
dotnet pack Strata.sln -c Release -o ./artifacts     # NuGet packages (version from git tags, MinVer)
```

The PowerShell module (`src/Strata.PowerShell`, PowerShell 7.4+):

```bash
dotnet build src/Strata.PowerShell/Strata.PowerShell.csproj -c Release
pwsh -NoProfile -File scripts/Test-StrataModule.ps1 -ModulePath src/Strata.PowerShell/bin/Release/net8.0
```

`scripts/check-release-version.sh 1.0.0-rc.1` dry-runs a release's versioning (packages and module
manifest) without a tag. `scripts/pack-local.sh` packs into `./local-feed` for sibling repos.

The build treats warnings as errors and runs the trim/AOT analyzers on every library: keep new
code AOT-clean (no unbounded reflection, no `dynamic`).

## Conventions

- **Conventional commits**: `feat:`, `fix:`, `perf:`, `docs:`, `chore:`, `test:`, `refactor:`,
  with an optional scope (`fix(css): ...`). Mark breaking changes with `!` and say what breaks.
- **One coherent change per commit**, green when committed: it builds and all tests pass, with no
  exceptions for failures that were there before.
- **CHANGELOG**: add a line under `## [Unreleased]` in `CHANGELOG.md` for anything a consumer would
  notice (Keep a Changelog sections: Added, Changed, Fixed, Removed).
- **Tests** come with the change: a fix carries a test that failed before it.
- **Style** follows `.editorconfig` (file-scoped namespaces, braces always); the build enforces it.
- Before committing, review the diff for debug code, secrets and build output.

## Pull requests

Open the PR against `main`. CI builds and tests on Linux, Windows and macOS, packs, publishes a
Native AOT sample and smoke-tests the PowerShell module on PowerShell 7.4, 7.5 and 7.6; it must be
green before review.

## Releases

Maintainers release by pushing a `v<version>` tag (`v1.0.0`, `v1.0.0-rc.1`); `publish.yml` packs
and pushes to NuGet and the PowerShell Gallery. Contributors never tag.

## Security

Report vulnerabilities privately; see [SECURITY.md](SECURITY.md).

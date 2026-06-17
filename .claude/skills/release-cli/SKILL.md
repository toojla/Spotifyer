---
name: release-cli
description: Cut a new versioned release of the Spotifyer CLI global tool — bump the <Version> in Spotifyer.Cli.csproj, pack the nupkg, and print the install/update commands. Use when the user wants to release, publish, version-bump, or repackage the `spotifyer` CLI tool.
---

# Release the Spotifyer CLI global tool

Goal: bump the version, produce a fresh `.nupkg`, and tell the user how to install/update it. Do **not** install the tool yourself — packing is the skill's job; installing is the user's choice.

The version lives in `<Version>` inside `src/Spotifyer.Cli/Spotifyer.Cli.csproj`. The pack output goes to `src/Spotifyer.Cli/nupkg/` (already gitignored).

## Steps

1. **Determine the target version.**
   - Read the current `<Version>` from `src/Spotifyer.Cli/Spotifyer.Cli.csproj`.
   - If the user gave an explicit version in the skill arguments (e.g. `release-cli 1.2.0`), use it.
   - Otherwise, propose the next version and ask which bump they want (semver `MAJOR.MINOR.PATCH`):
     - **patch** (bug fixes) — e.g. `1.0.0` → `1.0.1`
     - **minor** (new commands/options, backward compatible) — e.g. `1.0.0` → `1.1.0`
     - **major** (breaking changes) — e.g. `1.0.0` → `2.0.0`
   - Validate the new version is well-formed and strictly greater than the current one. If not, stop and tell the user.

2. **Update the csproj.** Edit `<Version>` to the new value (this is the only place to change — it drives both the package version and the install/update commands).

3. **Pack.** Run from the repo root:
   ```powershell
   dotnet pack src/Spotifyer.Cli -c Release
   ```
   Confirm `src/Spotifyer.Cli/nupkg/Spotifyer.Cli.<new-version>.nupkg` now exists. If the build fails, surface the error and stop — do not report success.

4. **Remind the user how to install/update.** Print these, substituting the actual new version where helpful:
   ```powershell
   # First-time install:
   dotnet tool install --global --add-source src/Spotifyer.Cli/nupkg Spotifyer.Cli

   # Upgrade an existing install (after a new release):
   dotnet tool update  --global --add-source src/Spotifyer.Cli/nupkg Spotifyer.Cli

   # Verify:
   spotifyer config
   ```
   Mention that `update` is for an already-installed tool and `install` is for the first time, and that the command name is `spotifyer`. Uninstall is `dotnet tool uninstall --global Spotifyer.Cli`.

## Notes
- Old `.nupkg` files accumulate in `nupkg/`; `--add-source` resolves the highest version, so leaving them is harmless. Delete them if the user wants a clean folder.
- This repo is not a git repo, so there's nothing to commit/tag. If that changes, consider tagging the release after packing.

---
name: release-cli
description: Cut a new versioned release of the Spotifyer CLI global tool — bump the <Version> in Spotifyer.Cli.csproj, verify it packs, and open the PR that lets the release-cli GitHub workflow publish the nupkg as a GitHub Release. Use when the user wants to release, publish, version-bump, or repackage the `spotifyer` CLI tool.
---

# Release the Spotifyer CLI global tool

Goal: bump the version, prove it still packs, and get that bump onto `main` so the **`release-cli`
workflow** can publish the `.nupkg` as a GitHub Release. Do **not** install the tool yourself and do
**not** merge the PR — those are the user's calls.

The version lives in `<Version>` inside `src/Spotifyer.Cli/Spotifyer.Cli.csproj`. It is the single
source of both the package version and the release tag (`v<version>`). Local pack output goes to
`src/Spotifyer.Cli/nupkg/` (gitignored) and is only ever a local smoke test — the artifact users
install comes from the workflow.

## Steps

1. **Determine the target version.**
   - Read the current `<Version>` from `src/Spotifyer.Cli/Spotifyer.Cli.csproj`.
   - If the user gave an explicit version in the skill arguments (e.g. `release-cli 1.2.0`), use it.
   - Otherwise, propose the next version and ask which bump they want (semver `MAJOR.MINOR.PATCH`):
     - **patch** (bug fixes) — e.g. `1.0.0` → `1.0.1`
     - **minor** (new commands/options, backward compatible) — e.g. `1.0.0` → `1.1.0`
     - **major** (breaking changes) — e.g. `1.0.0` → `2.0.0`
   - Validate the new version is well-formed and strictly greater than the current one. If not, stop
     and tell the user.
   - Also check the tag is free: `gh release view v<new-version>`. If it already exists, pick a higher
     version — the workflow refuses to re-release an existing tag.

2. **Update the csproj.** Edit `<Version>` to the new value. This is the only place to change it.

3. **Verify it packs.** Run from the repo root:
   ```powershell
   dotnet pack src/Spotifyer.Cli -c Release
   ```
   Confirm `src/Spotifyer.Cli/nupkg/Spotifyer.Cli.<new-version>.nupkg` now exists. If the build fails,
   surface the error and stop — do not report success.

4. **Get the bump onto `main` via a PR** (this repo's convention — never push to `main`):
   ```powershell
   git checkout -b release/cli-v<new-version>
   git commit -am "Release CLI v<new-version>"
   git push -u origin release/cli-v<new-version>
   gh pr create --fill
   ```
   Then tell the user to merge it. The release cannot happen before that — the workflow tags whatever
   commit is on `main`.

5. **Point them at the release step.** Once merged:
   ```powershell
   gh workflow run release-cli.yml
   gh run watch          # or watch it in the Actions tab
   ```
   The workflow builds, tests, packs, publishes the release tagged `v<new-version>` with the `.nupkg`
   attached, and then deletes all but the four newest releases (and their tags).

6. **Remind the user how to install/update** once the release is live:
   ```powershell
   $dir = Join-Path $env:TEMP 'spotifyer-cli'
   New-Item -ItemType Directory -Force $dir | Out-Null
   gh release download --repo toojla/Spotifyer --pattern '*.nupkg' --dir $dir --clobber

   dotnet tool install --global --add-source $dir Spotifyer.Cli   # first time
   dotnet tool update  --global --add-source $dir Spotifyer.Cli   # already installed

   spotifyer config                                               # verify
   ```
   The command name is `spotifyer`. Uninstall is `dotnet tool uninstall --global Spotifyer.Cli`.

## Notes

- The repo is public, so release assets download anonymously — `gh` is a convenience, not a
  requirement, and the `browser_download_url` from the releases API can be handed to anyone.
- Old `.nupkg` files accumulate in the local `nupkg/` folder; `--add-source` resolves the highest
  version, so leaving them is harmless. Delete them if the user wants a clean folder.
- Release *retention* is capped in the workflow (`KEEP_RELEASES`, currently 4). Bumping that number is
  a one-line change in `.github/workflows/release-cli.yml`.
- Only steps 1–4 are yours. Merging and running the workflow belong to the user.

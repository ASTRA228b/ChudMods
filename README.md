# ChudMods

<img src="Assets/chudgpt-logo.png" width="72" alt="ChudAI logo" />

A Windows mod manager for Gorilla Tag, by ChudAI.

**0.0.1 Alpha. Bugs are possible.** This is an early public build, not a guarantee that every mod works with the current game.

[Download](https://github.com/ASTRA228b/ChudMods/releases/latest) · [Browse mods](https://chudgpt-landing.vercel.app/chudmods) · [Website](https://chudgpt-landing.vercel.app/chudmods/download)

## Use it

1. Download the Windows x64 ZIP from Releases.
2. Extract the entire ZIP into its own folder and open `ChudMods.exe`. The .NET runtime is included.
3. Check the detected Gorilla Tag folder under Tools & settings.
4. Close Gorilla Tag, pick your mods and versions, and review the install selection.

Turn on Beta releases to see development versions. Release notes follow the version you select.

The app is unsigned. This portable release does not register the `chudmods://` browser protocol; the optional source-built installer does.

## Included

- Compact checkbox mod list, search, categories and version selection.
- Official catalog entries for ChudOS, ChudPad, ChudCast, Experimental and upstream BepInEx.
- Version-specific formatted release notes and checksummed downloads.
- Managed installs, enable/disable, remove, repair and recovery journals.
- Profiles, configuration editing, duplicate filename checks and cached packages.
- Dark/light themes and an accent color.
- Packaging CLI and a static assembly inspector that does not load submitted assemblies.

Existing unmanaged files are not overwritten or silently adopted. Vanilla profiles only disable managed plugins. A dependency chain is installed one package at a time; an error can leave earlier successfully installed dependencies in place. Recovery is per package, not one transaction for the whole batch.

## Build

Install the .NET 9 SDK on Windows, then:

```powershell
dotnet build ChudMods.sln -c Release
dotnet run --project tests/ChudMods.Tests -c Release
powershell -File tools/build-windows.ps1
```

The portable output is in `artifacts/desktop`. Inno Setup 6 is optional for building the per-user installer. Build projects into separate output directories; the CLI and desktop executable names differ only in capitalization.

## Publishing and review

The hosted catalog and creator tools are part of the existing ChudAI website, maintained separately. Community uploads require server-side quarantine, a configured scanner and human review. A clean scan cannot guarantee safety. The scanner workflow is opt-in through repository configuration; unreviewed uploads do not become public automatically.

Game compatibility is unknown unless explicitly recorded for a release. GitHub publication dates and publisher badges are not compatibility or safety certificates. ChudMods is independent of Another Axiom.

## Credits

The compact checkbox selection and install/update workflow takes inspiration from [Monke Mod Manager](https://github.com/burritosoftware/MonkeModManager). Its source was studied for interface behavior; its implementation was not copied into this project. Mods retain their own authors and licenses. The ChudAI logo is included for this project's branding.

# Fast Actions

[![CI](https://github.com/Luttik/fast-action/actions/workflows/ci.yml/badge.svg)](https://github.com/Luttik/fast-action/actions/workflows/ci.yml)
[![Release](https://github.com/Luttik/fast-action/actions/workflows/release.yml/badge.svg)](https://github.com/Luttik/fast-action/actions/workflows/release.yml)

A PowerToys-inspired Windows keyboard overlay. Press a global hotkey to open a QWERTY-aligned action grid. Keys and clicks run shell commands or open nested grids.

<p align="center">
  <img src="docs/screenshots/overlay-4x4.png" alt="Fast Actions overlay, 4×4 grid" width="420" />
</p>

<p align="center">
  <img src="docs/screenshots/overlay-3x3.png" alt="3×3 overlay starting at Q" width="280" />
  &nbsp;
  <img src="docs/screenshots/overlay-settings.png" alt="Overlay settings pane" width="420" />
</p>

<p align="center">
  <img src="docs/screenshots/overlay-tile-edit.png" alt="Shortcut editor next to the grid" width="620" />
</p>

## Requirements

- Windows 10 1809+ / Windows 11
- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- Windows App SDK runtime (bundled via self-contained build)

## Install

```powershell
winget install Luttik.FastAction
```

Update later with `winget upgrade Luttik.FastAction`. Or download the latest `FastActionSetup-*.exe` from [Releases](https://github.com/Luttik/fast-action/releases) and run it — it's a normal machine-wide installer (via Inno Setup; requires admin) with a Start Menu shortcut, per-user startup registration (`HKCU\...\Run`), and a clean uninstaller. No separate .NET or Windows App SDK runtime install is required; the app is self-contained.

## Run from source

You can also build and run the unpackaged app directly.

```powershell
cd c:\workspace\fast-action
.\run.ps1
```

Or double-click / run `run.cmd`. Options:

```powershell
.\run.ps1            # Debug build + launch
.\run.ps1 -Release   # Release build + launch
.\run.ps1 -NoBuild   # Launch last build only
```

Manual equivalent:

```powershell
dotnet build src\FastAction\FastAction.csproj -c Debug -p:Platform=x64
dotnet run --project src\FastAction\FastAction.csproj -c Debug -p:Platform=x64
```

The app starts in the system tray. Starting it a second time just opens the overlay of the running copy. Default hotkey: **Win+Shift+Space**; change it in the overlay settings (registered via a low-level keyboard hook so Win combinations work reliably).

## Tray menu

Left-click the tray icon to open the overlay. Right-click it for the menu. Both the icon and the menu follow the light or dark mode of Windows.

- **Open overlay** — show the root grid
- **Settings** — show the overlay with the layout/appearance pane open
- **Open config folder** — `%LOCALAPPDATA%\FastAction` (the Store version uses its own app data folder)
- **Reload config** — re-read `config.yaml`
- **Start with Windows** — toggle launching automatically at sign-in (checked by default)
- **Exit**

## Config

On first launch the app copies an example config to:

`%LOCALAPPDATA%\FastAction\config.yaml`

Edits are watched and reloaded live. If the file has an error, the app tells you, keeps running on the last good config (or the default grid at startup), and copies your file to `config.invalid-<timestamp>.yaml` before saving anything over it.

`runOnStartup` (default `true`) is applied via a per-user `HKCU\...\CurrentVersion\Run` registry entry. The installer writes that entry so silent installs (including WinGet) register startup even before the first launch; the running app then keeps the same value pointed at the current exe and in sync with this setting — on every launch, when you flip **Start with Windows** in the tray menu, or when you edit the config directly.

### Schema

```yaml
hotkey:
  modifiers: [Win, Shift]   # Win, Ctrl, Alt, Shift
  key: Space                # Space, Tab, Enter, Esc, A–Z, 0–9, F1–F12
rootGridId: home
editOnRightClick: true      # right-click a tile to edit or clear it
runOnStartup: true          # launch automatically at Windows sign-in
layout:
  startKey: "1"             # top-left key of the overlay grid
  columns: 4                # 1–10
  rows: 4                   # 1–4
appearance:
  theme: system             # system | light | dark
  tileSize: 88              # 72 | 88 | 112
  cornerRadius: 12          # 4 | 12 | 22
  tileBackground: true      # faint fill behind every tile
  acrylic: true             # Windows Terminal-style frosted glass
  opacity: 80               # 20–100 (higher = more solid), only with acrylic
  acrylicBlur: standard     # standard | soft
grids:
  - id: home
    title: Home
    items:
      - key: Q              # Must be one of Q–P / A–L / Z–M
        name: Notepad
        icon:
          type: app         # app | lucide | svg
          path: notepad.exe
        action:
          type: shell       # shell | grid | hotkey
          command: notepad.exe
          args: []          # optional
          workingDirectory: # optional
      - key: W
        name: Windows
        icon:
          type: lucide
          name: wrench      # Assets/Icons/lucide/{name}.svg
          color: orange     # auto | white | slate | blue | green | amber | orange | pink | purple | red
        action:
          type: grid
          gridId: windows
      - key: E
        name: Explorer
        icon:
          type: lucide
          name: folder
        action:
          type: hotkey
          modifiers: [Win]
          key: E
      - key: R
        name: Custom SVG
        icon:
          type: svg
          path: icons/my.svg  # relative to config folder, or absolute
        action:
          type: shell
          command: powershell
          args: [-NoProfile, -Command, "Write-Host hi"]
```

### Keyboard layout

The overlay is a rectangular slice of the US QWERTY map. `layout.startKey` is the top-left key; `columns` and `rows` size the slice. The default (`startKey: "1"`, 4×4) matches the original grid:

|     |     |     |     |
| --- | --- | --- | --- |
| 1   | 2   | 3   | 4   |
| Q   | W   | E   | R   |
| A   | S   | D   | F   |
| Z   | X   | C   | V   |

`startKey: Q` with 3×3 is the letter core (`Q W E` / `A S D` / `Z X C`). Keys outside the current slice stay in `config.yaml` and come back if you enlarge the grid later.

The gear on the overlay, `/` or `?` opens the settings, which write these values live. The acrylic settings toggle Desktop Acrylic, set the opacity (20–100, like Windows Terminal), and choose standard or soft blur. While settings are open, click a tile to edit that shortcut; otherwise right-click it. **Lucide color** tints that tile’s stroke icon (`icon.color`). Empty slots stay blank. The editor opens next to the grid. Esc closes the editor without saving, or else the overlay. Clicking outside the app closes both. Backspace pops a nested grid.

Values with colons (protocol handlers like `ms-settings:`) must be quoted in YAML:

```yaml
command: "ms-settings:"
```


| Type     | Fields                         | Notes                                      |
| -------- | ------------------------------ | ------------------------------------------ |
| `app`    | `path`                         | `.exe` / `.lnk`; icon extracted via Shell  |
| `lucide` | `name`, optional `color`       | Full Lucide set under `Assets/Icons/lucide/` (e.g. `wrench`, `file`). `color` is a palette id (`auto`, `blue`, `orange`, …); pick it in the shortcut editor. |
| `svg`    | `path`                         | Custom SVG on disk                         |

Browse names at [lucide.dev/icons](https://lucide.dev/icons). To refresh the bundled set:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\sync_lucide_icons.ps1
```

### Regenerating the app icon / brand assets

`AppIcon.ico`, the tray icon, and the Windows Store-style logos (`StoreLogo.png`, `Square44x44Logo.*`, `SplashScreen.*`, etc.) are all generated from the source marks in `src/FastAction/Assets/Brand/`. After changing a `mark-*.png`, regenerate everything with:

```powershell
pip install -r scripts/requirements.txt
python scripts/build_icons.py
```

## Project layout

```
src/FastAction/          WinUI 3 unpackaged tray app
  Overlay/               Acrylic keyboard grid overlay + settings
  Services/              Config, hotkey, actions, icons, theme
  Models/                YAML models + QWERTY layout
  Assets/config.example.yaml   shipped first-run template
src/FastAction.Tests/    Unit tests for config, arguments, hotkeys, layout (no WinUI)
docs/overlay-mock/       HTML mock used to maintain README screenshots
docs/screenshots/        PNG stills embedded in this README
.cursor/skills/readme-screenshots/  How to regenerate those stills
```

## Releases & distribution

Releases are cut by pushing a `v*.*.*` tag. Two ways that happens:

- **Automatically**: [.github/workflows/version-bump.yml](.github/workflows/version-bump.yml) bumps the minor version (`X.Y.Z` -> `X.(Y+1).0`), pushes a new tag, and starts the release workflow every time a PR is merged into `main`.
- **Manually**, e.g. for a patch release:
  ```powershell
  git tag v1.2.3
  git push origin v1.2.3
  ```

Either way, [.github/workflows/release.yml](.github/workflows/release.yml) runs on that tag and:

1. Publishes a self-contained Release build (`dotnet publish`, currently `win-x64`; other `Platforms` in the csproj can be added to the build matrix later).
2. Compiles it into `FastActionSetup-<version>-x64.exe` with [Inno Setup](https://jrsoftware.org/isinfo.php) (`installer/FastAction.iss`) — a normal Windows installer with a Start Menu shortcut, per-user `HKCU\...\Run` startup registration, and a proper uninstaller.
3. Publishes a GitHub Release with that installer attached and auto-generated release notes.
4. Opens a PR against the [WinGet Community Repository](https://github.com/microsoft/winget-pkgs) (via [winget-releaser](https://github.com/vedantmgoyal9/winget-releaser)) so `winget install Luttik.FastAction` picks up the new version automatically.

(The WinGet step lives in the same workflow rather than triggering off `release: published`, because GitHub Actions doesn't fire other workflows off events created by the default `GITHUB_TOKEN`.) The installer is currently unsigned, so Windows SmartScreen may warn on first run until the file builds up reputation; see "Code signing" below if that becomes a priority.

### WinGet

`Luttik.FastAction` is in the [WinGet community repository](https://github.com/microsoft/winget-pkgs/tree/master/manifests/l/Luttik/FastAction). The `winget` job opens an update PR there for each release, using the `WINGET_TOKEN` repo secret (a classic PAT with `public_repo`) and the [Luttik/winget-pkgs](https://github.com/Luttik/winget-pkgs) fork.

### Code signing

The installer ships unsigned today. Two low/no-cost options to reduce SmartScreen friction later:

- [SignPath.io's free OSS program](https://signpath.io/pricing) — free code signing for open-source projects, integrates with GitHub Actions.
- A low-cost OV certificate (e.g. Certum ~$25-30/yr) added as a GitHub secret and wired into the `release.yml` build step.

Neither is required for WinGet distribution to work.

### Microsoft Store

[.github/workflows/store-package.yml](.github/workflows/store-package.yml) builds an MSIX package for x64 and ARM64 on every PR, and with each release tag. You don't need a certificate: Microsoft [signs MSIX packages](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options) after certification.

The Store build differs from the installer build in two ways: launch at sign-in uses a Windows startup task, and `config.yaml` lives in the app's own data folder. On its first launch it copies an existing config from `%LOCALAPPDATA%\FastAction`.

To publish the first version:

1. Register at [Partner Center](https://developer.microsoft.com/en-us/store/register) and reserve the name "Fast Actions" ("Fast Action" was taken).
2. Copy the three values from **Product identity** into repository variables (Settings > Secrets and variables > Actions > Variables): `STORE_IDENTITY_NAME`, `STORE_PUBLISHER` (starts with `CN=`) and `STORE_PUBLISHER_DISPLAY_NAME`.
3. Run the **Store package** workflow on a release tag and download the packages.
4. Upload both to a new submission. Use [PRIVACY.md](PRIVACY.md) as the privacy policy URL.
5. Explain `runFullTrust`, for example: "Fast Actions is a desktop (Win32) launcher. It needs full trust to register a global keyboard shortcut and to start the programs the user configures."

Later versions can be submitted from CI once the first one is live.

## Development

CI runs on every push/PR to `main` (see [.github/workflows/ci.yml](.github/workflows/ci.yml)): a Release build, a smoke test that launches the real app on Windows (`scripts/smoke_test.ps1`), unit tests, `dotnet format`, `ruff` (Python), `PSScriptAnalyzer` (PowerShell), `actionlint` and `zizmor` (workflows), and CodeQL (security).

C# analyzers ([Meziantou.Analyzer](https://github.com/meziantou/Meziantou.Analyzer), [VS Threading Analyzers](https://github.com/microsoft/vs-threading) and the built-in .NET rules) run in every build. They are warnings locally and errors in CI; severities live in `.editorconfig`.

To check the same things locally before pushing:

```powershell
# Build
dotnet build src\FastAction\FastAction.csproj -c Release -p:Platform=x64

# C# style/format check (add `dotnet format FastAction.sln` without --verify-no-changes to auto-fix)
dotnet format FastAction.sln --verify-no-changes

# Unit tests (no WinUI)
dotnet test src\FastAction.Tests\FastAction.Tests.csproj

# Python lint/format (scripts/build_icons.py)
pip install ruff
ruff check scripts/
ruff format --check scripts/

# PowerShell lint (run.ps1, scripts/*.ps1)
Install-Module -Name PSScriptAnalyzer -Scope CurrentUser
Get-ChildItem -Recurse -Filter *.ps1 -File |
    Where-Object { $_.FullName -notmatch '\\(bin|obj)\\' } |
    ForEach-Object { Invoke-ScriptAnalyzer -Path $_.FullName -Settings .\PSScriptAnalyzerSettings.psd1 }
```

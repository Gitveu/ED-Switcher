# ED Switcher
[![CI](https://github.com/Gitveu/ED-Switcher/actions/workflows/ci.yml/badge.svg)](https://github.com/Gitveu/ED-Switcher/actions/workflows/ci.yml)
![App Screenshot](Assets/screenshot.png)

A modern, fast, and self-contained account switcher and launcher for **Elite Dangerous**, built with C#, Avalonia, FluentAvaloniaUI, and .NET 8.

It ships as a single standalone `ED Switcher.exe` with no loose DLLs or external runtimes: managing multiple Frontier account credential files (including first-time sign-in with email 2FA), authenticating directly with Frontier's API, and launching `EliteDangerous64.exe` natively without needing `MinEdLauncher.exe`.

## Features

- **Multi-Account Management**: Easily switch between multiple Elite Dangerous accounts without re-entering passwords or 2FA codes, with manual account ordering and optional e-mail masking (streamer mode).
- **Built-in Game Launcher**: Authenticates directly against Frontier's API, resolves authorized products and game language via `LocalResources.dll`, and launches `EliteDangerous64.exe` natively — no external `MinEdLauncher.exe` required.
- **Single-File Fluent UI**: Built with Avalonia and FluentAvaloniaUI for a responsive Windows 11/10 Fluent experience with Acrylic transparency, smooth scrolling, page entrance transitions, and Light / Dark / System themes — all packed into one `.exe`.
- **Automatic Game Detection**: Automatically finds your Elite Dangerous installation across all Steam libraries (`libraryfolders.vdf`), Epic Games manifests, Windows Uninstall registry entries, and Frontier standalone folders.
- **Live Server Status Indicator**: Displays a clickable Elite Dangerous server status badge (`Servers Online` / `Issues` / `Offline`) right on Overview, fetched from Frontier's status endpoint.
- **Quick Version Folder Access**: Open the exact directory (`Products\<version>`) for the selected game version straight from Launch Options.
- **Built-in Auto-Updater**: Checks GitHub Releases on startup (and manually from Settings), verifies downloads via SHA-256, and updates the app in place.
- **Built-in [ED Localization Fix](https://github.com/Gitveu/ed-localization-fix) & C-ABI v2 Plugin Manager**: Unified **Plugins** tab (puzzle icon) with **ED Localization Fix (`DINPUT8.dll`)** as the **Core** plugin (one-click GitHub installer/updater, `ed_loc_config.ini` settings, custom EN-style Cyrillic fonts, high-FOV UI fix, runtime RU↔EN switch, press-to-bind overlay hotkey, multi-monitor corner presets, and optional `ed_cyrillic_font.log` console streaming), plus full management for any **C-ABI v2** plugin (`.dll` / `.zip` install and removal, `.disabled` folder toggling, per-plugin `hotkey_plugin_<id>` binding, target game version check, isolated `ed_<id>.log` access, offline dynamic options via C-ABI v2, and an inline `ed_<id>.ini` editor).
- **Localized Interface & Game Language**: English, Russian, and Belarusian UI (or system default with English fallback), plus in-app selection of Elite Dangerous's interface language (including explicit `English (en)`).
- **Native 2FA Support**: Handles Frontier's 2FA email verification natively within the UI.
- **Auto Exit**: Optionally closes ED Switcher a configurable number of seconds after the game has started, so nothing is left in your taskbar.
- **Remembers Your Last Version**: The selected game version (Odyssey / Horizons Live / Horizons Legacy / Arena) is saved and pre-selected on the next start.
- **Compatible Credentials & Machine ID**: Uses the same DPAPI `.cred` format and `MachineId` algorithm as `min-ed-launcher`, so existing profiles work seamlessly.

## Prerequisites

- **Elite Dangerous** installed on your system (Steam, Epic Games, or Frontier Standalone).

No separate `.NET Desktop Runtime`, `Windows App SDK`, or `MinEdLauncher.exe` installation is required.

## Launching from Steam (optional)

You can make Steam start ED Switcher instead of Frontier's launcher, so the game still starts from your Steam library, desktop shortcut or Big Picture.

1. Right-click **Elite Dangerous** in your Steam library → **Properties** → **General**
2. Set **Launch Options** to the full path of `ED Switcher.exe` followed by `%command%`:

   ```
   "<path to folder>\ED Switcher.exe" %command%
   ```

   Example:

   ```
   "D:\Steam\steamapps\common\Elite Dangerous\EDSwitch\ED Switcher.exe" %command%
   ```

Notes:

- `%command%` is required. Without it Steam treats the whole string as *arguments* for `EDLaunch.exe`, and the official launcher starts instead.
- The path has to be absolute. Steam resolves the executable itself and does not use the game folder as the base for relative paths (`"EDSwitch\ED Switcher.exe" %command%` fails with *The system cannot find the path specified*).
- Don't wrap it in `cmd /c` — since ED Switcher is a GUI app, `cmd` waits for it and the console window stays open for the whole session. If you really want one install-independent line, use `cmd /c start "" "EDSwitch\ED Switcher.exe" %command%`; the trade-off is that Steam marks the game as closed immediately (no in-game status, no overlay, no playtime).
- Whatever `%command%` expands to is ignored by ED Switcher. Account, game version, VR mode and Auto Exit are configured inside the app.

## Interface Language

**Settings → Appearance & Behavior → Language** offers four choices:

| Option | Behaviour |
| --- | --- |
| Use system language | Picks the first of English / Russian / Belarusian found in your Windows language list, falling back to English. This is the default, and the entry itself shows which language was detected. |
| English | Always English (`en`). |
| Русский | Always Russian (`ru`). |
| Беларуская | Always Belarusian (`be`). |

The choice is saved as `AppLanguage` and applied instantly — navigation labels and the current page are re-rendered, no restart needed.

## Settings

Settings are stored in `%LOCALAPPDATA%\ED Switcher\settings.json`.

Versions before 1.2 kept the file next to the executable. On first start that file is copied to the new location and the original is renamed to `settings.json.migrated`, so nothing is lost. The new location also means settings stay intact across in-app updates.

| Key | Description |
| --- | --- |
| `EdInstallPath` | Elite Dangerous install directory (must contain `EDLaunch.exe`); auto-detected on first run and auto-saved when changed. |
| `AppLanguage` | Interface language: `System` (default), `en`, `ru` or `be`. |
| `GameLanguage` | Elite Dangerous interface language code (`en`, `ru`, `de`, …), or empty for system default. |
| `AppTheme` | `Light`, `Dark` or `Default`. |
| `UiSounds` | Interface click sounds. |
| `HideEmails` | Masks e-mail addresses in the account list (streamer mode). |
| `AutoExit` | Close ED Switcher after the game has started. |
| `AutoExitDelaySeconds` | Delay before quitting, `0`–`60`, default `2`. |
| `PreferredVersion` | Last used product filter (`edo`, `edh4`, `edh`, `ed`, `eda`, …), restored on startup. |
| `AccountOrder` | Custom display order of saved account profiles. |
| `NavPaneOpen` | Remembers whether the left navigation pane is expanded. |
| `ShowLocFixLogs` | Stream `ed_cyrillic_font.log` from [ed-localization-fix](https://github.com/Gitveu/ed-localization-fix) into the Overview console after launching the game. |

Deleting the file resets everything to defaults. Keys the app does not know about are preserved when it saves, so hand-edits survive.

## Translations

Translations are plain JSON dictionaries in `Localization/Strings/` (`en.json`, `ru.json`, `be.json`), embedded into the executable at build time.

- **Tweaking wording without rebuilding**: put a file with the same keys next to the executable as `Localization\<tag>.json` (for example `Localization\ru.json`). Its entries override the embedded ones on the next start; the folder is not created automatically.
- **Adding a language**: copy `en.json`, translate the values, add the two-letter tag to `SupportedTags` in `Localization/LocalizationManager.cs`, and add an entry to the language dropdown in `SettingsPage.axaml`.
- Missing keys fall back to English. A key that exists nowhere is rendered as `[Key_Name]`, so gaps are easy to spot — and the test suite fails on a missing key or a lost `{0}` placeholder.

## Development / Building from Source

This project is built using C#, Avalonia 11, FluentAvaloniaUI, and .NET 8.

**Prerequisites:**
- **.NET 8.0 SDK** (or newer)
- Any C# IDE (Visual Studio 2022, JetBrains Rider, VS Code) or just the `dotnet` CLI.

**Build & Publish Instructions:**

```powershell
# Debug build
dotnet build EDAccountSwitcher.csproj -c Debug

# Run tests and publish single-file self-contained Release executable (win-x64)
.\scripts\build.ps1

# Publish both win-x64 and win-arm64 and package release .zip archives into dist\
.\scripts\build.ps1 -Runtime all -Package
```

Or manually via `dotnet publish`:

```powershell
dotnet publish EDAccountSwitcher.csproj -c Release -r win-x64 --self-contained true -o publish\win-x64
```

Only `win-x64` and `win-arm64` are supported: Elite Dangerous is 64-bit, so a 32-bit build would have nothing to launch.

## Running the Tests

```powershell
dotnet test tests\EDSwitcher.Tests.csproj -c Release
```

The xUnit project compiles the non-UI sources by link, so it does not depend on the Avalonia app project. It covers language resolution and fallback, `Parse`/`ToSettingValue` round-trips, translation-file parity (identical keys, no empty values, matching `{0}` placeholders), every localization key referenced from `.axaml` and from code, the settings store (round-trip, preserving foreign and unknown keys, corrupt file, failed write, no leftover `.tmp`), interface sounds, Steam `libraryfolders.vdf` parsing, Frontier server status parsing, built-in game launch argument/product matching, `LocFixConfig` (including plugin states and `hotkey_plugin_<id>` hotkeys), and `PluginManager` discovery and `.disabled` folder toggling.

## Project Layout

```
Core/                  credential store, Frontier API, built-in game launcher, game locator,
                       server status service, LocFix config & updater, C-ABI v2 plugin manager,
                       machine id, settings store, sounds
Localization/          localization manager, AXAML markup extension, Strings/{en,ru,be}.json
Updating/              GitHub release checker, SHA-256 staging, self-updater, UpdateDialog
Assets/                icons, embedded click.wav, screenshot
scripts/               build and release packaging script (build.ps1)
tests/                 xUnit test project
.github/workflows/     CI (ci.yml) and tag-triggered GitHub Release workflow (release.yml)
*.axaml, *.xaml.cs     App, MainWindow, OverviewPage, PluginsPage, PluginDetailView,
                       LocFixPage (opened from Plugins), AddAccountPage, SettingsPage
SmoothScroll.cs        frame-synced smooth mouse-wheel scrolling helper
FluentEntranceTransition.cs  WinUI-style page entrance transition
```

## How it works (Technical Details)

This app implements the relevant `min-ed-launcher` internals directly in C#:

- **Credential files**: Fully compatible with `min-ed-launcher`. Stored in `%LOCALAPPDATA%\min-ed-launcher\.frontier-<profile-lowercased>.cred`. It contains three lines: plaintext email, encrypted password, encrypted machine token.
- **DPAPI Encryption**: Encryption is UTF-16LE → DPAPI with `CryptProtectData` and the salt reflected from `ClientSupport.dll` (found in the ED install dir) → Base64. Because the same salt and Windows Data Protection API (DPAPI) are used, existing `.cred` files work out of the box.
- **Machine ID Algorithm**: Matches `min-ed-launcher` exactly. It computes a SHA1 hash over the concatenation of `HKLM\SOFTWARE\Microsoft\Cryptography\MachineGuid` and `HKCU\SOFTWARE\Frontier Developments\Cryptography\MachineGuid` (which is created if missing), converts to hex, and truncates to 16 lowercase characters.
- **Frontier API**: Talks to `https://api.zaonce.net`. It syncs time from `GET /1.1/server/time`, authenticates via `POST /3.0/user/frontier/auth`, completes 2FA via `POST /3.0/user/frontier/token`, and queries authorized products via `GET /3.0/user/purchases`.
- **Direct Launching**: Resolves the selected product directory and `VersionInfo.txt`, reads the internal `/language` value from `LocalResources.dll`, constructs the `ServerToken` + `/language` + `/vr`/`/novr` + `GameArgs` command line, and starts `EliteDangerous64.exe` directly.
- **Server Status**: Queries `https://ed-server-status.orerve.net/` asynchronously and maps the response to Online / Issues / Offline / Unknown.
- **Auto-Updater**: Downloads the latest release archive from GitHub, verifies its SHA-256 digest, launches the staged executable with `--apply-update --pid <pid> --target "<dir>"` to atomically swap the application directory via `robocopy` + `Directory.Move`, and cleans up temporary folders on restart.
- **Settings**: A single store owns `settings.json`. Every write re-reads the file and then replaces it atomically (temp file + `File.Replace`), so two pages saving different keys cannot overwrite each other, and a corrupt file is treated as empty instead of taking the app down.
- **Localization**: Strings live in embedded JSON dictionaries. AXAML resolves them through a `{loc:Loc Key=...}` markup extension, code through `LocalizationManager.Get/Format`. Changing the language drops cached pages and re-renders the current view immediately.

## Acknowledgments

This project would have been impossible without the work of other people. Special thanks to:

- [rfvgyhn](https://github.com/rfvgyhn) for creating [min-ed-launcher](https://github.com/rfvgyhn/min-ed-launcher) — the reference and inspiration for fast, headless Elite Dangerous authorization and launching.
- [thomas9120](https://github.com/thomas9120) for the inspiration and foundation from the original [ED-Account-Switcher](https://github.com/thomas9120/ED-Account-Switcher).
- [ed-localization-fix](https://github.com/Gitveu/ed-localization-fix) — companion runtime localization, Cyrillic font, 3D TextMesh, and high-FOV UI fix for Elite Dangerous, integrated directly into ED Switcher.

## License

MIT License

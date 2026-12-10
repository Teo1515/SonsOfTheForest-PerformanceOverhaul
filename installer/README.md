# Sons of the Forest Performance Overhaul — portable setup (developer notes)

The output is `dist\SotfPerfOverhaul-<version>\SonsOfTheForestPerformanceOverhaul_Setup.exe`:
- a single self-contained win-x64 EXE (WinForms, .NET 6, about 85 MB);
- the payload is embedded;
- it runs without .NET, SDKs, PowerShell or Python;
- it does not depend on the developer's drives, environment variables or tokens;
- no admin rights are needed (`asInvoker`; it offers "restart as administrator" if the game folder is not writable).

The user-facing documentation is `docs\README_RU.md` and `docs\README_EN.md`. Both are shipped next to the EXE and shown in the setup.

## Build

```bat
powershell -ExecutionPolicy Bypass -File installer\make_package.ps1 [-Version 0.6.0-beta.3] [-Offline] [-NoScreenshots]
```

The script does three things:
1. **Stage.** It stages `installer\payload\` (git-ignored) from verified inputs only. Every file is checked against a pinned
   SHA-256 in the script:
   - `current\`: `build\release\0.6.0-beta.1\preload\SotfPerfOverhaul.Preload.dll` (7b29ddd0…),
     `framegen\SotfPerfOverhaul.FrameGen.dll` (e55fede2…) and `framegen\manifest.json`, plus the two AMD FSR SDK 2.4.0 signed
     DLLs (`payload_meta\amd_fsr_sdk_2.4.0.sha256`) and the licenses;
   - `rollback051\`: the verified 0.5.1 files from `baseline\v0.5.1\...\files` (Preload d6389a22…, FrameGen 98eae069…) plus the
     licenses.

   Each package gets `payload\` (game-relative layout), `VERSION.txt` and `SHA256SUMS.txt`. The script fails if anything
   from NVIDIA would be staged.
2. **Publish.** `dotnet publish` embeds `payload\**` as resources (`pkg\...`), along with `Assets\app.ico`/`app.png`, the READMEs and the
   two pinned hash lists. At start the setup extracts the packages to a private `%TEMP%` folder and deletes it on exit.
3. **Release folder.** The script copies `README_RU.md` and `README_EN.md`, renders `screenshots\` (`--screenshot`) and writes
   `SHA256SUMS.txt`.

`-Offline` restores only from `%USERPROFILE%\.nuget\packages`; the 6.0.36 runtime packs must be cached there. The icon is generated
by `Assets\make_icon.py` (PIL). `PathMap` keeps local build paths out of the embedded PDB.

## Behaviour

| | |
|---|---|
| Detection | Steam: registry, then `libraryfolders.vdf`, then `appmanifest_1326470.acf`. A manual folder is also possible. Installed version: setup manifest, alpha `install.ps1` manifest, switcher marker `SotfPerfOverhaul.devbuild`, or the patcher hash (`KnownBuilds`). |
| RedLoader 0.8.6 | If missing, the setup offers to download the official release (pinned size and SHA-256) and extracts it into the game root. Overwritten files are backed up in `SotfPerfOverhaul.backup\redloader-*`. A different version is never replaced without explicit confirmation; silent mode refuses. RedLoader is never uninstalled. The first-start note is shown. |
| NVIDIA Streamline 2.14.16 | Never bundled. Order of sources: installed and valid, then a local SDK zip or folder, then the official GitHub asset. The download uses HTTP Range through `HttpRangeStream` under `ZipArchive` (central directory plus 6 entries, about 7 MB) and falls back to a full download checked by size and SHA-256. Every DLL needs its pinned SHA-256 and a valid "NVIDIA Corporation" Authenticode signature (WinVerifyTrust, offline). If every source fails, DLSS is marked unavailable with the reason, the install continues with FSR, and "Repair" retries. |
| AMD FSR SDK 2.4.0 | Bundled; the license lists the signed DLLs. Pinned SHA-256 and "Advanced Micro Devices" signature. |
| GPU | DXGI P/Invoke for the adapters, VRAM and D3D12 support (`D3D12CreateDevice` test). HAGS is read from the registry, read-only. DLSS: RTX 40 gives x2, RTX 50 gives 2/3/4/auto ("confirmed by Streamline at the first start"); locked with the reason on AMD, Intel, older NVIDIA or with HAGS off. FSR: x2 on any D3D12 GPU, "tested on RTX 4090 only". |
| Install / Update | Runs as one transaction with rollback. Identical files are left alone. Every overwritten file plus a copy of the cfg goes to `SotfPerfOverhaul.backup\<stamp>\`; the last 3 backups are kept. Leftovers of older versions are removed: `.devbuild`, `.caps.json`, dev switches, crash state and `.off`. The cfg is kept. A generator that is not available in the result is changed to Off (for example FSR when rolling back to 0.5.1, or DLSSG without Streamline). |
| Repair | Verifies all manifest hashes, rewrites only what is missing or damaged, and re-acquires Streamline. |
| Uninstall | Removes the manifest files and all of the mod's own files (state files, logs, markers), restores replaced foreign originals and removes the mod's backups. It keeps RedLoader and its backups, other mods, the RU localization, `AdvancedSettings.cfg`, `SonsGameSettings.cfg` and saves. |
| Rollback | Installs the embedded verified 0.5.1 with the same transaction. It removes the FSR DLLs and changes cfg FSR to Off. |

## Command line

- `--silent --game <dir> --action install|update|repair|uninstall|rollback051|status [--generator ..] [--multiplier ..] [--streamline-zip ..] [--redloader-zip ..] [--no-download] [--log ..]`
  - Runs with no UI and never asks a question.
  - Exit codes: 0 success, 1 refused or failed, 2 bad arguments, 3 unexpected error, 4 the requested generator is unavailable.
  - `status` prints JSON.
- `--selftest <new empty dir> [--sl-zip <streamline-sdk-v2.14.16.zip>] [--rl-zip <Redloader.zip>] [--dev1-dir <0.6.0-dev.1 payload>] [--online]`
  - Hermetic: the games are fake and live under `Игры Steam\...\Sons Of The Forest Тест`.
  - Includes a fake LocalLow save, simulated GPUs, and a local HTTP test server with Range, no-Range and redirect modes.
  - `--online` adds the one real download of the official assets.
- `--screenshot <dir> [--qa] [--no-cover]`: 14 PNGs (RU and EN × RTX 4090 / AMD / RedLoader missing / offline / progress /
  details / done). It draws only the setup's own windows (never the desktop), never activates them, and shows a neutral example
  game path. `--qa` adds every screen and dialog at 100/125/150/200 % scaling, a sheet of control states, the window frame and
  timings. `--no-cover` renders without the game's artwork (the cover art is read at run time from the user's own Steam library
  cache and is never embedded) — used for the release folder and for public pages.
- Hidden test switches (never environment variables): `--test-url-streamline`, `--test-url-redloader`, `--simulate-gpu "Name|vendorHex|vramMB;..."`,
  `--simulate-hags`, `--lang ru|en`, `--game <dir>`.

## Code

| Location | Contents |
|---|---|
| `Core\` (no WinForms) | `GameLocator`, `Authenticode`, `Package` (+ `ThirdParty`, `StreamlineSdk`, `KnownBuilds`), `Manifest` (+ `ModConfig`), `Transaction`, `ModInstaller`, `Net` (`Downloads`, `HttpRangeStream`), `RedLoaderSetup`, `Gpu`, `Setup` (`SetupContext`, `StatusReport`) |
| `Ui\` | Design «Showcase»: `Theme` (palette, fonts per DPI, icons, cover art from the Steam cache) and the owner-drawn widgets (cover, main button with progress, mode list, status rows, dialogs) |
| top level | `MainForm.cs`, `Cli.cs`, `SelfTest.cs`, `Screenshots.cs`, `Program.cs` |

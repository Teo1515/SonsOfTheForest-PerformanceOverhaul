# Sons of the Forest Performance Overhaul — v0.6.0 Beta (0.6.0-beta.3)

Author: TEO. This is an unofficial mod that adds frame generation to Sons of the Forest:
**NVIDIA DLSS Frame Generation** and **AMD FSR Frame Generation**. The game keeps rendering with D3D11. The mod hands each
finished frame to its own D3D12 output, where the generated frames are inserted.

## Install
1. Close the game.
2. Run `SonsOfTheForestPerformanceOverhaul_Setup.exe`. It needs no admin rights and no .NET install.
3. The setup finds the game through Steam. If it doesn't, click "Change…" in the "Ready check" panel.
4. Choose a frame generation mode (Off / NVIDIA DLSS / AMD FSR) and the multiplier, then click the main button ("Install" or "Update to …"; the progress is shown inside it).
   Afterwards it becomes "Play" (starts the game through Steam).
5. In the game: **Options → Graphics → FRAME GENERATION**.

## Requirements
- Steam version of Sons of the Forest.
- **RedLoader 0.8.6** (LGPL-2.1, github.com/ToniMacaroni/RedLoader).
  - If it is missing, the setup offers to download the official release and checks its SHA-256.
  - The first game start after installing RedLoader takes noticeably longer. This is normal.
  - The setup never uninstalls RedLoader. It replaces a different installed version only after you confirm.
- **NVIDIA DLSS Frame Generation:**
  - Needs a GeForce RTX 40 (x2) or RTX 50 (up to x4, confirmed by Streamline at the first start), with hardware-accelerated
    GPU scheduling (HAGS) turned on.
  - The NVIDIA Streamline 2.14.16 DLLs are not bundled (NVIDIA license). The setup tries these sources in order:
    1. The DLLs already in the game, if they pass the checks.
    2. Your local SDK (zip or folder): "Details" → "Use a downloaded Streamline SDK…".
    3. A download from the official github.com/NVIDIA-RTX/Streamline release. Only the ~8 MB it needs are fetched, and **only after you
       accept NVIDIA's license terms** (NVIDIA RTX SDKs License, NVIDIA Reflex SDK License, MIT for Streamline; texts: "Licenses" button).
  - Every DLL must match its pinned SHA-256 and carry a valid NVIDIA signature.
  - Offline, DLSS is unavailable but AMD FSR still works. "Repair" retries later.
- **AMD FSR Frame Generation (x2):**
  - Works on any DirectX 12 GPU. The AMD FSR SDK 2.4.0 DLLs are included and their AMD signature is checked.
  - **Tested on GeForce RTX 4090 only.** AMD and Intel GPUs have not been tested on real hardware.

## Buttons
- **Install / Update:** works over 0.5.x (install.ps1), 0.6.0-dev.1 (switcher) and earlier setup installs. It keeps
  `UserData\SotfPerfOverhaul.cfg`. Every replaced file and a copy of the settings go to
  `<game>\SotfPerfOverhaul.backup\<time>\`.
- **Repair:** checks the SHA-256 of every file, restores missing or damaged ones, and gets Streamline again if needed.
- **Uninstall:** full removal: the mod's files, its state files, its settings (`UserData\SotfPerfOverhaul.cfg`) and the setup's
  backups. It does not touch:
  - RedLoader or other mods;
  - the Russian localization (SonsOfTheForestRU*);
  - graphics settings (SonsGameSettings.cfg, AdvancedSettings.cfg);
  - saves.
- **Roll back to 0.5.1:** returns to the verified 0.5.1. That version has NVIDIA DLSS only, so an AMD FSR setting becomes Off.
- **Emergency disable:** creates `_Redloader\Patchers\SotfPerfOverhaul.Preload.off`. The next game start then has no hooks at
  all. "Re-enable mod" removes the file.

## Command line (no window)
```
SonsOfTheForestPerformanceOverhaul_Setup.exe --silent --game "<game folder>" --action install|update|repair|uninstall|rollback051|status
    [--generator Off|DLSSG|FSR] [--multiplier 2|3|4|auto] [--streamline-zip "<local zip>"] [--redloader-zip "<zip>"] [--no-download] [--accept-nvidia-license] [--log "<file>"]
```
`--accept-nvidia-license` accepts NVIDIA's license terms; without it no NVIDIA file is downloaded (DLSS unavailable, AMD FSR works).

Exit codes:
- 0: success
- 1: refused or failed (the reason is in the log)
- 2: bad arguments
- 3: unexpected error
- 4: installed, but the requested generator is unavailable

`status` prints JSON with the installed version, file state, generator, RedLoader version, the GPU and the supported
technologies. Silent mode never replaces a different RedLoader version; it refuses instead.

## Known limitations (Beta)
- NVIDIA DLSS generates frames only while the game window has focus (NVIDIA rule) and resumes by itself after Alt+Tab.
  AMD FSR also works in the background.
- Exclusive fullscreen is not used. The output is a borderless full-screen window.
- Multiplayer is not tested. The mod only changes the local image output.
- Mod logs: `_Redloader\Patchers\SotfPerfOverhaul.logs\`.

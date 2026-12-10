<p align="center">
  <img src="docs/assets/logo.png" width="128" alt="Sons of the Forest Performance Overhaul logo">
</p>

<h1 align="center">Sons of the Forest Performance Overhaul</h1>

<p align="center">
  <b>Real frame generation for Sons of the Forest — NVIDIA DLSS Frame Generation and AMD FSR Frame Generation,<br>
  selectable right in the game's graphics menu.</b>
</p>

<p align="center">
  <img alt="version" src="https://img.shields.io/badge/version-0.6.0%20Beta%202-d9a441?style=flat-square">
  <img alt="platform" src="https://img.shields.io/badge/Windows-10%20%7C%2011%20x64-2b7bb9?style=flat-square">
  <img alt="NVIDIA DLSS FG" src="https://img.shields.io/badge/NVIDIA%20DLSS%20FG-x2%20%7C%20x4%20(RTX%2050)-76b900?style=flat-square">
  <img alt="AMD FSR FG" src="https://img.shields.io/badge/AMD%20FSR%20FG-x2-ed1c24?style=flat-square">
  <img alt="loader" src="https://img.shields.io/badge/RedLoader-0.8.6-555555?style=flat-square">
  <img alt="author" src="https://img.shields.io/badge/author-TEO-1c3424?style=flat-square">
</p>

<p align="center">
  <a href="../../releases/download/v0.6.0-beta.3/SonsOfTheForest-PerformanceOverhaul-v0.6.0-beta.3.zip"><img src="docs/assets/download_en.svg" width="420" alt="DOWNLOAD v0.6.0 Beta (ZIP)"></a>
  &nbsp;
  <a href="../../releases/tag/v0.6.0-beta.3"><img src="docs/assets/release_en.svg" width="420" alt="All files of the release"></a>
</p>

<h4 align="center">
  <a href="#-installation">Installation</a> •
  <a href="#-turning-on-nvidia-dlss-or-amd-fsr">DLSS / FSR in the game</a> •
  <a href="#%EF%B8%8F-generation-multiplier">Multiplier</a> •
  <a href="#-performance">Performance</a> •
  <a href="#-gpu-compatibility">GPU compatibility</a> •
  <a href="#-update-repair-uninstall-rollback">Update / uninstall</a> •
  <a href="#-faq-and-troubleshooting">FAQ</a> •
  <a href="README_RU.md">Русский</a>
</h4>

<p align="center">
  <img src="release_assets/screenshots/ingame_forest_dlss_fg.jpg" width="820" alt="Sons of the Forest with NVIDIA DLSS Frame Generation">
</p>

> [!IMPORTANT]
> **Unofficial fan-made mod** — not affiliated with or endorsed by Endnight Games, NVIDIA or AMD. **Beta** — tested by the author
> on one PC (GeForce RTX 4090); other graphics cards are untested. Use at your own risk — see [DISCLAIMER.md](DISCLAIMER.md).

---

## ✨ What it does

- 🟢 **NVIDIA DLSS Frame Generation** — ×2 on GeForce RTX 40, up to ×4 (Multi Frame Generation) on GeForce RTX 50. **NVIDIA Reflex** is switched on automatically.
- 🟢 **AMD FSR Frame Generation** — ×2 on any DirectX 12 graphics card (NVIDIA, AMD, Intel).
- 🟢 **In-game settings**: *Options → Graphics → FRAME GENERATION* and *GENERATION MULTIPLIER*. What your GPU cannot run is shown as *(N/A)* with the reason.
- 🟢 **Automatic GPU detection** in the setup program and in the game; your choice is remembered.
- 🟢 **Setup program** (RU/EN) — install, update, repair, uninstall, roll back to v0.5.1. No .NET, PowerShell or Python needed.
- 🟡 **Crash protection** — after repeated crashes the mod switches itself back to the game's original rendering.
- 🟡 **No micro-stutter** — the once-per-second stutter of 0.5.0 is fixed since 0.5.1.

How it works: the game renders only with Direct3D 11, frame generation needs Direct3D 12. The mod keeps the game on D3D11 and copies
every finished frame plus depth, motion vectors and a HUD-less image into its own D3D12 output on the game window, where NVIDIA
Streamline (DLSS-G) or AMD FSR insert the generated frames. The FPS counter is not faked; no game file is replaced.

> [!NOTE]
> The **Russian localization is not required.** Performance Overhaul works with any game language and with or without other mods.

---

## 📦 Installation

**You need:** Windows 10/11 64-bit · Sons of the Forest (Steam) · internet during installation.
For NVIDIA DLSS: GeForce RTX 40/50, a current NVIDIA driver and *Hardware-accelerated GPU scheduling* turned on
(*Settings → System → Display → Graphics*). For AMD FSR: any graphics card with DirectX 12.

1. **Download** [`SonsOfTheForest-PerformanceOverhaul-v0.6.0-beta.3.zip`](../../releases/download/v0.6.0-beta.3/SonsOfTheForest-PerformanceOverhaul-v0.6.0-beta.3.zip) and extract it anywhere.
2. **Close the game** and run **`SonsOfTheForestPerformanceOverhaul_Setup.exe`** (no administrator rights needed).
   If Windows shows *“Windows protected your PC”*, click **More info → Run anyway** — the beta is not code-signed.
   You can compare the file with `SHA256SUMS.txt`.
3. The setup program **finds the game in Steam** by itself. If it does not, click **Change…** in the *Ready check* panel and pick the game folder
   (the one with `SonsOfTheForest.exe`).
4. **RedLoader** (the mod loader) is checked. If it is missing, the setup program offers to install the official
   RedLoader 0.8.6 release (LGPL-2.1, SHA-256 checked).
5. It **detects your graphics card** and shows what it supports. Pick **NVIDIA DLSS**, **AMD FSR** or **Off** — options your
   GPU cannot run are locked with the reason.
6. Click **Install** and wait for **Done**. For NVIDIA DLSS the setup program first shows **NVIDIA's license terms** — after you
   accept them it downloads only the needed NVIDIA Streamline files (≈7 MB) from NVIDIA's official GitHub release and checks
   SHA-256 and NVIDIA's signature. If you decline, nothing is downloaded and AMD FSR still works.
7. **Start the game through Steam as usual.** The first start after installing RedLoader takes longer (it prepares the game once).

<p align="center">
  <img src="release_assets/screenshots/installer_en_rtx4090.png" width="760" alt="Setup program: update to 0.6.0-beta.3 on an RTX 4090">
</p>

<details>
<summary><b>More screens of the setup program</b></summary>
<p align="center">
  <img src="release_assets/screenshots/installer_en_progress.png" width="49%" alt="Update in progress: the progress is inside the main button">
  <img src="release_assets/screenshots/installer_en_done.png" width="49%" alt="Installed: the main button starts the game through Steam">
  <img src="release_assets/screenshots/installer_en_amd_gpu.png" width="49%" alt="AMD graphics card: NVIDIA DLSS locked with the reason, AMD FSR available">
  <img src="release_assets/screenshots/installer_en_redloader_missing.png" width="49%" alt="RedLoader missing: it is installed first">
  <img src="release_assets/screenshots/installer_en_details.png" width="49%" alt="Details: components and log">
  <img src="release_assets/screenshots/installer_en_offline.png" width="49%" alt="No internet: AMD FSR installed, NVIDIA Streamline can be added later">
</p>
<p align="center"><sub>On your PC the top of the window shows the game's artwork from your own Steam library; these images use the setup's own cover.</sub></p>
</details>

<details>
<summary><b>Silent installation (command line)</b></summary>

```
SonsOfTheForestPerformanceOverhaul_Setup.exe --silent --game "<game folder>" --action install|update|repair|uninstall|rollback051|status
    [--generator Off|DLSSG|FSR] [--multiplier 2|3|4|auto] [--streamline-zip "<local Streamline SDK zip>"] [--no-download] [--accept-nvidia-license] [--log "<file>"]
```
`--accept-nvidia-license` accepts NVIDIA's license terms (required before NVIDIA files are downloaded).
Exit codes: 0 OK · 1 refused / failed (reason in the log) · 2 bad arguments · 3 unexpected error · 4 installed, but the chosen generator is not available.
</details>

---

## 🎮 Turning on NVIDIA DLSS or AMD FSR

In the game open **Options → Graphics** and scroll to the new rows below *DLSS*:

| Row | Values |
|---|---|
| **FRAME GENERATION** | **NVIDIA DLSS FRAME GENERATION** · **AMD FSR FRAME GENERATION** · **Off** |
| **GENERATION MULTIPLIER** | **×2** · ×3 · ×4 (×5 · ×6 · AUTO only if your GPU reports them) |

<p align="center">
  <img src="release_assets/screenshots/game_menu_graphics_rows.png" width="820" alt="FRAME GENERATION and GENERATION MULTIPLIER rows in Options → Graphics">
  <br><sub>Screenshot with the game language set to Russian: ГЕНЕРАЦИЯ КАДРОВ = FRAME GENERATION, МНОЖИТЕЛЬ ГЕНЕРАЦИИ = GENERATION MULTIPLIER.</sub>
</p>

- **Switching between NVIDIA DLSS and AMD FSR** takes effect after a **game restart** — the row then shows *FRAME GENERATION (AFTER RESTART)*.
  Only one generator runs per game start, never both.
- **Off** stops generation immediately; the mod's hooks are removed completely at the next start.
- The choice is saved in `UserData\SotfPerfOverhaul.cfg` and survives restarts.
- NVIDIA DLSS generates frames only while the game window is active (NVIDIA rule) and resumes by itself after Alt+Tab.
  AMD FSR also works in the background.
- Recommended: the game's own **DLSS Super Resolution “Quality”** (or TAA) and a base frame rate of **60 FPS or more** —
  frame generation doubles smoothness, it cannot fix a low base frame rate.

## ✖️ Generation multiplier

The multiplier says how many frames are shown per frame the game renders.

| Your GPU | NVIDIA DLSS | AMD FSR |
|---|---|---|
| GeForce RTX 50 | ×2, ×3, ×4 (Multi Frame Generation, the maximum is reported by the driver) | ×2 |
| GeForce RTX 40 | ×2 | ×2 |
| Other DirectX 12 GPUs | — | ×2 |

Values your GPU cannot run stay visible but are marked *(N/A)* and the row explains why, for example
*GENERATION MULTIPLIER — x3: GEFORCE RTX 50 ONLY (DLSS MFG)*. They are never saved, nothing is faked.

<p align="center">
  <img src="release_assets/screenshots/game_menu_dlss_x3_locked.png" width="820" alt="x3 locked on an RTX 4090">
  <br><sub>RTX 4090: ×3 is shown as N/A — “GEFORCE RTX 50 ONLY (DLSS MFG)”.</sub>
</p>

---

## 📊 Performance

GeForce RTX 4090 · i9-13900K · 2560×1440 · the same forest scene and the same game settings for every mode · window in focus.

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/assets/chart_fps_en_dark.svg">
    <img src="docs/assets/chart_fps_en_light.svg" width="760" alt="Frames per second: Off 81.6/81.6, AMD FSR FG 77.1/154.1, NVIDIA DLSS FG 81.3/162.5">
  </picture>
</p>
<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/assets/chart_p99_en_dark.svg">
    <img src="docs/assets/chart_p99_en_light.svg" width="760" alt="Frame time p99: Off 15.9 ms, AMD FSR FG 17.9 ms, NVIDIA DLSS FG 15.9 ms">
  </picture>
</p>

| Mode | Game renders (FPS) | 1% low | **Shown on screen** | Frame time p99 | Latency (NVIDIA Reflex) | GPU memory |
|---|---|---|---|---|---|---|
| Off | 81.6 | 57.0 | 81.6 | 15.9 ms | — | 5.51 GB |
| AMD FSR FG | 77.1 | 48.2 | **154.1 (×2.00)** | 17.9 ms | not measured | 6.54 GB |
| NVIDIA DLSS FG | 81.3 | 54.2 | **162.5 (×2.00)** | 15.9 ms | 14.5 ms | 6.78 GB |

Release build check — **0.6.0-beta.2**, installed by the setup program, window in focus, same scene: Off **91.6** FPS ·
NVIDIA DLSS 94.4 → **188.8** (×2.00) · AMD FSR 93.2 → **186.4** (×2.00); camera turning: Off 77.8 · DLSS 78.8 → 157.6 · FSR 77.9 → 155.8.
Displayed FPS = engine FPS × the measured present ratio (exactly 2.00). In this CPU-limited scene frame generation costs no engine
frames. NVIDIA Reflex latency: 13.1 ms (measured on 0.6.0-beta.1, identical rendering code).
**0.6.0-beta.3** (new setup, same Frame Generation code) re-checked: NVIDIA DLSS 95.3 → **190.6** (×2.00), camera turning 79.3 → 158.6;
AMD FSR ×2.00.

<details>
<summary><b>Micro-stutter fix (0.5.1)</b></summary>
<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/assets/chart_stutter_en_dark.svg">
    <img src="docs/assets/chart_stutter_en_light.svg" width="760" alt="Spikes per minute: 0.5.0 60.3, 0.5.1 2.3, game without the mod 2.7">
  </picture>
</p>
</details>

All numbers and the measuring method: [docs/BENCHMARKS.md](docs/BENCHMARKS.md) · full test report of this release: [docs/TEST_REPORT_0.6.0-beta.3.md](docs/TEST_REPORT_0.6.0-beta.3.md) (previous: [beta.2](docs/TEST_REPORT_0.6.0-beta.2.md)).

---

## 💻 GPU compatibility

**Only one card was tested on real hardware: GeForce RTX 4090.** Everything else follows what NVIDIA's and AMD's SDKs state.

| Graphics card | NVIDIA DLSS Frame Generation | AMD FSR Frame Generation | Tested |
|---|---|---|---|
| GeForce RTX 50 | ×2 … ×4 | ×2 | ❌ not tested |
| GeForce RTX 40 | **×2** | **×2** | ✅ **RTX 4090** |
| GeForce RTX 20 / 30 | locked (NVIDIA: RTX 40/50 only) | ×2 | ❌ not tested |
| GeForce GTX 10 / 16 | locked | ×2 (needs DirectX 12) | ❌ not tested |
| AMD Radeon RX 5000 – 9000 | locked (NVIDIA only) | ×2 | ❌ not tested |
| Intel Arc | locked (NVIDIA only) | ×2 | ❌ not tested |
| Integrated graphics | locked | ×2, not recommended | ❌ not tested |

The setup program and the game lock what your card cannot run and say why — no GPU spoofing. Details: [docs/COMPATIBILITY.md](docs/COMPATIBILITY.md).

---

## 🔄 Update, repair, uninstall, rollback

Everything is done with the same **`SonsOfTheForestPerformanceOverhaul_Setup.exe`** (close the game first):

| Button | What it does |
|---|---|
| **Update** | Installs this version over 0.5.x or an older 0.6. Your settings are kept. |
| **Repair** | Checks every file (SHA-256), restores missing or damaged ones, downloads NVIDIA Streamline again if needed. |
| **Uninstall** | Removes the mod completely, including its settings and the setup program's backups. RedLoader, other mods, the Russian localization, graphics settings and saves are **not** touched. |
| **Roll back to 0.5.1** | Returns the previous version 0.5.1 (NVIDIA DLSS only; an AMD FSR setting becomes Off). Use *Update* to come back. |
| **Emergency disable** | The mod installs no hooks at the next start (original rendering); *Re-enable* undoes it. |

Before every change the replaced files and the mod's settings are copied to `<game folder>\SotfPerfOverhaul.backup\<time>\`.
Updating to a future version: download the new setup program and click **Update**.

---

## ❓ FAQ and troubleshooting

<details>
<summary><b>Do I need the Russian localization or other mods?</b></summary>

No. Performance Overhaul needs only **RedLoader** (installed by the setup program). It works with any game language. The
Russian localization (SonsOfTheForestRU) and other mods are optional and are never changed by the setup program.
</details>

<details>
<summary><b>NVIDIA DLSS is selected, but the FPS did not double.</b></summary>

- Click into the game window: DLSS Frame Generation works only while the game window is **active** (it pauses on Alt+Tab).
- Check *Hardware-accelerated GPU scheduling* is **on** (*Settings → System → Display → Graphics*) and restart Windows after changing it.
- Update the NVIDIA driver. You need a GeForce **RTX 40 or RTX 50**.
- After switching from AMD FSR, **restart the game** (the row says *AFTER RESTART*).
- Turn off other frame-generation or overlay tools that hook the game (e.g. Lossless Scaling, third-party FPS limiters).
</details>

<details>
<summary><b>The option shows “(N/A)”.</b></summary>

Your graphics card or system cannot run that technology/multiplier; the row title says why (for example *NEEDS A GEFORCE RTX 40/50*,
*TURN ON HARDWARE-ACCELERATED GPU SCHEDULING*, *NVIDIA STREAMLINE NOT INSTALLED*). For the last one, run the setup program →
**Repair** with internet access.
</details>

<details>
<summary><b>The setup program could not download NVIDIA Streamline (no internet / GitHub blocked).</b></summary>

AMD FSR still installs and works. Run **Repair** later with internet, or open **Details → Use a downloaded Streamline SDK…** and pick the official
`streamline-sdk-v2.14.16.zip` from github.com/NVIDIA-RTX/Streamline.
</details>

<details>
<summary><b>Windows SmartScreen or my antivirus warns about the setup program.</b></summary>

The beta is not code-signed, so Windows does not know the publisher yet. Check the file against `SHA256SUMS.txt`, then
*More info → Run anyway*. The setup program needs no administrator rights and only writes into the game folder.
</details>

<details>
<summary><b>The game does not start or crashes after installing.</b></summary>

- The first start after installing RedLoader can take a few minutes — wait.
- After repeated crashes the mod **switches itself off** (original rendering) until you choose FRAME GENERATION again in the menu.
- Setup program → **Emergency disable**, or **Roll back to 0.5.1**, or **Uninstall** — the game is back to its original state.
- Logs: `_Redloader\Latest.log` and `_Redloader\Patchers\SotfPerfOverhaul.logs\` in the game folder.
</details>

<details>
<summary><b>I see artifacts around the HUD, grass or fast movement.</b></summary>

Some interpolation artifacts are normal for any frame generation, especially below 60 FPS base frame rate. AMD FSR shows more
of them than NVIDIA DLSS. Use DLSS Super Resolution “Quality” or TAA and keep the base frame rate high.
</details>

<details>
<summary><b>Can I get real ×3 / ×4 on an RTX 4090 or on AMD?</b></summary>

No official technology offers it: NVIDIA Multi Frame Generation is GeForce RTX 50 only, AMD FSR 3.1 generates one frame.
The mod never shows a fake multiplier or duplicates frames.
</details>

<details>
<summary><b>Does it change my saves, game files or graphics settings? Multiplayer?</b></summary>

No game file is replaced and saves are never touched; the setting lives in `UserData\SotfPerfOverhaul.cfg`. The mod changes only
the local image output and does not touch network code, but multiplayer was **not tested**. Exclusive fullscreen is shown as a
borderless window; HDR output is not supported.
</details>

More: [docs/KNOWN_LIMITATIONS.md](docs/KNOWN_LIMITATIONS.md) · [docs/FAQ.md](docs/FAQ.md)

**Found a bug?** Follow [docs/BUG_REPORTS.md](docs/BUG_REPORTS.md) and open an issue with the *Bug report* form.
**Security problem?** Report it privately — see [SECURITY.md](SECURITY.md).

---

## 🧩 Third-party components

| Component | License | How it gets to your PC |
|---|---|---|
| NVIDIA Streamline 2.14.16 (MIT) / DLSS Frame Generation (NVIDIA RTX SDKs License) / Reflex (NVIDIA Reflex SDK License) | NVIDIA | **not included** — downloaded by the setup program from github.com/NVIDIA-RTX/Streamline after you accept NVIDIA's terms; SHA-256 + NVIDIA signature checked |
| AMD FSR SDK 2.4.0 (frame generation DLLs) | MIT (© AMD), notice included | included in the setup program, AMD signature checked |
| RedLoader 0.8.6 | LGPL-2.1 | downloaded from its official release when missing |

*This product uses NVIDIA DLSS Frame Generation and NVIDIA Reflex.* Notices and license texts: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

## 📄 License

The mod's own source code is released under the [MIT License](LICENSE) © 2026 TEO. It does **not** cover third-party
components (NVIDIA, AMD, RedLoader, .NET), the game or trademarks — they keep their own licenses.

## 🛠️ For developers

[Architecture](docs/ARCHITECTURE.md) · [Building](docs/BUILDING.md) · [Changelog](CHANGELOG.md) · source of the setup program in [`installer/`](installer).

---

<p align="center">
  Author: <b>TEO</b> · unofficial fan-made mod · <a href="DISCLAIMER.md">Disclaimer</a> · <a href="THIRD_PARTY_NOTICES.md">Third-party notices</a> · <a href="SECURITY.md">Security</a> · <a href="docs/BUG_REPORTS.md">Bug reports</a>
</p>

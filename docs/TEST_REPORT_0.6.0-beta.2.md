# Test report — 0.6.0-beta.2 (Public Release Candidate), 2026-12-09

Test PC: NVIDIA GeForce RTX 4090, Intel Core i9-13900K, Windows 11, 2560×1440 borderless 165 Hz VRR, the author's own game settings
(very high, game DLSS Super Resolution "Quality"), Sons of the Forest (Steam) with RedLoader 0.8.6 and ~20 other mods including the
Russian localization. Game runs used a copy of a save (never the real one); real saves were byte-identical after every run.

Tested files: `SonsOfTheForestPerformanceOverhaul_Setup.exe` SHA-256 `a3016bd1f83d0d045bcc93014b0ccdda3098a11cbd3899639518eb72696360c1`
(.NET 10.0.16, self-contained), mod Preload `ed19bb09…`, FrameGen `e8842def…` (release builds, no developer code).

## Setup program
| Test | Result |
|---|---|
| Self-test, hermetic (simulated games: clean install, re-install, repair, uninstall, update from 0.5.1-alpha / 0.6.0-dev, rollback, offline, no RedLoader, other RedLoader version, simulated AMD / Intel / GTX GPUs, local HTTP server with and without Range, silent CLI, UI, NVIDIA license accepted / not accepted / declined in the dialog, no developer strings in the release DLLs) | **106 / 106 passed** |
| Self-test online, EXE run from a folder with Cyrillic letters and spaces (real NVIDIA Streamline download via HTTP Range: 7.2 MB of 263 MB, 6 DLLs SHA-256 + NVIDIA signature; real RedLoader download + install into a Cyrillic path) | **109 / 109 passed** |
| DLL planting: invalid `d3d12.dll`, `dxgi.dll`, `wintrust.dll`, `dwmapi.dll`, `version.dll` placed next to the EXE | ignored — GPU detection still correct |
| Real game folder: update 0.6.0-beta.1 → beta.2 · repair (1 file deleted, 1 corrupted, AMD DLL deleted) · rollback to 0.5.1 · update · uninstall · clean install with the official NVIDIA download | **78 checks, 0 failed**; other mods, the Russian localization, RedLoader, `UserData\*.cfg` and saves byte-identical at every step |
| Install with NVIDIA DLSS **without** accepting NVIDIA's license | nothing downloaded, DLSS marked unavailable (exit code 4), AMD FSR installed |
| Game settings outside the mod (compared with the state before 0.6) | no changes |

## In the game (window in focus unless stated)
| Run | Engine FPS static / turning | Displayed | 1% low (static) | p99 (static) | Spikes |
|---|---|---|---|---|---|
| Off | 91.6 / 77.8 | same | 64.2 | 13.7 ms | 1 / 1 (≤33 ms) |
| AMD FSR FG | 93.2 / 77.9 | ×2.00 (present count) | 67.9 | 13.5 ms | 0 / 1 (100 ms, single) |
| NVIDIA DLSS FG | 94.4 / 78.8 | ×2.00 (Streamline presented/frame = 2) | 63.0 | 14.1 ms | 0 / 1 (48 ms) |
| NVIDIA DLSS, generation off → on at runtime | 68.6 | ×2.00 after re-enable | 52.1 | 17.9 ms | 0 |

- No periodic micro-stutter in any mode; spikes are single events.
- Switching technologies: DLSS ↔ FSR ↔ Off via the setting between game starts; Off/on at runtime (DLSS-G unloaded and re-loaded).
- The Russian localization mods were loaded in every run without errors.
- First start after a clean install (empty capability cache): starts normally, Streamline and DLSS-G initialise.

## Not confirmed / limits of this test
- **Only one GPU (RTX 4090).** AMD, Intel, RTX 50 / RTX 20–30 / GTX were tested only with simulated adapters in the setup program.
- The **0.5.1 rollback build** and the **first start after the clean install** ran without window focus (nobody at the PC), so NVIDIA
  DLSS generation itself was not observed there (both started correctly, DLSS-G initialised, no errors). The same rendering code
  generated ×2.00 in the focused beta.2 runs above.
- NVIDIA Reflex latency was not re-measured on beta.2 (13.1 ms on 0.6.0-beta.1, identical rendering code). AMD FSR latency not measured.
- Multiplayer, HDR, exclusive fullscreen and long play sessions with the release build were not tested.

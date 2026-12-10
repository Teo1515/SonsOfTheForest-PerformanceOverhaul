# Test report — 0.6.0-beta.3 (new setup design), 2026-12-10

Test PC: NVIDIA GeForce RTX 4090, Intel Core i9-13900K, Windows 11, 2560×1440 borderless 165 Hz VRR, the author's own game settings
(very high, game DLSS Super Resolution "Quality"), Sons of the Forest (Steam) with RedLoader 0.8.6 and ~20 other mods including the
Russian localization. Game runs used a copy of a save (never the real one); real saves were byte-identical after every run.

Tested files: `SonsOfTheForestPerformanceOverhaul_Setup.exe` SHA-256 `18902ddc0eb51b5f35fe0284f51995034111c4cb301b1f38a53289312d7e7189`
(.NET 10.0.16, self-contained), mod Preload `e3c13733…`, FrameGen `e8842def…` (release builds, no developer code).
The final EXE differs from the one used for the game runs only by the embedded setup guide (README text); self-tests and the
real-game checks were repeated with it. What changed against 0.6.0-beta.2: the setup program's interface (design «Showcase») and the version number of the Preload.
The Frame Generation code is identical (same FrameGen DLL `e8842def…`).

## Setup program
| Test | Result |
|---|---|
| Self-test, hermetic (simulated games: clean install, re-install, repair, uninstall, update from 0.5.1-alpha / 0.6.0-dev, rollback, offline, no RedLoader, other RedLoader version, simulated AMD / Intel / GTX GPUs, local HTTP server with and without Range, silent CLI, UI in RU and EN, NVIDIA license accepted / not accepted / declined, no developer strings in the release DLLs) | **106 passed, 0 failed** |
| Self-test without local SDK archives (offline paths: NVIDIA DLSS unavailable, AMD FSR installed) | **68 passed, 0 failed** |
| Self-test online, EXE run from a folder with Cyrillic letters and spaces (real NVIDIA Streamline download via HTTP Range, SHA-256 + NVIDIA signature; real RedLoader download + install) | **109 / 109 passed** |
| DLL planting: 11 invalid DLLs (`d3d12`, `dxgi`, `wintrust`, `dwmapi`, `version`, `uxtheme`, `gdiplus`, `comctl32`, `shell32`, `user32`, `kernelbase`) next to the EXE | ignored — windows, dark title bar and status work |
| Real game folder: status · update 0.6.0-beta.2 → beta.3 (1 file replaced, 18 unchanged) · repair · rollback to 0.5.1 · update · status, then status · repair · status with the final EXE | **51 + 21 checks, 0 failed**; other mods, the Russian localization, RedLoader, `UserData\*.cfg` and saves byte-identical at every step |
| Interface at 100 / 125 / 150 / 200 % scaling, RU and EN: 8 screens (update, AMD GPU, RedLoader missing, offline, progress, details, done, error) + 6 dialogs (NVIDIA license, RedLoader missing, uninstall, roll back, game running, done without DLSS) + all control states | rendered from the real EXE (own windows only); no clipped or overlapping text found |
| Responsiveness (100 %) | click on a mode / multiplier / language: ≈ 4–7 ms; whole window painted: ≈ 19–26 ms; one hover animation frame: < 0.5 ms |
| The EXE contains no image of the game (only the program icon); the cover art is read at run time from the user's own Steam library | confirmed |

## In the game
| Run | Engine FPS static / turning | Displayed | 1% low (static) | p99 (static) | Spikes ≥ 30 ms |
|---|---|---|---|---|---|
| NVIDIA DLSS FG (window in focus) | 95.3 / 79.3 | ×2.00 (Streamline presented/frame = 2) | 67.2 | 13.0 ms | 1 / 1 (31, 37 ms) |
| NVIDIA DLSS, generation off → on at runtime | 69.3 | ×2.00 after re-enable | 53.4 | 17.4 ms | 0 |
| AMD FSR FG (window **not** in focus) | 85.3 / 73.4 | ×2.00 (present count) | 48.2 | 16.4 ms | 2 / 3 (32–38 ms) |

- The log of both runs reports `Initialize v0.6.0-beta.3` with the generator from the user's settings; no errors.
- The AMD FSR run had no window focus (the game ran in the background), so its engine FPS is lower than in the focused beta.2 run
  (93.2 / 77.9); generation itself does not need focus and stayed at ×2.00. Off was not re-run: the rendering code is unchanged.

## Not confirmed / limits of this test
- **Only one GPU (RTX 4090).** AMD, Intel, RTX 50 / RTX 20–30 / GTX were tested only with simulated adapters in the setup program.
- **Windows display scaling was not switched on a real monitor** (both monitors of the test PC run at 100 %). The 125 / 150 / 200 %
  images are built the way Windows builds the window at that DPI (every size and font follows the window's DPI).
- Hover animations were checked by frame cost and timer logic, not recorded on screen.
- NVIDIA Reflex latency was not re-measured (13.1 ms on 0.6.0-beta.1, identical rendering code). AMD FSR latency not measured.
- Multiplayer, HDR, exclusive fullscreen and long play sessions with the release build were not tested.

# Benchmarks / Бенчмарки — v0.6.0 Beta

PC: NVIDIA GeForce RTX 4090, Intel Core i9-13900K, Windows 11, 2560×1440 borderless, 164.96 Hz VRR monitor, the author's own
"Very high" game settings, game DLSS upscaling "Quality". Copy of a save, player teleported to the same forest slope (grass,
ferns, trees), 120 s captures. Engine frame times: main-thread timestamps (test-kit mod, no hooks); displayed frames: frame
statistics of the presenting swapchain; latency: NVIDIA Reflex reports (simulation start → present), available in DLSS mode only;
memory: Windows performance data (no admin rights). Only runs where the game window really had the foreground were counted.
Measured with 0.6.0 (same rendering path as 0.6.0-beta.2 / beta.3) and 0.5.0/0.5.1; the release builds were re-checked in
[TEST_REPORT_0.6.0-beta.2.md](TEST_REPORT_0.6.0-beta.2.md) and [TEST_REPORT_0.6.0-beta.3.md](TEST_REPORT_0.6.0-beta.3.md).

## Off vs AMD FSR vs NVIDIA DLSS (static camera, window in focus)
| Mode / Режим | Engine FPS avg / 1% low | Frame time p50 / p99 / p99.9 / max, ms | **Displayed FPS** | Latency (Reflex) | GPU memory |
|---|---|---|---|---|---|
| Off / Выкл. | 81.6 / 57.0 | 12.2 / 15.9 / 19.6 / 32.6 | 81.6 | — | 5.51 GB |
| AMD FSR FG | 77.1 / 48.2 | 12.7 / 17.9 / 25.5 / 48.6 | **154.1 (×2.00)** | not measured | 6.54 GB |
| NVIDIA DLSS FG | 81.3 / 54.2 | 12.3 / 15.9 / 22.1 / 38.6 | **162.5 (×2.00)** | 14.5 ms | 6.78 GB |

## Camera turning 30°/s (window in focus)
| Mode | Engine FPS avg / 1% low | p50 / p99 / p99.9 / max, ms | Displayed FPS | Latency (Reflex) |
|---|---|---|---|---|
| AMD FSR FG | 78.1 / 52.4 | 12.7 / 17.4 / 20.7 / 33.1 | 156.2 (×2.00) | not measured |
| NVIDIA DLSS FG | 78.5 / 50.7 | 12.6 / 16.8 / 23.3 / 97.7 | 156.9 (×2.00) | 16.7 ms |

- In this scene the game is CPU-limited (GPU 3D engine ≈37–52 % busy): frame generation doubles the frames on screen.
- No periodic micro-stutter in any mode; spikes are single events (garbage collection, streaming).
- AMD FSR display pacing (60 FPS base): median 8.3 ms between shown frames, p99 9.3 ms.
- Stability: 21 min FSR + 12 min Off — no memory leak (process memory drift ≈ the same in both modes, GPU memory flat).

## v0.5.1 micro-stutter fix (DLSS, 180 s)
| Build | p99 frame time | Spikes per minute | Period |
|---|---|---|---|
| 0.5.0 | 81.9 ms | 60.3 | 1.01 s |
| 0.5.1 | 18.5 ms | 2.3 | none |
| Game without the mod | 19.1 ms | 2.7 | none |

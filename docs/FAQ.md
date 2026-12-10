# FAQ — Sons of the Forest Performance Overhaul 0.6.0 Beta

The most common questions and fixes are in the README: [English](../README.md#-faq-and-troubleshooting) ·
[Русский](../README_RU.md#-faq-и-решение-проблем). This page adds the technical background.

### Is this real frame generation or just a higher FPS number?
Real frame generation: **NVIDIA DLSS Frame Generation** (through NVIDIA Streamline 2.14.16) or **AMD FSR Frame Generation**
(AMD FSR SDK 2.4.0). Generated frames are inserted between rendered frames using the game's own depth, motion vectors and a
HUD-less image. The ×2 ratio was confirmed by independent counters: Present calls on the real swapchain, the swapchain's present
count and Streamline's `numFramesActuallyPresented = 2` (DLSS), the AMD frame-generation swapchain's statistics (FSR).

### Why is a D3D11 → D3D12 bridge needed?
The game renders only with Direct3D 11, while DLSS and FSR frame generation exist only for D3D12/Vulkan. Starting the game with
`-force-d3d12` renders a black screen (HDRP compute kernels are missing from the build). So the game keeps rendering in D3D11 and the
mod presents through its own D3D12 swapchain on the game window — see [ARCHITECTURE.md](ARCHITECTURE.md).

### Which GPUs are supported?
- **NVIDIA DLSS Frame Generation:** GeForce RTX 40 (×2) and RTX 50 (up to ×4); the maximum comes from the driver through Streamline.
- **AMD FSR Frame Generation:** any DirectX 12 GPU — NVIDIA, AMD or Intel (×2).
- Only a **GeForce RTX 4090** was tested on real hardware. Unsupported options are shown as *(N/A)* with the reason. See
  [COMPATIBILITY.md](COMPATIBILITY.md).

### Can I get ×3 or ×4?
Only with **NVIDIA DLSS Multi Frame Generation on GeForce RTX 50** (gating verified; ×3/×4 themselves untested — no RTX 50 was
available). An RTX 4090 reports `numFramesToGenerateMax = 1`, so a ×3 request runs as ×2. AMD FSR 3.1 frame generation produces one
frame (×2). The mod never fakes a multiplier and never duplicates frames.

### Generation stops when I Alt+Tab. Is that a bug?
No. NVIDIA DLSS Frame Generation does not generate while the game window is not in the foreground (an NVIDIA rule) and resumes by
itself. AMD FSR keeps generating in the background.

### Does it work in exclusive fullscreen?
The output is always a **borderless window**; an exclusive-fullscreen request of the game is handled as borderless.

### Is NVIDIA Reflex required?
With DLSS Frame Generation, Reflex low-latency mode is switched on automatically — Streamline refuses frame generation without it.
AMD FSR mode has no Reflex / Anti-Lag (latency in FSR mode was not measured).

### Why does the setup program ask me to accept NVIDIA's license?
NVIDIA's DLSS Frame Generation and Reflex files are not part of this project. They belong to NVIDIA and are downloaded from NVIDIA's
official release under NVIDIA's licenses (NVIDIA RTX SDKs License, NVIDIA Reflex SDK License, MIT for Streamline). The setup
downloads them only after you accept; the license texts are shown by its **Licenses** button. Declining leaves AMD FSR available.

### What does it cost?
On the test PC: ≈5 % of the engine frame rate with AMD FSR, ≈0 % with NVIDIA DLSS; about +1 GB of video memory; nothing when
FRAME GENERATION is **Off** (after a restart no hooks are installed at all). Details: [BENCHMARKS.md](BENCHMARKS.md).

### I had a stutter every second in 0.5.0.
A bug in 0.5.0 (a per-second search of the whole scene for the graphics menu). Fixed in 0.5.1: p99 frame time 81.9 ms → 18.5 ms,
the same as the game without the mod (19.1 ms).

### Does it change game files, settings or saves?
No original game file is modified; the mod only adds its own files. Its setting is `UserData\SotfPerfOverhaul.cfg`. Saves, the
game's settings, RedLoader, other mods and the Russian localization are never changed. **Uninstall** in the setup program removes
everything of the mod.

### Do I need the Russian localization?
No. Only RedLoader is required. The mod works with any game language and with or without other mods.

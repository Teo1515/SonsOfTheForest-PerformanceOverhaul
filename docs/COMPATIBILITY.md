# GPU compatibility / Совместимость видеокарт — v0.6.0 Beta (0.6.0-beta.2)

**Only one GPU has been tested on real hardware: NVIDIA GeForce RTX 4090** (Windows 11, driver 610.88, 2560×1440, 165 Hz VRR).
Everything else in this table is what the official SDKs state — **not verified** by tests of this project.
**Реально протестирована только NVIDIA GeForce RTX 4090.** Остальное — по официальной документации SDK, **не проверено**.

| GPU | NVIDIA DLSS Frame Generation | AMD FSR Frame Generation | Status / Статус |
|---|---|---|---|
| NVIDIA GeForce RTX 50 (Blackwell) | ×2 … ×4 (Multi Frame Generation; the maximum is read from Streamline at the first start) | ×2 | not tested / не проверено |
| NVIDIA GeForce RTX 40 (Ada) | **×2** (×3/×4 locked: NVIDIA allows MFG only on RTX 50) | **×2** | **RTX 4090 tested** / проверено на RTX 4090 |
| NVIDIA GeForce RTX 20 / 30 | locked: NVIDIA DLSS Frame Generation requires RTX 40/50 | ×2 | not tested |
| NVIDIA GTX 16 / 10 and older | locked | ×2 if the GPU runs D3D12 (feature level 12.0) | not tested |
| AMD Radeon RX 5000 – 9000 | locked (NVIDIA only) | ×2 (FSR 3.1.x frame generation; RX 9000 may get AMD's FSR 4 frame generation through the same API) | not tested |
| Intel Arc | locked (NVIDIA only) | ×2 | not tested |
| Integrated graphics | locked | technically ×2, not recommended (base frame rate too low) | not tested |

Rules the mod and the setup program follow:
- A technology the GPU cannot run is **locked with the reason** in the setup program and in the game menu; nothing is forced, no GPU spoofing.
- NVIDIA DLSS Frame Generation also requires Windows **hardware-accelerated GPU scheduling (HAGS)** and NVIDIA Reflex (enabled automatically).
- Real ×3/×4 on RTX 40 / AMD / Intel is **not available** through any official technology: FSR 3.1 generates one frame (checked in the SDK source), Intel XeSS-FG one frame on non-Intel GPUs, DLSS MFG is RTX 50 only.
- AMD FSR Frame Generation was designed for a base frame rate of **60 FPS or more**; below that, artifacts increase.

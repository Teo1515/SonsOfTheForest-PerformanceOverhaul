# Architecture

This document describes the code in `src/SotfPerf.Preload` and `src/SotfPerf.FrameGen`: the verified 0.5.1 design, plus what branch `dev/0.6` adds. Everything marked **0.6** is in development and **not verified in game**.

## Why a bridge

- *Sons of the Forest* uses Unity 2022.2.16f1 with HDRP and IL2CPP, and renders with **Direct3D 11** (feature level 11.1).
- Starting it with `-force-d3d12` creates a D3D12 device, but HDRP renders a black frame. The log shows `Kernel 'KDepthDownsample8DualUav' not found` 5958 times, and Crest's `ClearToBlack` fails.
- DLSS Frame Generation (Streamline/NGX) and FSR frame generation run only on D3D12 or Vulkan.

So the game stays on D3D11. Presentation moves to a D3D12 swapchain that the mod owns. Every input that frame generation needs is taken directly from HDRP through RedLoader:
- depth (reversed-Z);
- camera and object motion vectors;
- non-jittered matrices and jitter;
- a HUD-less colour buffer, i.e. the frame before uGUI.

Several alternatives (a native D3D12 game mode, upscaler-only paths, colour-only interpolation) were evaluated during research; the present bridge was chosen.

## Components

| Component | Assembly | Loaded by | Role |
|---|---|---|---|
| Patcher | `SotfPerfOverhaul.Preload.dll` (net6.0) | RedLoader **patcher stage** (`BasePatcher.Initialize()` inside `il2cpp_init`, about 1.4 s after process start, before Unity creates its D3D11 device) | DXGI/D3D11 hooks, the D3D11->D3D12 bridge, the Streamline (and 0.6 FSR) integration, the crash sentinel, built-in frame timing |
| Mod | `SotfPerfOverhaul.FrameGen.dll` (net6.0) | RedLoader mod stage (about 5.6 s after start) | HDRP capture (depth, MV, HUD-less, camera constants), Reflex simulation markers, the native menu rows |
| NVIDIA runtime | `sl.interposer`, `sl.common`, `sl.dlss_g`, `sl.reflex`, `sl.pcl`, `nvngx_dlssg` | the patcher, via `LoadLibrary` after signature checks | DLSS-G, Reflex, PCL |
| AMD runtime (**0.6**) | `amd_fidelityfx_loader_dx12`, `amd_fidelityfx_framegeneration_dx12` | the patcher (`LoadLibraryExW`) | FSR frame generation |

The mod reaches the patcher through reflection on `SotfPerf.Preload.Api`. It gets delegates plus one unmanaged render-event function pointer. The mod's behaviour depends on the patcher:
- Patcher loaded, bridge inactive (for example Frame Generation = Off): the mod only adds the menu row.
- Patcher assembly not loaded at all: the mod does nothing.

## Start-up sequence (patcher)

1. If `_Redloader\Patchers\SotfPerfOverhaul.Preload.off` exists, the patcher returns immediately (emergency switch).
2. **Mode decision.** The patcher reads `<Game>\UserData\SotfPerfOverhaul.cfg`:
   - `frame_generation = "Off" | "DLSSG"`; **0.6** adds `"FSR"`;
   - **0.6** also reads `frame_multiplier = 2..8 | "auto"`.

   Developer override files next to the DLL: `.bridge.on` (bridge only), `.fg.on` (DLSS-G), **0.6** `.fsr.on`, `.nounload`, `.reflex.off`, `.trace.on`.
3. **Crash sentinel** (`Health.OnStart`, see below). If it reports auto-disabled, the mode becomes `off`.
4. **0.6:** `Caps.Init` reads the capability cache, the installed DLLs and the Windows HAGS setting. These are read-only checks and install no hooks.
5. **Off means no hooks at all.** The patcher returns before patching anything, so the game runs its original pipeline.
6. Otherwise the patcher redirects `UnityPlayer.dll`'s import of `GetProcAddress` (IAT patch). UnityPlayer loads D3D11/DXGI dynamically, so this is enough to wrap `CreateDXGIFactory*` and `D3D11CreateDevice`.
   - The first non-video D3D11 device is remembered as Unity's device. Only that device's swapchain is bridged. RedLoader's splash window has its own D3D11 swapchain, which passes through untouched (this fixed a start-up hang on 2026-12-08).
   - The DXGI factory vtable is patched **once**, for `CreateSwapChain` and `CreateSwapChainForHwnd`.

## Bridge creation (`Bridge.TryCreate`, inside Unity's `CreateSwapChainForHwnd`)

1. The bridge needs Unity's back-buffer format to be `R8G8B8A8_UNORM`. Otherwise it passes through.
2. It opens a D3D12 device on the **same adapter** (matched by LUID) and creates a direct command queue.
   - DLSS-G mode: Streamline is initialised first (`slInit`). The DXGI factory and D3D12 device are created through `sl.interposer`, so they are SL proxies. Unity's D3D11 objects are never proxied.
   - **0.6** FSR mode: plain DXGI/D3D12 objects; Streamline is not loaded at all.
3. It creates **our swapchain on the real game window**: flip-model `FLIP_DISCARD`, 3 buffers, `R8G8B8A8_UNORM`. `ALLOW_TEARING` is kept if Unity asked for it.
   - Without Streamline, the swapchain gets the `FRAME_LATENCY_WAITABLE` flag, and Unity receives our waitable object.
   - With DLSS-G there is no waitable flag, because the SL pacer owns it. Unity is paced by `slReflexSleep`.
   - **0.6** FSR mode: the swapchain is AMD's frame-generation swapchain (`ffxCreateContextDescFrameGenerationSwapChainForHwndDX12`).
4. It creates a **ring of 3 slots** of shared textures for 4 kinds of data:

   | Kind | Format |
   |---|---|
   | colour with UI | `R8G8B8A8` |
   | HUD-less colour | `R8G8B8A8` |
   | depth | `R32_FLOAT` |
   | motion vectors | `R16G16_FLOAT` |

   - They are D3D12 committed resources with `HEAP_FLAG_SHARED`, opened in D3D11 with `OpenSharedResource1`.
   - If a format/flag combination fails, typeless variants and `SIMULTANEOUS_ACCESS` are tried. D3D11 opens R32F/RG16F only with that flag.
   - Only the colour texture is mandatory.
5. It creates two shared fences: *ready* (D3D11 -> D3D12) and *done* (D3D12 -> D3D11).
6. Unity's own D3D11 swapchain is created on a **hidden dummy window** of the same size.

If any step fails, the bridge tears down and Unity gets its normal swapchain on the real window.

### Per-instance swapchain hooks (`SwapHooks.cs`)

Hooked swapchains get a **private copy of their vtable**. DXGI's shared vtable is never modified.

Before 0.5.0, the shared table was patched. On 2026-12-09 at 01:59 this crashed the game with a stack overflow (`0xc00000fd`) in `nvwgf2umx.dll`: another hooker saved our hook as its "original", and Present recursed endlessly.

- **Unity swapchain:**
  - `Present`/`Present1` run the bridge;
  - `ResizeBuffers` runs the bridge resize;
  - `SetFullscreenState`/`GetFullscreenState` report a consistent fake answer, because the bridge stays borderless;
  - `GetFrameLatencyWaitableObject` and `SetMaximumFrameLatency` are forwarded to our swapchain when it has a waitable object;
  - `ResizeBuffers1` is passed through.
- **Display swapchain** (the native swapchain behind SL's proxy): `Present`/`Present1` only, to count frames actually sent to the display.

## Per-frame flow

```
MAIN THREAD (Unity)                         RENDER THREAD (Unity)                          GPU / other threads
-------------------                         ---------------------                          -------------------
FrameGenMod.OnUpdate
  Api.BeginFrame -> slGetNewFrameToken,
  slReflexSleep, PCL SimulationStart
beginContextRendering -> PCL SimEnd,
  RenderSubmitStart
HDRP renders the world camera
  CapturePass (custom pass,          --->   plugin event EvtConstants:
  BeforePostProcess):                         Bridge.SetConstants -> copy depth/MV
  blit depth -> own R32F RTHandle,            (render-size box) into the NEXT slot's
  blit MV -> own RG16F RTHandle,              shared textures
  fill FrameConstants (ring of 8)
endCameraRendering (last screen camera):
  Blit CameraTarget -> HUD-less RT
  (sized to the swapchain, before uGUI)
endContextRendering -> PCL RenderSubmitEnd
uGUI (Screen Space Overlay) draws HUD
Unity Present ------------------------>   PresentHook -> Bridge.Frame(slot s):
                                            [runtime DLSS-G load/unload if requested]
                                            D3D11: wait fence "done"(s); CopyResource
                                              back buffer -> shared colour(s);
                                              HUD-less RT -> shared HUD-less(s) if same size;
                                              Signal "ready"(v); Flush
                                            D3D12: queue Wait "ready"(v); record
                                              barriers + copy colour -> our back buffer;
                                              [0.6 FSR: ffxConfigure + PrepareV2 recorded]
                                              ExecuteCommandLists
                                            DLSS-G: slSetConstants, slSetTagForFrame        --> Streamline/driver:
                                              (depth, MV, HUD-less; ValidUntilPresent),          real + generated frame,
                                              PCL PresentStart                                   paced by SL/driver
                                            Present(our swapchain); PCL PresentEnd
                                            Signal "done"(v) AFTER Present
                                          dummy-window Present(sync 0) -> result masked
                                            (e.g. DXGI_STATUS_OCCLUDED hidden from Unity)
```

Key properties:
- **Only textures owned by the mod are ever handed to the bridge.**
  - HDRP may re-create its buffers at any time: same `RenderTexture` object, new native texture. Copying from a cached HDRP pointer crashed the D3D11 driver on 2026-12-08 at 23:24.
  - For that reason depth and MV are blitted 1:1 into the mod's own `RTHandle`s (`HDUtils.BlitCameraTexture`). Replaced HUD-less RTs are destroyed only after 10 or more frames.
- **Camera constants** come from HDRP's own `mainViewConstants` for this frame:
  - non-jittered projection;
  - `clipToPrevClip = prevViewProj * nonJitteredViewProj^-1`;
  - camera position and axes;
  - `taaJitter`, near/far, vertical FOV;
  - a `reset` flag on the first frame or on history reset.

  Constants are set once per frame. Streamline conventions: `mvecScale = (-1, -1)`, because HDRP motion vectors are UV deltas "current minus previous"; `depthInverted = true`; `cameraMotionIncluded = true`.
- The HUD-less copy is used only if its size equals the swapchain size. Below native resolution in borderless mode, Unity scales at present time, so the mod scales the HUD-less blit to the swapchain size. This fix was part of 0.5.0.
- **Hysteresis:** with missing inputs (for example on loading screens) DLSS-G turns off at once. It turns back on after 3 valid frames.
- **First-person overlay:** there is optional support for a separate first-person camera whose depth/MV are composited by a D3D11 compute shader compiled with `d3dcompiler_47`. It is inactive in *Sons of the Forest*, where one camera (`MainCameraFP`) renders both world and arms.

## Threads

| Thread | Work |
|---|---|
| Unity main thread | `FrameGenMod.OnUpdate`: frame token, `slReflexSleep`, PCL simulation markers, menu row injection, camera check once per second |
| Unity render thread | HDRP custom pass and render events (`Bridge.SetConstants`), all bridge work inside Unity's `Present` (under `Bridge.Lock`), Streamline constants/tags |
| Streamline / driver | DLSS-G presentation and pacing of real and generated frames (internal to Streamline) |
| **0.6** AMD FSR swapchain | AMD's own pacing threads. Generation is dispatched through a callback during `Present` |
| `SotfPerf log writer` (background) | Writes queued log lines. Since 0.5.1 no file I/O happens on frame-critical threads |
| `SotfPerf request watcher` (background) | Polls developer request files (frame capture, buffer dump) every 0.5 s |
| `SotfPerf flip stats` (background, only during a capture) | Polls the real swapchain's frame statistics about every 0.25 ms |
| Thread pool | Writes FrameLog results; **0.6** writes the capability cache |

## Streamline (DLSS-G) integration

- **Signature checks before loading.** Every Streamline DLL must pass `WinVerifyTrust`, and its signer must be `O=NVIDIA Corporation` (DLSS-G checklist §17).
- **`slInit` settings:**
  - engine `eUnity`, version `2022.2.16f1`, the mod's own project ID, no application ID;
  - render API D3D12;
  - features DLSS-G, Reflex and PCL;
  - flags `eDisableCLStateTracking | eUseDXGIFactoryProxy | eUseFrameBasedResourceTagging`;
  - no OTA downloads.
  - The factory proxy keeps Streamline from hooking DXGI process-wide.
- `slIsFeatureSupported(DLSS-G)` runs before anything else. Then `slSetD3DDevice` and Reflex `eLowLatency`.
- `slDLSSGGetState` is polled every 120 frames for status, `numFramesActuallyPresented` and `numFramesToGenerateMax`.
- **Turning DLSS-G off at runtime unloads it.** After 5 presented frames in mode off, the bridge waits idle, releases the swapchain, calls `slSetFeatureLoaded(DLSS-G, false)` and re-creates the swapchain (DLSS-G guide §18). Loading works the other way round. Swapchain re-creation took 34–65 ms in tests.
  - Releasing the swapchain in the same frame crashed on 2026-12-09 at 02:06 (`0xc0000409`).
- **Resize:** DLSS-G is set off and 3 presents are made before `ResizeBuffers` (guide §12/§17). Tags are cleared before the shared textures are re-created.
- **Failure handling:** any Streamline error goes through `Fg.Fail`. DLSS-G is switched off and the bridge keeps presenting.
- **0.6 multiplier:**
  - `numFramesToGenerate` is clamped to `numFramesToGenerateMax` as reported by Streamline. An RTX 4090 reports 1, i.e. x2 only.
  - `eDynamic` is requested only if `bIsDynamicMFGSupported` is set.
  - A multiplier change is applied live.

## AMD FSR frame generation (0.6, not verified in game)

- Uses AMD's signed `amd_fidelityfx_loader_dx12.dll` and `amd_fidelityfx_framegeneration_dx12.dll` from FSR SDK 2.4.0. The current dev code does **not** check their signatures.
- The swapchain on the real window is AMD's frame-generation swapchain. The FG context is created with `ENABLE_DEPTH_INVERTED`; display size and maximum render size both equal the swapchain size.
- **Per frame**, recorded into the bridge's command list:
  - `ffxConfigure`: on/off, HUD-less colour for UI detection, a dispatch callback, `frameID`;
  - `ffxDispatchDescFrameGenerationPrepareV2` with:
    - depth and MV;
    - render size;
    - jitter and `motionVectorScale = (-renderW, -renderH)`;
    - frame-time delta;
    - near/far/FOV;
    - camera position and axes.
- The swapchain calls back during `Present` to dispatch generation. The output is x2 only (`MaxMultiplier = 2`).
- **Exclusivity:** only one backend runs per game start. DLSS-G and FSR are never loaded together, and switching between them needs a restart. Streamline is not loaded in FSR mode, so there is no Reflex in FSR mode.
- On resize the FG context is destroyed and re-created. Shutdown follows the SDK order: generation off, FG context, swapchain context, last COM reference.

## Capability detection (0.6)

`Caps.cs` collects what this PC can run, from the most authoritative source to the least:
1. Results from this session: Streamline support, `numFramesToGenerateMax`, dynamic MFG, the FSR provider.
2. The cache `_Redloader\Patchers\SotfPerfOverhaul.caps.json`, written by an earlier session.
3. Static facts: the DXGI adapter (vendor/device/name), the Windows `HwSchMode` (HAGS) registry value (read only), and which DLLs are installed.

Rule: a multiplier above x2 is offered only when Streamline itself reported it. No GPU is spoofed.

## Menu integration (`FrameGenMenu.cs`)

- **Hook (0.5.1):** a Harmony postfix on `Sons.Gui.Options.GraphicsOptionsGui.OnPostEnable` queues the panel. The row is injected on the following frames, with up to 300 tries.
  - 0.5.0 instead called `Object.FindObjectsOfType<GraphicsOptionsGui>()` once per second. In the world that cost 70–137 ms of main-thread time per call and caused the 1-second micro-stutter (STUTTER_REPORT.md).
  - If the Harmony patch fails, a fallback search runs every 2 s, and only while the cursor is visible.
- **Row construction:** the game's DLSS row (`DlssOptionGui._optionGuiRoot`) is cloned right below itself, with its localisation components removed. The clone keeps the game's `SonsDropdown` arrows and sounds.
  - Language (EN/RU) is detected from Cyrillic text in the panel.
  - The word for "Off" is taken from the game's own rows.
- **Values:** `NVIDIA DLSS FRAME GENERATION` and Off. **0.6** adds `AMD FSR FRAME GENERATION` and the *GENERATION MULTIPLIER* row.
  - Unavailable modes are labelled with the reason, for example "TURN ON HARDWARE-ACCELERATED GPU SCHEDULING", and are **not saved**.
- **Saving:** writes `UserData\SotfPerfOverhaul.cfg`. The live part goes through `Api.SetFgWanted`, which only affects the backend this session started with.
- **Labels:**
  - *(AFTER RESTART)*;
  - *(FULLY OFF AFTER RESTART)*;
  - *(OFF AFTER CRASHES)*;
  - *(N/A)*.

## Health sentinel (`Health.cs`)

Files next to the patcher:
- `SotfPerfOverhaul.running` exists only while a hooked session runs. A clean quit (`OnApplicationQuit` -> `Api.Shutdown`) removes it.
- The marker text is `started` until the session reaches **600 clean frames**: 600 frames without Streamline errors, or 600 bridged frames without DLSS-G. After that it is `healthy`.

How failures are counted:
- If the marker is left over at start, the previous session died.
  - A `started` marker counts as an **early** failure.
  - A `healthy` marker counts as a **late** failure.
  - The counters are kept in `SotfPerfOverhaul.health`.
- **2 early failures in a row, or 3 late failures in a row,** write `SotfPerfOverhaul.autodisabled` with the reason. The next starts then use the original pipeline with no hooks.

Re-arming:
- Selecting frame generation in the menu again calls `Health.Reset`, which takes effect at the next start.
- Deleting the `.autodisabled` file has the same effect.
- A fresh installation or **Repair** in the setup program clears the state files.

## Files installed into the game

Installed by the setup program `SonsOfTheForestPerformanceOverhaul_Setup.exe`. Every file is recorded with its SHA-256 in
`_Redloader\Patchers\SotfPerfOverhaul.install.json` (used by Repair / Update / Uninstall):

| Path (relative to the game folder) | Origin |
|---|---|
| `_Redloader\Patchers\SotfPerfOverhaul.Preload.dll` | this project |
| `_Redloader\Patchers\SotfPerfOverhaul.ffx\amd_fidelityfx_loader_dx12.dll`, `amd_fidelityfx_framegeneration_dx12.dll` | AMD FSR SDK 2.4.0, unmodified, AMD-signed (bundled) |
| `_Redloader\Patchers\SotfPerfOverhaul.sl\sl.interposer.dll`, `sl.common.dll`, `sl.dlss_g.dll`, `sl.reflex.dll`, `sl.pcl.dll`, `nvngx_dlssg.dll` | NVIDIA Streamline 2.14.16, unmodified, NVIDIA-signed — downloaded from NVIDIA's release only after the user accepts NVIDIA's license terms (NVIDIA GPUs only) |
| `_Redloader\Patchers\SotfPerfOverhaul.licenses\*` | license texts (MIT of this project, AMD, NVIDIA, RedLoader notice) |
| `Mods\SotfPerfOverhaul.FrameGen.dll`, `Mods\SotfPerfOverhaul.FrameGen\manifest.json` | this project |
| `UserData\SotfPerfOverhaul.cfg` | written by the setup program and by the in-game menu |

Created at runtime:
- In `_Redloader\Patchers\`: `SotfPerfOverhaul.running`, `.health`, `.autodisabled` (crash sentinel), `.caps.json` (capability
  cache) and `.Preload.off` (the emergency switch of the setup program).
- Logs in `_Redloader\Patchers\SotfPerfOverhaul.logs\`: `preload\` (30 most recent sessions) and `sl\`.
- Backups of replaced files and of the settings: `<game>\SotfPerfOverhaul.backup\<time>\`.

Original game files and saves are never modified.

## Developer-only components (never shipped)

These are compiled **only** into developer builds (`-p:SotfDev=1`, symbol `SOTF_DEV`) and are absent from every release:
- `FrameLog.cs` + `RequestWatcher.cs` (patcher): frame-statistics capture (engine frames, Present calls, display-side statistics)
  started by request files; release builds contain only no-op stubs whose calls the compiler removes.
- `DevUiTest.cs` (menu mod): a scripted menu self-test driver.
- Test switch files next to the patcher (`*.trace.on`, `*.bridge.on`, `*.fg.on`, `*.fsr.on`, `*.nounload`, `*.reflex.off`, `*.fsr.async`).
- All of them are activated only by a `SotfPerfOverhaul.devroot` file written by the developer's test runner.
The developer test mod (frame timer + scripted test commands) and the diagnostics probe are not part of the public repository.

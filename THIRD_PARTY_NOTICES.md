# Third-party notices — Sons of the Forest Performance Overhaul 0.6.0 Beta (0.6.0-beta.2)

This project's own code is C# written for this mod — **MIT License**, © 2026 TEO ([LICENSE](LICENSE)). The MIT license covers only that
own code, never the components below. No third-party
source code is copied into it. GPL projects (OptiScaler, dlssg-to-fsr3, Special K) were looked at during research only.
What follows lists every third-party component the mod or the setup program **uses, downloads or ships**, and under which terms.

## Shipped inside `SonsOfTheForestPerformanceOverhaul_Setup.exe`

### AMD FSR SDK 2.4.0 — frame generation DLLs (redistributed, unmodified)
- Files: `amd_fidelityfx_loader_dx12.dll`, `amd_fidelityfx_framegeneration_dx12.dll` from `Kits/FidelityFX/signedbin` of the
  official release github.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK (v2.4.0). Installed to
  `_Redloader\Patchers\SotfPerfOverhaul.ffx\`; the setup and the mod check the pinned SHA-256 and the *Advanced Micro Devices, Inc.*
  Authenticode signature before installing / loading them.
- License: the SDK's `license.md` lists these signed binaries among the files under the **MIT license**
  (Copyright © Advanced Micro Devices, Inc.). The full SDK license and AMD's third-party notice are installed next to the mod as
  `_Redloader\Patchers\SotfPerfOverhaul.licenses\AMD_FSR_SDK_license.md` and `AMD_FSR_SDK_3rdpartynotice.md`.
  The rest of the SDK (not shipped) is under AMD's binary-redistribution license, which also forbids reverse engineering; this
  project does not reverse-engineer AMD software — it uses the documented FSR API headers.

### .NET 10 runtime and Windows Forms (self-contained setup program)
- The setup program is a self-contained .NET 10 (LTS) single-file application; it contains the .NET runtime and Windows Forms libraries.
- License: **MIT**, Copyright © .NET Foundation and Contributors (runtime 10.0.16). The license texts and the runtime's third-party notices
  are included in the release ZIP and in `installer/docs/licenses/dotnet/` (`DOTNET_RUNTIME_LICENSE.txt`, `DOTNET_WINDOWSDESKTOP_LICENSE.txt`,
  `DOTNET_RUNTIME_THIRD-PARTY-NOTICES.txt`); online:
  github.com/dotnet/runtime/blob/main/THIRD-PARTY-NOTICES.TXT and github.com/dotnet/winforms/blob/main/THIRD-PARTY-NOTICES.TXT.

## Downloaded by the setup program from the official sources (not shipped by this project)

### NVIDIA Streamline 2.14.16 — DLSS Frame Generation, Reflex, PCL
- Source: the official release asset `streamline-sdk-v2.14.16.zip` of github.com/NVIDIA-RTX/Streamline (276,016,170 bytes,
  SHA-256 `32041e51db0cab709a271b72a352281b690c2abbd669a827809401a5dd23956b`). Only the needed files are read (HTTP range
  requests); each DLL is installed only after its pinned SHA-256 and an *NVIDIA Corporation* Authenticode signature were checked,
  and the mod checks the signature again before loading.

  | File | License |
  |---|---|
  | `sl.interposer.dll`, `sl.common.dll`, `sl.dlss_g.dll`, `sl.reflex.dll`, `sl.pcl.dll` | Streamline SDK — **MIT** (Copyright © 2023 NVIDIA CORPORATION), `license.txt` of the SDK |
  | `nvngx_dlssg.dll` (DLSS Frame Generation) | **NVIDIA RTX SDKs License** (`bin/x64/nvngx_dlss.license.txt` of the SDK) |
  | NVIDIA Reflex (inside Streamline) | NVIDIA Reflex SDK license (`bin/x64/reflex.license.txt` of the SDK) |

- This project does not redistribute NVIDIA binaries. They are fetched by the user's own setup run from NVIDIA's public release
  **only after the user accepts NVIDIA's license terms** (dialog; silent mode `--accept-nvidia-license`) and are subject to them.
  The texts (`NVIDIA_RTX_SDKs_LICENSE.txt`, `NVIDIA_Reflex_SDK_LICENSE.txt`, `Streamline_SDK_license_MIT.txt`) are shown by the
  setup's **Licenses** button and installed next to the mod (`SotfPerfOverhaul.licenses`). The mod's C# binding (`src/SotfPerf.Preload/Sl.cs`) follows the MIT-licensed Streamline
  headers. DLSS is used only on NVIDIA GPUs, NVIDIA's technical limits are respected (no GPU spoofing, the frame-generation
  multiplier is the one reported by the driver).
- *This product uses NVIDIA DLSS Frame Generation and NVIDIA Reflex. NVIDIA, GeForce, RTX, DLSS and Reflex are trademarks and/or
  registered trademarks of NVIDIA Corporation in the U.S. and other countries.*

### RedLoader 0.8.6 — mod loader (required)
- Source: github.com/ToniMacaroni/RedLoader, release asset `Redloader.zip` (36,770,854 bytes, SHA-256
  `1429bee2fe6a5b1b82bb06a447762b09e9faf077138966fbfe65c687123fd4eb`), installed unmodified only when missing and only after the
  user agrees. License: **GNU LGPL-2.1**. The setup never modifies, replaces or uninstalls an existing RedLoader.

## Used at build time only (never copied into the output)

| Component | Role | License |
|---|---|---|
| RedLoader / SonsSdk (`RedLoader.dll`, `SonsSdk.dll`) | mod API, patcher stage | LGPL-2.1 |
| HarmonyX (`0Harmony.dll`, shipped with RedLoader) | runtime method patching of the graphics menu | MIT |
| Il2CppInterop (shipped with RedLoader) | IL2CPP interop | LGPL-3.0 |
| *Sons of the Forest*, Unity, HDRP interop assemblies (generated by RedLoader from the user's game) | compile-time references | property of Endnight Games / Unity Technologies — **never included in this repository or any package** |

## Not used / not distributed
- No Intel component (XeSS frame generation was evaluated in research only).
- No game assets, game code, decompiled game sources, shaders or textures are included anywhere in this project.

## Trademarks
*Sons of the Forest* is a trademark of Endnight Games. NVIDIA, GeForce, RTX, DLSS and Reflex are trademarks of NVIDIA Corporation.
AMD, Radeon, FidelityFX and FSR are trademarks of Advanced Micro Devices, Inc. Intel and Arc are trademarks of Intel Corporation.
Unity is a trademark of Unity Technologies. Steam is a trademark of Valve Corporation. This unofficial fan-made mod is not
affiliated with or endorsed by any of them.

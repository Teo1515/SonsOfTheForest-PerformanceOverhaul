# Building from source / Сборка из исходников

## Prerequisites
| What | Why |
|---|---|
| Windows 10/11 x64 | the mod is Windows-only (D3D11 → D3D12 bridge) |
| **.NET 6 SDK** | the mod projects target `net6.0` — the runtime that RedLoader hosts inside the game |
| **.NET 10 SDK** | the setup program (`installer/`, `net10.0-windows`, self-contained single EXE) |
| *Sons of the Forest* (Steam) with **RedLoader 0.8.6**, started once | compile-time references are read from `<game>\_Redloader\` (never copied) |
| AMD FSR SDK **2.4.0** (github.com/GPUOpen-LibrariesAndSDKs/FidelityFX-SDK) | only to package the setup: its signed frame-generation DLLs are embedded |
| NVIDIA Streamline SDK **2.14.16** | not needed to build; the setup downloads the runtime files for the user. Optional for offline tests |

No C/C++ toolchain is needed: the native-level code is C# (`unsafe`, function pointers, raw COM vtables).

## 1. The mod (patcher + menu mod)
Tell the build where the game is — either on the command line or in an **untracked** `local.props` in the repository root
(it is listed in `.gitignore`):

```xml
<Project>
  <PropertyGroup>
    <GameDir>C:\Program Files (x86)\Steam\steamapps\common\Sons Of The Forest</GameDir>
  </PropertyGroup>
</Project>
```

```
dotnet build src/SotfPerf.Preload/SotfPerf.Preload.csproj   -c Release -p:GameDir="<game folder>" -p:OutDir="<out>\preload\"
dotnet build src/SotfPerf.FrameGen/SotfPerf.FrameGen.csproj -c Release -p:GameDir="<game folder>" -p:OutDir="<out>\framegen\"
```

- **Release builds contain no developer code.** Developer builds (`-p:SotfDev=1`) add test switches, request files, the
  frame-statistics capture and a menu self-test driver; they are activated only by a `SotfPerfOverhaul.devroot` file written by the
  developer's own test runner. Never distribute developer builds.
- Builds are deterministic and path-mapped (`/_/src/...`): no local folder names end up in the DLLs.
- Manual install for testing: `SotfPerfOverhaul.Preload.dll` → `<game>\_Redloader\Patchers\`; `SotfPerfOverhaul.FrameGen.dll` →
  `<game>\Mods\` and its `manifest.json` → `<game>\Mods\SotfPerfOverhaul.FrameGen\`. Players should always use the setup program.

## 2. The setup program
`installer/make_package.ps1` stages the payload from **pinned** inputs (every file is checked against the SHA-256 written in the
script), publishes the single EXE and writes `SHA256SUMS.txt` and screenshots:

```
powershell -ExecutionPolicy Bypass -File installer\make_package.ps1 -Version 0.6.0-beta.2
```

Inputs it expects (update the pins after you rebuild the mod — your build will have different hashes):
- `build\release\<version>\{preload,framegen}\` — the release build from step 1;
- `build\release\0.5.1-public\{preload,framegen}\` — the rollback target (source: tag `v0.5.1`);
- `third_party\fidelityfx-sdk-2.4.0\FidelityFX-SDK-2.4.0\` — the AMD FSR SDK (signed DLLs + license files);
- `installer\docs\licenses\` — the license texts installed next to the mod.

NVIDIA Streamline files are **never** embedded (the script refuses); the setup downloads them from NVIDIA's official release after
the user accepts NVIDIA's license terms.

Self-test of a built EXE (hermetic; `--online` adds one real download of each official release):

```
SonsOfTheForestPerformanceOverhaul_Setup.exe --selftest <new empty folder> --sl-zip <streamline-sdk-v2.14.16.zip> --rl-zip <Redloader.zip>
```

## Project layout
```
src/SotfPerf.Preload/    RedLoader patcher (SotfPerfOverhaul.Preload.dll): D3D11 -> D3D12 bridge, NVIDIA Streamline / DLSS-G + Reflex,
                         AMD FSR frame generation, crash sentinel, capability detection
src/SotfPerf.FrameGen/   RedLoader mod (SotfPerfOverhaul.FrameGen.dll): HDRP inputs (depth, motion vectors, HUD-less colour,
                         camera constants), Reflex markers, the FRAME GENERATION / GENERATION MULTIPLIER menu rows
installer/               setup program (WinForms, .NET 10): detection, install/update/repair/uninstall/rollback, downloads, self-test
docs/                    user documentation, benchmarks, architecture
```

---

**Кратко по-русски:** мод собирается .NET 6 SDK (`dotnet build ... -p:GameDir="<папка игры>"` или `local.props`), установщик —
.NET 10 SDK (`installer\make_package.ps1`). Релизные сборки не содержат отладочного кода; отладочная сборка — только с
`-p:SotfDev=1` и никогда не распространяется. Файлы NVIDIA в установщик не встраиваются.

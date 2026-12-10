# Changelog — Sons of the Forest Performance Overhaul

Author: **TEO**. Legend: 🟢 Added · 🟡 Fixed / changed · 🔴 Removed

## v0.6.0-beta.2 — Public Release Candidate (2026-12-09)
**English**
🟢 MIT license for the mod's own source code (author TEO); third-party components keep their own licenses (THIRD_PARTY_NOTICES.md).
🟢 NVIDIA license notice in the setup program: NVIDIA files are downloaded only after you accept NVIDIA's terms (dialog; silent mode `--accept-nvidia-license`); NVIDIA RTX SDKs and Reflex license texts and NVIDIA attribution are installed with the mod.
🟢 DISCLAIMER, SECURITY policy, bug-report guide, issue forms (bug report, feature request).
🟡 Setup program moved from .NET 6 (end of support) to **.NET 10 LTS** — still one self-contained EXE, no .NET installation needed (70.6 MB instead of 85.3 MB).
🟡 Security: every system DLL (`d3d12.dll` and all P/Invokes of the mod and the setup) is loaded from System32 only — a DLL placed next to the setup EXE or into the game folder is never loaded.
🟡 Release builds contain no local paths and no developer code: test switches, request files, the frame-statistics capture and the UI self-test driver are compiled only into developer builds (`-p:SotfDev=1`).
🟡 The rollback target 0.5.1 is a public rebuild of the verified 0.5.1 with the same cleanup (same functionality).
🔴 Developer-only switch files (`*.trace.on`, `*.bridge.on`, `*.fg.on`, `*.fsr.on`, `*.nounload`, `*.reflex.off`, `*.fsr.async`) and request files have no effect in release builds anymore. The emergency switch `SotfPerfOverhaul.Preload.off` stays.

**Русский**
🟢 Лицензия MIT для собственного кода мода (автор TEO); сторонние компоненты остаются под своими лицензиями (THIRD_PARTY_NOTICES.md).
🟢 Уведомление о лицензии NVIDIA в установщике: файлы NVIDIA загружаются только после согласия с условиями NVIDIA (окно; в тихом режиме `--accept-nvidia-license`); тексты лицензий NVIDIA RTX SDKs и Reflex и упоминание NVIDIA устанавливаются вместе с модом.
🟢 DISCLAIMER, политика безопасности, инструкция по баг-репортам, формы Issues (ошибка, предложение).
🟡 Установщик переведён с .NET 6 (поддержка закончилась) на **.NET 10 LTS** — по-прежнему один автономный EXE без установки .NET (70,6 МБ вместо 85,3 МБ).
🟡 Безопасность: все системные DLL (`d3d12.dll` и все P/Invoke мода и установщика) загружаются только из System32 — DLL, подложенная рядом с установщиком или в папку игры, не загружается.
🟡 В релизных сборках нет локальных путей и отладочного кода: тестовые переключатели, файлы-запросы, захват статистики кадров и драйвер самотеста меню собираются только в отладочной сборке (`-p:SotfDev=1`).
🟡 Версия для отката 0.5.1 — публичная пересборка проверенной 0.5.1 с той же очисткой (функциональность та же).
🔴 Отладочные файлы-переключатели (`*.trace.on`, `*.bridge.on`, `*.fg.on`, `*.fsr.on`, `*.nounload`, `*.reflex.off`, `*.fsr.async`) и файлы-запросы в релизе больше не действуют. Аварийный выключатель `SotfPerfOverhaul.Preload.off` сохранён.

## v0.6.0-beta.1 — 0.6.0 Beta (2026-12-09)
🟢 **AMD FSR Frame Generation** (AMD FSR SDK 2.4.0, AMD-signed DLLs) as a second generator next to NVIDIA DLSS — ×2, works without window focus and together with the game's own DLSS upscaling.
🟢 **Generation multiplier** row in *Options → Graphics*: ×2 / ×3 / ×4 (×5 / ×6 / AUTO only when the GPU reports them). Modes this PC cannot run are shown with the reason and are never saved.
🟢 **NVIDIA DLSS Multi Frame Generation gating**: the multiplier is limited to what Streamline reports for the GPU (`numFramesToGenerateMax`): RTX 40 = ×2, RTX 50 = up to ×4.
🟢 **Automatic capability detection**: GPU vendor/model, NVIDIA Streamline / AMD FSR availability, Windows hardware-accelerated GPU scheduling.
🟢 **Own setup program** `SonsOfTheForestPerformanceOverhaul_Setup.exe` (RU/EN): Steam game detection, RedLoader check and installation, legal download of NVIDIA Streamline from NVIDIA's official release, update, repair, uninstall, rollback to v0.5.1, SHA-256 + signature checks, configuration backups.
🟢 AMD FSR DLL signature check (AMD) before loading, like the NVIDIA check for Streamline.
🟢 Telemetry captures are written even when the game is closed during a capture (developer tools).
🟡 Menu choice and multiplier are stored in `UserData\SotfPerfOverhaul.cfg` and survive restarts (verified in game).
🟡 One generator per game start: Streamline is not loaded at all in FSR mode — the two systems never run together.
🔴 PowerShell scripts of the 0.5.1 alpha package (`install.ps1`, `uninstall.ps1`, `disable_emergency.ps1`) — replaced by the setup program (no PowerShell, Python or .NET needed).
🔴 Manual copying of NVIDIA Streamline DLLs from a local SDK — the setup program fetches and verifies them.

## v0.5.1 — verified baseline (2026-12-09)
🟡 **Regular micro-stutter fixed** (≈80–140 ms once per second, also with frame generation Off): the menu row was searched in the whole scene every second; now it is added when the game shows the Graphics panel (event-driven). p99 frame time 81.9 → 18.5 ms.
🟡 Bridge log written by a background thread (no file I/O on the render/present threads).
🟢 Display-side frame statistics in the built-in capture (no admin rights needed).

## v0.5.0 (2026-12-09)
🟢 In-game row *Options → Graphics → FRAME GENERATION* (game language RU/EN), live on/off, saved setting.
🟢 DLSS-G fully unloaded when switched off at runtime (NVIDIA programming guide, section 18).
🟢 Automatic fallback to the original rendering path after repeated crashes (crash sentinel).
🟡 Resolution and window-mode changes while generating.

## v0.4.0 (2026-12-08/09)
🟢 First working NVIDIA DLSS Frame Generation ×2 in Sons of the Forest: D3D11 → D3D12 present bridge + NVIDIA Streamline 2.14.16 + NVIDIA Reflex; depth, motion vectors and HUD-less colour captured from HDRP.


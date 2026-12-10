# Security Policy / Безопасность

## Supported versions
| Version | Supported |
|---|---|
| 0.6.0 Beta (0.6.0-beta.x) | ✅ security fixes |
| 0.5.1 | ⚠️ only as the rollback target inside the 0.6 setup program |
| older | ❌ |

## Reporting a vulnerability
**Please do not open a public issue for security problems.** Use GitHub's private reporting:
repository → **Security** → **Report a vulnerability** (“Private vulnerability reporting”). Describe what is affected (setup
program, patcher, menu mod), how to reproduce it, and what an attacker could achieve. You will get an answer within 14 days; a fix
is released as a new beta with a changelog entry, and you are credited unless you prefer otherwise.

Out of scope: problems that need an attacker who can already write to your game folder or run code as your Windows user,
problems in the game itself, in RedLoader, in NVIDIA or AMD software (report those to their vendors).

## How the project protects you
- **No administrator rights, no services, no drivers.** The setup program writes only into the game folder (and a temporary folder);
  the mod runs inside the game process through RedLoader.
- **System DLLs from System32 only.** The setup program restricts the DLL search of its whole process to System32 and the mod loads
  `d3d12.dll` and all its P/Invoke libraries from System32 — a DLL planted next to the setup EXE (e.g. in the Downloads folder) or
  into the game folder is never loaded (tested).
- **Supported runtime.** The setup program is a self-contained **.NET 10 LTS** application (no installed .NET needed).
- **No developer code in releases.** Test switches, request files and diagnostic captures exist only in developer builds.
- **Only official, verified third-party binaries.** NVIDIA Streamline is downloaded over HTTPS from NVIDIA's official GitHub release (only after you accept NVIDIA's license terms),
  RedLoader from its official release. Every file is checked against a pinned SHA-256; NVIDIA and AMD DLLs must additionally carry a
  valid Authenticode signature of *NVIDIA Corporation* / *Advanced Micro Devices, Inc.* — checked by the setup program **and again
  by the mod before each load** (DLLs are loaded by full path).
- **No telemetry, no network access from the mod.** The mod itself never connects to the internet.
- **Transactional installs.** Every change is journaled; replaced files and the mod's settings are backed up to
  `<game>\SotfPerfOverhaul.backup\`; a failed step is rolled back. Uninstall removes exactly the mod's own files.
- **Crash protection.** After repeated crashes the mod disables itself (original rendering path) until you re-enable it.

## Known limitations (beta)
- The setup program is **not code-signed** yet; Windows SmartScreen may warn. Verify downloads with `SHA256SUMS.txt` from the
  release page.
- Release checksums are published on the GitHub release; only download the mod from this repository's releases.

## Русский
**Не публикуйте уязвимости в открытых Issues.** Сообщите приватно: вкладка **Security** → **Report a vulnerability**. Опишите, что
затронуто, как воспроизвести и чем это грозит; ответ — в течение 14 дней. Установщик не требует прав администратора, скачивает
сторонние файлы только с официальных релизов по HTTPS и устанавливает их лишь после проверки SHA-256 и цифровой подписи NVIDIA/AMD;
мод повторно проверяет подпись перед загрузкой и сам в интернет не выходит. Скачивайте мод только из релизов этого репозитория и
сверяйте `SHA256SUMS.txt`.

# How to report a bug / Как сообщить об ошибке

## English
1. Check [KNOWN_LIMITATIONS.md](KNOWN_LIMITATIONS.md) and the FAQ in the [README](../README.md#-faq-and-troubleshooting) first.
2. Open **Issues → New issue → Bug report** and fill in the form. One problem per issue, please.
3. Tell us:
   - mod version (setup program title, e.g. *0.6.0 Beta*), frame generation mode (Off / NVIDIA DLSS / AMD FSR) and multiplier;
   - graphics card, driver version, Windows version, whether *Hardware-accelerated GPU scheduling* is on;
   - resolution / window mode, the game's upscaler setting (DLSS / FSR / TAA), other installed mods;
   - what you did, what you expected, what happened; how often; a screenshot or short video if it is visual.
4. Attach the logs (zip them):

   | File (inside the game folder) | What it is |
   |---|---|
   | `_Redloader\Latest.log` | RedLoader + mod log of the last start |
   | `_Redloader\Patchers\SotfPerfOverhaul.logs\preload\` (newest `preload_*.log`) | graphics bridge / DLSS / FSR log |
   | `UserData\SotfPerfOverhaul.cfg` | your mod settings |
   | a screenshot of the setup window, or the log of `Setup.exe --silent --game "<game folder>" --action status --log setup.log` | install / update problems |

   The setup program's status report (`SonsOfTheForestPerformanceOverhaul_Setup.exe --silent --game "<game folder>" --action status`)
   shows the installed version, file checks and GPU detection in one block.
5. **Privacy:** logs can contain your Windows user name inside folder paths (e.g. `C:\Users\<name>\…`). Replace it with `<user>`
   before uploading. Never post Steam account data or save files publicly.

Crash right after start? Use the setup program → **Emergency disable** to play without the mod until the issue is solved.

## Русский
1. Сначала посмотрите [KNOWN_LIMITATIONS.md](KNOWN_LIMITATIONS.md) и FAQ в [README_RU](../README_RU.md#-faq-и-решение-проблем).
2. Откройте **Issues → New issue → Bug report** и заполните форму (одна проблема — одно сообщение).
3. Укажите версию мода, режим (Выкл. / NVIDIA DLSS / AMD FSR) и множитель; видеокарту, версию драйвера и Windows, включено ли
   аппаратное планирование GPU; разрешение и режим окна, настройку DLSS/FSR/TAA игры, другие моды; что делали, что ожидали, что
   произошло и как часто; скриншот или короткое видео для визуальных проблем.
4. Приложите журналы (в zip): `_Redloader\Latest.log`, новейший `_Redloader\Patchers\SotfPerfOverhaul.logs\preload\preload_*.log`,
   `UserData\SotfPerfOverhaul.cfg`; при проблемах установки — снимок окна установщика или журнал команды
   `Setup.exe --silent --game "<папка игры>" --action status --log setup.log`.
5. **Конфиденциальность:** в путях журналов может быть имя пользователя Windows (`C:\Users\<имя>\…`) — замените его на `<user>`
   перед загрузкой. Не публикуйте данные аккаунта Steam и файлы сохранений.

Игра вылетает сразу после запуска? Установщик → **Аварийно отключить** — играйте без мода, пока проблема не решена.

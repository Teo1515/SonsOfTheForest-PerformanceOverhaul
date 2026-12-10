# Installation / Установка — v0.6.0 Beta

## English
**Requirements:** Windows 10/11 x64, Sons of the Forest (Steam), a D3D12 GPU. NVIDIA DLSS Frame Generation: GeForce RTX 40/50 +
current driver + *Hardware-accelerated GPU scheduling* on. Internet access for the first installation of NVIDIA Streamline and,
if missing, RedLoader. No .NET, PowerShell, Python or SDK needed.

1. Close the game. Run **`SonsOfTheForestPerformanceOverhaul_Setup.exe`**.
2. The setup program finds the Steam game folder automatically (or press *Change…* in the *Ready check* panel).
3. It checks **RedLoader 0.8.x** (required mod loader). If it is missing, the main button installs it first (official release, LGPL-2.1).
4. It detects your GPU and shows which technologies and multipliers it supports. Unsupported ones are locked with the reason.
5. Choose the frame generation (Off / NVIDIA DLSS / AMD FSR) and press the main button (**Install** / **Update to …**; the progress is shown inside it). For NVIDIA DLSS the setup program shows NVIDIA's
   license terms; after you accept, it downloads the NVIDIA Streamline runtime from NVIDIA's official GitHub release and checks
   SHA-256 and NVIDIA's signature. If you decline, nothing is downloaded and AMD FSR remains available.
6. Start the game through Steam as usual (or press **Play** in the setup program). If RedLoader was just installed, the first start takes longer.
7. In the game: **Options → Graphics → FRAME GENERATION** and **GENERATION MULTIPLIER**. The choice is saved.

Bottom bar: **Repair** (re-checks every file, restores damaged or missing ones),
**Uninstall** (full removal of the mod incl. its settings and the setup's backups; keeps RedLoader, other mods, the Russian localization, graphics settings and saves),
**Roll back to 0.5.1** (previous version, NVIDIA DLSS only), **Emergency disable** (the mod installs no hooks), **Details** (components and log).
Before every change the mod's settings and every overwritten file are backed up to `<Game>\SotfPerfOverhaul.backup\`.

## Русский
**Требования:** Windows 10/11 x64, Sons of the Forest (Steam), видеокарта с D3D12. Для NVIDIA DLSS Frame Generation: GeForce RTX 40/50,
актуальный драйвер, включённое *аппаратное планирование GPU*. Интернет — для первой установки NVIDIA Streamline и, если его нет,
RedLoader. .NET, PowerShell, Python и SDK не нужны.

1. Закройте игру. Запустите **`SonsOfTheForestPerformanceOverhaul_Setup.exe`**.
2. Установщик сам найдёт папку игры в Steam (или нажмите *Изменить…* в панели «Готовность»).
3. Проверит **RedLoader 0.8.x** (загрузчик модов). Если его нет — главная кнопка сначала установит его (официальный релиз, LGPL-2.1).
4. Определит видеокарту и покажет поддерживаемые технологии и множители; недоступные заблокированы с объяснением.
5. Выберите генерацию кадров (Выкл. / NVIDIA DLSS / AMD FSR) и нажмите главную кнопку (**Установить** / **Обновить до …**; прогресс показывается внутри неё). Для NVIDIA DLSS установщик покажет условия
   лицензий NVIDIA; после согласия скачает библиотеки NVIDIA Streamline с официального релиза NVIDIA на GitHub и проверит SHA-256 и
   подпись NVIDIA. Если не согласиться, ничего не скачивается, AMD FSR остаётся доступен.
6. Запускайте игру через Steam как обычно (или кнопкой **Запустить игру** в установщике). Если RedLoader только что установлен, первый запуск дольше.
7. В игре: **Настройки → Графика → ГЕНЕРАЦИЯ КАДРОВ** и **МНОЖИТЕЛЬ ГЕНЕРАЦИИ**. Выбор сохраняется.

Нижняя панель: **Восстановить** (проверка всех файлов), **Удалить** (полное удаление мода вместе с его настройками и резервными копиями установщика; RedLoader, другие моды,
русификатор, графические настройки и сохранения не трогаются), **Откатить на 0.5.1**, **Аварийно отключить**, **Подробности** (компоненты и журнал). Перед любым изменением настройки мода
и заменяемые файлы копируются в `<папка игры>\SotfPerfOverhaul.backup\`.

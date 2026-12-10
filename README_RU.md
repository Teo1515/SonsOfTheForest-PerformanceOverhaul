<p align="center">
  <img src="docs/assets/logo.png" width="128" alt="Логотип Sons of the Forest Performance Overhaul">
</p>

<h1 align="center">Sons of the Forest Performance Overhaul</h1>

<p align="center">
  <b>Настоящая генерация кадров для Sons of the Forest — NVIDIA DLSS Frame Generation и AMD FSR Frame Generation<br>
  с выбором прямо в графических настройках игры.</b>
</p>

<p align="center">
  <img alt="версия" src="https://img.shields.io/badge/версия-0.6.0%20Beta%202-d9a441?style=flat-square">
  <img alt="платформа" src="https://img.shields.io/badge/Windows-10%20%7C%2011%20x64-2b7bb9?style=flat-square">
  <img alt="NVIDIA DLSS FG" src="https://img.shields.io/badge/NVIDIA%20DLSS%20FG-x2%20%7C%20x4%20(RTX%2050)-76b900?style=flat-square">
  <img alt="AMD FSR FG" src="https://img.shields.io/badge/AMD%20FSR%20FG-x2-ed1c24?style=flat-square">
  <img alt="загрузчик" src="https://img.shields.io/badge/RedLoader-0.8.6-555555?style=flat-square">
  <img alt="автор" src="https://img.shields.io/badge/автор-TEO-1c3424?style=flat-square">
</p>

<p align="center">
  <a href="../../releases/download/v0.6.0-beta.3/SonsOfTheForest-PerformanceOverhaul-v0.6.0-beta.3.zip"><img src="docs/assets/download_ru.svg" width="420" alt="СКАЧАТЬ v0.6.0 Beta (ZIP)"></a>
  &nbsp;
  <a href="../../releases/tag/v0.6.0-beta.3"><img src="docs/assets/release_ru.svg" width="420" alt="Все файлы релиза"></a>
</p>

<h4 align="center">
  <a href="#-установка">Установка</a> •
  <a href="#-как-включить-nvidia-dlss-или-amd-fsr">DLSS / FSR в игре</a> •
  <a href="#%EF%B8%8F-множитель-генерации">Множитель</a> •
  <a href="#-производительность">Производительность</a> •
  <a href="#-совместимость-видеокарт">Видеокарты</a> •
  <a href="#-обновление-восстановление-удаление-откат">Обновление / удаление</a> •
  <a href="#-faq-и-решение-проблем">FAQ</a> •
  <a href="README.md">English</a>
</h4>

<p align="center">
  <img src="release_assets/screenshots/ingame_forest_dlss_fg.jpg" width="820" alt="Sons of the Forest с NVIDIA DLSS Frame Generation">
</p>

> [!IMPORTANT]
> **Неофициальный фанатский мод** — не связан с Endnight Games, NVIDIA или AMD и не одобрен ими. **Бета** — автор проверил её на
> одном ПК (GeForce RTX 4090); другие видеокарты не проверялись. Используйте на свой риск — см. [DISCLAIMER.md](DISCLAIMER.md).

---

## ✨ Возможности

- 🟢 **NVIDIA DLSS Frame Generation** — ×2 на GeForce RTX 40, до ×4 (Multi Frame Generation) на GeForce RTX 50. **NVIDIA Reflex** включается автоматически.
- 🟢 **AMD FSR Frame Generation** — ×2 на любой видеокарте с DirectX 12 (NVIDIA, AMD, Intel).
- 🟢 **Настройка в игре**: *Настройки → Графика → ГЕНЕРАЦИЯ КАДРОВ* и *МНОЖИТЕЛЬ ГЕНЕРАЦИИ*. Что видеокарта не умеет — помечено *(НЕДОСТУПНО)* с причиной.
- 🟢 **Автоматическое определение видеокарты** в установщике и в игре; выбор сохраняется.
- 🟢 **Установщик** (RU/EN) — установка, обновление, восстановление, удаление, откат на v0.5.1. .NET, PowerShell и Python не нужны.
- 🟡 **Защита от сбоев** — после повторных вылетов мод сам возвращает оригинальный вывод игры.
- 🟡 **Без микрофризов** — фриз раз в секунду из 0.5.0 исправлен начиная с 0.5.1.

Как это работает: игра рисует только через Direct3D 11, а генерации кадров нужен Direct3D 12. Мод оставляет игру на D3D11 и копирует
каждый готовый кадр вместе с глубиной, векторами движения и кадром без интерфейса в собственный D3D12-вывод на окне игры, где NVIDIA
Streamline (DLSS-G) или AMD FSR вставляют сгенерированные кадры. Счётчик FPS не подделывается, файлы игры не подменяются.

> [!NOTE]
> **Русификатор не обязателен.** Performance Overhaul работает с любым языком игры, с другими модами и без них.

---

## 📦 Установка

**Нужно:** Windows 10/11 64-бит · Sons of the Forest (Steam) · интернет во время установки.
Для NVIDIA DLSS: GeForce RTX 40/50, актуальный драйвер NVIDIA и включённое *аппаратное ускорение планирования GPU*
(*Параметры → Система → Дисплей → Графика*). Для AMD FSR: любая видеокарта с DirectX 12.

1. **Скачайте** [`SonsOfTheForest-PerformanceOverhaul-v0.6.0-beta.3.zip`](../../releases/download/v0.6.0-beta.3/SonsOfTheForest-PerformanceOverhaul-v0.6.0-beta.3.zip) и распакуйте в любую папку.
2. **Закройте игру** и запустите **`SonsOfTheForestPerformanceOverhaul_Setup.exe`** (права администратора не нужны).
   Если Windows покажет *«Система Windows защитила ваш компьютер»* — нажмите **Подробнее → Выполнить в любом случае**:
   бета не подписана сертификатом. Файл можно сверить с `SHA256SUMS.txt`.
3. Установщик **сам найдёт игру в Steam**. Если не нашёл — нажмите **Изменить…** в панели «Готовность» и укажите папку игры (где лежит `SonsOfTheForest.exe`).
4. Проверяется **RedLoader** (загрузчик модов). Если его нет, установщик предложит поставить официальный релиз RedLoader 0.8.6
   (LGPL-2.1, проверка SHA-256).
5. Установщик **определит видеокарту** и покажет, что она поддерживает. Выберите **NVIDIA DLSS**, **AMD FSR** или **Выкл.** —
   недоступное заблокировано с объяснением.
6. Нажмите **Установить** и дождитесь **Готово**. Для NVIDIA DLSS установщик сначала покажет **условия лицензий NVIDIA** — после
   согласия он скачает только нужные файлы NVIDIA Streamline (≈7 МБ) с официального релиза NVIDIA на GitHub и проверит SHA-256 и
   подпись NVIDIA. Если не согласиться, ничего не скачивается, а AMD FSR работает.
7. **Запускайте игру через Steam как обычно.** Первый запуск после установки RedLoader идёт дольше (он один раз готовит игру).

<p align="center">
  <img src="release_assets/screenshots/installer_ru_rtx4090.png" width="760" alt="Установщик: обновление до 0.6.0-beta.3 на RTX 4090">
</p>

<details>
<summary><b>Другие экраны установщика</b></summary>
<p align="center">
  <img src="release_assets/screenshots/installer_ru_progress.png" width="49%" alt="Обновление: прогресс внутри главной кнопки">
  <img src="release_assets/screenshots/installer_ru_done.png" width="49%" alt="Готово: главная кнопка запускает игру через Steam">
  <img src="release_assets/screenshots/installer_ru_amd_gpu.png" width="49%" alt="Видеокарта AMD: NVIDIA DLSS заблокирован с причиной, AMD FSR доступен">
  <img src="release_assets/screenshots/installer_ru_redloader_missing.png" width="49%" alt="Нет RedLoader: он будет установлен первым">
  <img src="release_assets/screenshots/installer_ru_details.png" width="49%" alt="Подробности: компоненты и журнал">
  <img src="release_assets/screenshots/installer_ru_offline.png" width="49%" alt="Нет интернета: AMD FSR установлен, NVIDIA Streamline можно добавить позже">
</p>
<p align="center"><sub>На вашем компьютере вверху окна — арт игры из вашей собственной библиотеки Steam; на этих снимках — собственная обложка установщика.</sub></p>
</details>

<details>
<summary><b>Установка без окна (командная строка)</b></summary>

```
SonsOfTheForestPerformanceOverhaul_Setup.exe --silent --game "<папка игры>" --action install|update|repair|uninstall|rollback051|status
    [--generator Off|DLSSG|FSR] [--multiplier 2|3|4|auto] [--streamline-zip "<локальный zip Streamline SDK>"] [--no-download] [--accept-nvidia-license] [--log "<файл>"]
```
`--accept-nvidia-license` — согласие с лицензиями NVIDIA (нужно для загрузки файлов NVIDIA).
Коды выхода: 0 — успешно · 1 — отказ или ошибка (причина в журнале) · 2 — неверные аргументы · 3 — непредвиденная ошибка ·
4 — установлено, но выбранный генератор недоступен.
</details>

---

## 🎮 Как включить NVIDIA DLSS или AMD FSR

В игре откройте **Настройки → Графика** и пролистайте до новых строк под *DLSS*:

| Строка | Значения |
|---|---|
| **ГЕНЕРАЦИЯ КАДРОВ** | **NVIDIA DLSS FRAME GENERATION** · **AMD FSR FRAME GENERATION** · **Выкл.** |
| **МНОЖИТЕЛЬ ГЕНЕРАЦИИ** | **×2** · ×3 · ×4 (×5 · ×6 · АВТО — только если видеокарта их поддерживает) |

<p align="center">
  <img src="release_assets/screenshots/game_menu_graphics_rows.png" width="820" alt="Строки ГЕНЕРАЦИЯ КАДРОВ и МНОЖИТЕЛЬ ГЕНЕРАЦИИ в Настройки → Графика">
</p>

- **Смена NVIDIA DLSS ↔ AMD FSR** действует после **перезапуска игры** — строка показывает *ГЕНЕРАЦИЯ КАДРОВ (ПОСЛЕ ПЕРЕЗАПУСКА)*.
  За один запуск работает только одна система, никогда обе сразу.
- **Выкл.** останавливает генерацию сразу; хуки мода полностью убираются при следующем запуске.
- Выбор сохраняется в `UserData\SotfPerfOverhaul.cfg` и переживает перезапуск.
- NVIDIA DLSS генерирует кадры только при активном окне игры (правило NVIDIA) и сам продолжает после Alt+Tab.
  AMD FSR работает и в фоне.
- Рекомендуется: собственный **DLSS игры в режиме «Качество»** (или TAA) и базовая частота **от 60 FPS** —
  генерация удваивает плавность, но не исправляет низкий исходный FPS.

## ✖️ Множитель генерации

Множитель — сколько кадров выводится на экран на каждый кадр, который рисует игра.

| Видеокарта | NVIDIA DLSS | AMD FSR |
|---|---|---|
| GeForce RTX 50 | ×2, ×3, ×4 (Multi Frame Generation, максимум сообщает драйвер) | ×2 |
| GeForce RTX 40 | ×2 | ×2 |
| Другие видеокарты с DirectX 12 | — | ×2 |

Недоступные значения видны, но помечены *(НЕДОСТУПНО)*, а строка объясняет причину, например
*МНОЖИТЕЛЬ ГЕНЕРАЦИИ — ×3 — ТОЛЬКО GEFORCE RTX 50 (DLSS MFG)*. Такие значения не сохраняются, ничего не подделывается.

<p align="center">
  <img src="release_assets/screenshots/game_menu_dlss_x3_locked.png" width="820" alt="×3 недоступно на RTX 4090">
</p>

---

## 📊 Производительность

GeForce RTX 4090 · i9-13900K · 2560×1440 · одна и та же лесная сцена и одинаковые настройки игры во всех режимах · окно активно.

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/assets/chart_fps_ru_dark.svg">
    <img src="docs/assets/chart_fps_ru_light.svg" width="760" alt="Кадров в секунду: Выкл. 81,6/81,6, AMD FSR FG 77,1/154,1, NVIDIA DLSS FG 81,3/162,5">
  </picture>
</p>
<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/assets/chart_p99_ru_dark.svg">
    <img src="docs/assets/chart_p99_ru_light.svg" width="760" alt="Время кадра p99: Выкл. 15,9 мс, AMD FSR FG 17,9 мс, NVIDIA DLSS FG 15,9 мс">
  </picture>
</p>

| Режим | Рисует игра (FPS) | 1% Low | **На экране** | Время кадра p99 | Задержка (NVIDIA Reflex) | Видеопамять |
|---|---|---|---|---|---|---|
| Выкл. | 81,6 | 57,0 | 81,6 | 15,9 мс | — | 5,51 ГБ |
| AMD FSR FG | 77,1 | 48,2 | **154,1 (×2,00)** | 17,9 мс | не измерялась | 6,54 ГБ |
| NVIDIA DLSS FG | 81,3 | 54,2 | **162,5 (×2,00)** | 15,9 мс | 14,5 мс | 6,78 ГБ |

Проверка релизной сборки — **0.6.0-beta.2**, установлена установщиком, окно активно, та же сцена: Выкл. **91,6** FPS ·
NVIDIA DLSS 94,4 → **188,8** (×2,00) · AMD FSR 93,2 → **186,4** (×2,00); поворот камеры: Выкл. 77,8 · DLSS 78,8 → 157,6 · FSR 77,9 → 155,8.
На экране = кадры движка × измеренное соотношение показов (ровно 2,00). В этой сцене, упирающейся в процессор, генерация не отнимает
кадров движка. Задержка NVIDIA Reflex: 13,1 мс (замер на 0.6.0-beta.1, код вывода тот же).
**0.6.0-beta.3** (новый установщик, тот же код генерации кадров) перепроверена: NVIDIA DLSS 95,3 → **190,6** (×2,00), поворот камеры
79,3 → 158,6; AMD FSR ×2,00.

<details>
<summary><b>Исправление микрофризов (0.5.1)</b></summary>
<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/assets/chart_stutter_ru_dark.svg">
    <img src="docs/assets/chart_stutter_ru_light.svg" width="760" alt="Скачков в минуту: 0.5.0 — 60,3, 0.5.1 — 2,3, игра без мода — 2,7">
  </picture>
</p>
</details>

Все цифры и методика замеров: [docs/BENCHMARKS.md](docs/BENCHMARKS.md) · полный отчёт о тестировании релиза: [docs/TEST_REPORT_0.6.0-beta.3.md](docs/TEST_REPORT_0.6.0-beta.3.md) (предыдущий: [beta.2](docs/TEST_REPORT_0.6.0-beta.2.md)).

---

## 💻 Совместимость видеокарт

**На реальном железе проверена только GeForce RTX 4090.** Остальное — по документации SDK NVIDIA и AMD.

| Видеокарта | NVIDIA DLSS Frame Generation | AMD FSR Frame Generation | Проверено |
|---|---|---|---|
| GeForce RTX 50 | ×2 … ×4 | ×2 | ❌ не проверялось |
| GeForce RTX 40 | **×2** | **×2** | ✅ **RTX 4090** |
| GeForce RTX 20 / 30 | заблокировано (NVIDIA: только RTX 40/50) | ×2 | ❌ не проверялось |
| GeForce GTX 10 / 16 | заблокировано | ×2 (нужен DirectX 12) | ❌ не проверялось |
| AMD Radeon RX 5000 – 9000 | заблокировано (только NVIDIA) | ×2 | ❌ не проверялось |
| Intel Arc | заблокировано (только NVIDIA) | ×2 | ❌ не проверялось |
| Встроенная графика | заблокировано | ×2, не рекомендуется | ❌ не проверялось |

Установщик и игра блокируют то, что видеокарта не умеет, и объясняют почему — без подмены модели видеокарты.
Подробно: [docs/COMPATIBILITY.md](docs/COMPATIBILITY.md).

---

## 🔄 Обновление, восстановление, удаление, откат

Всё делается тем же **`SonsOfTheForestPerformanceOverhaul_Setup.exe`** (сначала закройте игру):

| Кнопка | Что делает |
|---|---|
| **Обновить** | Ставит эту версию поверх 0.5.x или более ранней 0.6. Ваши настройки сохраняются. |
| **Восстановить** | Проверяет все файлы (SHA-256), возвращает отсутствующие и повреждённые, при необходимости заново скачивает NVIDIA Streamline. |
| **Удалить** | Полностью удаляет мод вместе с его настройками и резервными копиями установщика. RedLoader, другие моды, русификатор, настройки графики и сохранения **не** трогаются. |
| **Откат на 0.5.1** | Возвращает предыдущую версию 0.5.1 (только NVIDIA DLSS; выбор AMD FSR становится «Выкл.»). Вернуться — кнопкой *Обновить*. |
| **Аварийно отключить** | При следующем запуске мод не ставит хуков (оригинальный вывод); *Включить мод* отменяет. |

Перед любым изменением заменяемые файлы и настройки мода копируются в `<папка игры>\SotfPerfOverhaul.backup\<время>\`.
Обновление до будущей версии: скачайте новый установщик и нажмите **Обновить**.

---

## ❓ FAQ и решение проблем

<details>
<summary><b>Нужен ли русификатор или другие моды?</b></summary>

Нет. Для Performance Overhaul нужен только **RedLoader** (его ставит установщик). Мод работает с любым языком игры. Русификатор
(SonsOfTheForestRU) и другие моды необязательны, установщик их никогда не меняет.
</details>

<details>
<summary><b>Выбран NVIDIA DLSS, но FPS не удвоился.</b></summary>

- Кликните по окну игры: DLSS Frame Generation работает только при **активном** окне (на Alt+Tab ставится на паузу).
- Проверьте, что *аппаратное ускорение планирования GPU* **включено** (*Параметры → Система → Дисплей → Графика*), после изменения перезагрузите Windows.
- Обновите драйвер NVIDIA. Нужна GeForce **RTX 40 или RTX 50**.
- После переключения с AMD FSR **перезапустите игру** (строка пишет *ПОСЛЕ ПЕРЕЗАПУСКА*).
- Отключите другие программы генерации кадров и оверлеи, которые встраиваются в игру (например, Lossless Scaling, сторонние ограничители FPS).
</details>

<details>
<summary><b>Пункт помечен «(НЕДОСТУПНО)».</b></summary>

Видеокарта или система не поддерживает эту технологию/множитель; заголовок строки объясняет причину (например *НУЖНА GEFORCE RTX 40/50*,
*ВКЛЮЧИТЕ АППАРАТНОЕ ПЛАНИРОВАНИЕ GPU*, *НЕ УСТАНОВЛЕН NVIDIA STREAMLINE*). В последнем случае запустите установщик → **Восстановить**
при подключённом интернете.
</details>

<details>
<summary><b>Установщик не смог скачать NVIDIA Streamline (нет интернета / GitHub заблокирован).</b></summary>

AMD FSR всё равно установится и будет работать. Нажмите **Восстановить** позже, когда появится интернет, или откройте **Подробности → Указать скачанный
Streamline SDK…** и выберите официальный `streamline-sdk-v2.14.16.zip` с github.com/NVIDIA-RTX/Streamline.
</details>

<details>
<summary><b>SmartScreen или антивирус предупреждает об установщике.</b></summary>

Бета не подписана сертификатом, поэтому Windows пока не знает издателя. Сверьте файл с `SHA256SUMS.txt` и нажмите
*Подробнее → Выполнить в любом случае*. Установщику не нужны права администратора, он пишет только в папку игры.
</details>

<details>
<summary><b>Игра не запускается или вылетает после установки.</b></summary>

- Первый запуск после установки RedLoader может занять несколько минут — подождите.
- После повторных вылетов мод **сам отключается** (оригинальный вывод), пока вы снова не выберете ГЕНЕРАЦИЮ КАДРОВ в меню.
- Установщик → **Аварийно отключить**, **Откат на 0.5.1** или **Удалить** — игра возвращается в исходное состояние.
- Журналы: `_Redloader\Latest.log` и `_Redloader\Patchers\SotfPerfOverhaul.logs\` в папке игры.
</details>

<details>
<summary><b>Вижу артефакты у интерфейса, травы или при быстром движении.</b></summary>

Небольшие артефакты интерполяции нормальны для любой генерации кадров, особенно при базовом FPS ниже 60. У AMD FSR их больше,
чем у NVIDIA DLSS. Используйте DLSS «Качество» или TAA и держите базовый FPS высоким.
</details>

<details>
<summary><b>Можно ли получить настоящие ×3 / ×4 на RTX 4090 или AMD?</b></summary>

Официальной технологии для этого нет: NVIDIA Multi Frame Generation — только GeForce RTX 50, AMD FSR 3.1 генерирует один кадр.
Мод никогда не показывает поддельный множитель и не дублирует кадры.
</details>

<details>
<summary><b>Меняет ли мод сохранения, файлы игры или настройки графики? Мультиплеер?</b></summary>

Файлы игры не подменяются, сохранения не трогаются; настройка хранится в `UserData\SotfPerfOverhaul.cfg`. Мод меняет только
локальный вывод изображения и не трогает сетевой код, но в сетевой игре **не тестировался**. Эксклюзивный полноэкранный режим
выводится окном без рамки; HDR не поддерживается.
</details>

Ещё: [docs/KNOWN_LIMITATIONS.md](docs/KNOWN_LIMITATIONS.md) · [docs/FAQ.md](docs/FAQ.md)

**Нашли ошибку?** Прочитайте [docs/BUG_REPORTS.md](docs/BUG_REPORTS.md) и создайте Issue по форме *Bug report*.
**Проблема безопасности?** Сообщите приватно — см. [SECURITY.md](SECURITY.md).

---

## 🧩 Сторонние компоненты

| Компонент | Лицензия | Как попадает на ПК |
|---|---|---|
| NVIDIA Streamline 2.14.16 (MIT) / DLSS Frame Generation (NVIDIA RTX SDKs License) / Reflex (NVIDIA Reflex SDK License) | NVIDIA | **не входит в пакет** — установщик скачивает с github.com/NVIDIA-RTX/Streamline после вашего согласия с условиями NVIDIA; проверка SHA-256 и подписи NVIDIA |
| AMD FSR SDK 2.4.0 (DLL генерации кадров) | MIT (© AMD), уведомление приложено | входит в установщик, проверка подписи AMD |
| RedLoader 0.8.6 | LGPL-2.1 | скачивается с официального релиза, если его нет |

*В продукте используются NVIDIA DLSS Frame Generation и NVIDIA Reflex.* Уведомления и тексты лицензий: [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

## 📄 Лицензия

Собственный исходный код мода распространяется по [лицензии MIT](LICENSE) © 2026 TEO. Она **не** распространяется на сторонние
компоненты (NVIDIA, AMD, RedLoader, .NET), игру и товарные знаки — у них свои лицензии.

## 🛠️ Для разработчиков

[Архитектура](docs/ARCHITECTURE.md) · [Сборка из исходников](docs/BUILDING.md) · [Изменения](CHANGELOG.md) · исходники установщика — [`installer/`](installer).

---

<p align="center">
  Автор: <b>TEO</b> · неофициальный фанатский мод · <a href="DISCLAIMER.md">Отказ от ответственности</a> · <a href="THIRD_PARTY_NOTICES.md">Сторонние компоненты</a> · <a href="SECURITY.md">Безопасность</a> · <a href="docs/BUG_REPORTS.md">Баг-репорты</a>
</p>

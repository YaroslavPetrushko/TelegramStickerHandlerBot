<div align="center">
  <img src="assets/bot-icon.png" width="112" height="112" alt="Іконка TelegramStickerHandlerBot" />
  <h1>TelegramStickerHandlerBot</h1>
  <p><strong>Telegram-бот для конвертації медіа у стікери, AI-апскейлінгу зображень та статистики стікерпаків</strong></p>
  <p>
    <a href="https://github.com/YaroslavPetrushko/TelegramStickerHandlerBot/actions/workflows/ci.yml"><img src="https://github.com/YaroslavPetrushko/TelegramStickerHandlerBot/actions/workflows/ci.yml/badge.svg" alt="CI" /></a>
    <a href="https://github.com/YaroslavPetrushko/TelegramStickerHandlerBot/releases"><img src="https://img.shields.io/github/v/release/YaroslavPetrushko/TelegramStickerHandlerBot" alt="Release" /></a>
    <a href="https://dotnet.microsoft.com/download/dotnet/10.0"><img src="https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&amp;logoColor=white" alt=".NET 10.0" /></a>
    <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-green.svg" alt="License: MIT" /></a>
  </p>
  <p>
    <a href="README.md">🇬🇧 English</a> &nbsp;|&nbsp; 🇺🇦 <strong>Українська</strong>
  </p>
  <p>
    <a href="CHANGELOG.md">Changelog</a> &nbsp;·&nbsp; <a href="ROADMAP.md">Roadmap</a> &nbsp;·&nbsp; <a href="CONTRIBUTING.md">Contributing</a>
  </p>
</div>

---

Швидкий та гнучкий Telegram-бот на базі **.NET 10.0**, який поєднує ефективну конвертацію відео й зображень у стікери (**WebM VP9**, статичний **WebP**, прозорий **GIF**), портативне AI-відновлення та збільшення зображень (**Real-ESRGAN Vulkan**) і автоматичний трекінг статистики стікерпаків із **@Stickers** у кількох каналах.

Побудований на **FFmpeg**, **Real-ESRGAN ncnn-vulkan** і **SQLite**, з повністю локалізованим інтерактивним інтерфейсом **українською 🇺🇦** та **англійською 🇬🇧**.

*(Рутинні виправлення та дрібні покращення фіксуються в [CHANGELOG.md](CHANGELOG.md); цей README описує ключові можливості, встановлення та використання.)*

---

## ✨ Основні можливості

### 🎬 Обробка відео, GIF та статичних стікерів
- **Відеостікери VP9 (`<= 256 КБ`)**:
  - Розумне визначення альфа-каналу: непрозорі відео кодуються в `yuv420p` (100% бітрейту йде на чіткість зображення); відео з прозорістю, заокругленням або хромакеєм — у `yuva420p`.
  - Чистий 2-прохідний VBR (`-aq-mode 2 -enable-tpl 1 -arnr-maxframes 7 -arnr-strength 4`) з режимами `Adaptive` (`-cpu-used 1`, вікно ~96.5%), `Heavy` (`-cpu-used 0`, вікно ~98.5%) та `Trim`.
  - Збереження нативного FPS (`10–30 fps`, автоматичне зниження `20` → `15` fps для складних кліпів), категорії тривалості (`3s` / `10s`) та швидкості (`1x` / `1.5x` / `2x`).
- **Режим статичних `.webp` стікерів (`<= 512 КБ`)**:
  - Окремий перемикач для статичних зображень (`.png`, `.jpg`, `.jpeg`, `.webp`) із попередньо помноженим альфа-каналом (`premultiply` / `unpremultiply`) для усунення білого ореолу по контуру.
  - Опційна **автообрізка прозорих полів** (`alphaextract,bbox`).
  - Гнучкий формат надсилання: **Стікер** (`.webp`), **PNG-файл** (lossless RGBA `.png` без автоконвертації Telegram `.webp` у стікер) або **Обидва**.
- **Прозорий експорт у `.gif`**:
  - Однокомандна 2-прохідна палітра `palettegen` + `paletteuse` (`format=rgba`, `bayer:bayer_scale=5`, `diff_mode=rectangle`).
  - 3-кроковий адаптивний оптимізатор розміру (без апскейлу та без підвищення `Crossfade` до 30 fps; ціль `<= 2 МБ` для 3s / `<= 4 МБ` для 10s).
  - Надсилається через `SendDocument(..., disableContentTypeDetection: true)`, щоб Telegram не конвертував GIF у MP4 і зберіг прозорість.
- **Ефекти часу та циклу** *(відео/GIF)*: `Crossfade`, `Boomerang`, `Reverse`, `Freeze Frame`.
- **Пресети співвідношень сторін** *(фото, відео й GIF)*: `Оригінал`, `1:1`, десктоп (`16:9`, `4:3`, `3:2`) та мобільні (`9:16`, `3:4`, `4:5`) — кадрування по центру з найближчим парним округленням, без додавання прозорих полів.
- **Заокруглення кутів та хромакей**:
  - Геометричне заокруглення (`Ні`, `Мале`, `Середнє`, `Велике`, `Коло / Еліпс`) із пропорційним масштабуванням радіуса.
  - Пресети хромакею (`Чорний`, `Білий`, `Зелений`, `Синій`) та 3 рівні допуску (`Низький: 0.05`, `Середній: 0.15`, `Високий: 0.28`).
- **Витягування та реформатування стікерів**: перетворення надісланих стікерів (`.webp` → прозорий `.png`, `.webm`, `.tgs`) при вимкненому реформатуванні, або повторна обробка за вашими налаштуваннями.

### 🔍 Режим Upscale та відновлення зображень (`/upscale`)
- Ізольований від стікерів режим + одноразовий запуск `/upscale` у відповідь на картинку або підписом до медіа.
- **Масштаб і моделі**: `1x Restore` (очищення шумів і артефактів без зміни розміру) та `2x Upscale` на базі **`realesrgan-x4plus`** (`Фото`) або **`realesrgan-x4plus-anime`** (`Арт / Аніме`).
- **Ефекти**: `Denoise` (`Off` / `Low` / `Med` / `High` через `deblock` + `hqdn3d` із розділенням площини прозорості) та `Sharpen` (`Off` / `Subtle` / `Strong` через `cas`).
- **Портативний рушій + автоматичний fallback**: автоматично завантажує `realesrgan-ncnn-vulkan` (`v0.2.5.0`) у `tools/realesrgan/win-x64/`. За відсутності Vulkan GPU або бінарника автоматично перемикається на alpha-safe FFmpeg Lanczos + denoise/CAS.
- **Захист ресурсів і доставка**: окремий семафор `MaxConcurrentUpscales` (за замовчуванням `1`), ліміт вхідної сторони `MaxUpscaleInputDimension` (`2048px`), тайлінг (`UpscaleTileSize = 256`), таймаут із завершенням дерева процесів і надсилання документом без стиснення (`PNG` / `WebP`, автоматичний перехід `PNG → WebP` понад `48 МБ`).

### 📊 Статистика стікерпаків та менеджер каналів
- **Підтримка кількох каналів**: один користувач може підключити кілька каналів статистики (`UserChannels` зі складеним ключем `(UserId, ChannelId)` і автоматичною транзакційною міграцією SQLite). Вибір каналу в `/addpack` і керування каналами в `/packs`.
- **Майстер додавання (`/addpack`)**: покрокове налаштування паку (стікер або посилання), дати створення (`Сьогодні` або `ДД.ММ.РРРР`), прив'язка існуючого чи нового поста та частота нагадувань (`Щомісяця`, `Щодня`, `Кожні 12 год`, `Свій інтервал 1–720 год`, `Вручну`).
- **Керування та редагування (`/packs`)**: сітка з пагінацією по 10 паків (5×2) та картка дій із відображенням каналу, Post ID й інтервалу — а також меню **Редагувати налаштування** для зміни частоти, дати створення, прив'язаного поста чи каналу без видалення паку.
- **Історія статистики та тренди (`/packhistory`)**: приріст за **7 днів (тиждень)** і **30 днів (місяць)**, Unicode-спарклайни (`▁▂▃▄▅▆▇█`) та список останніх знімків із `StickerPackStatsHistory`.
- **Локалізований парсер `@Stickers` і планувальник**: розпізнає українські, англійські й російські звіти `/packstats`, підтримує 4-аргументний і 2-кроковий `/setstats <short_name>`, оновлює пости в HTML (`ParseMode.Html`) та надсилає зведені нагадування через `PeriodicTimer`.

### 🛡️ Надійність, конкурентність та Dev-діагностика
- **Черги FIFO (`UserMediaQueue`)**: послідовна обробка для кожного користувача із захистом від флуду (`MaxUserQueueLimit`), білим списком (`/white_list`) та очищенням неактивних черг.
- **Окремі семафори й таймаути**: незалежні `_ffmpegSemaphore` та `_upscaleSemaphore`, таймаути з `Kill(entireProcessTree: true)` і ліміт **20 МБ** перед завантаженням із Telegram.
- **Універсальна команда `/cancel`**: зупиняє активну/очікуючу чергу медіа **та** активні сесії `/addpack`, редагування паку чи 2-кроковий `/setstats`.
- **Надійність SQLite**: режим `WAL`, `busy_timeout = 5000`, `ForeignKeys = true` (`ON DELETE CASCADE`) та розділені `.NET 10` `Lock`-блокування.
- **Dev Mode Processing Summary**: автоматично вмикається у `DEBUG`-збірках або `Development` (або явно через `DevProcessingSummary` в `appsettings.json`). Показує вхідний/вихідний формат, розмір, роздільність, активні параметри та час кодування (лише для відео/GIF). Додається в `caption` для `PNG`/`GIF` або відповіддю на стікер.
- **Автоматизоване тестування**: 65 **xUnit**-тестів (парсер, HTML-форматери, паритет/XML-валідність локалізацій, міграції/CRUD SQLite, черги, FFmpeg-пайплайни та fallback апскейлера).

---

## 🛠️ Стек технологій

| Компонент | Деталі |
| :--- | :--- |
| **Платформа** | [.NET 10.0 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (C# 14) |
| **Telegram API** | `Telegram.Bot` `v22.10.3.1` |
| **База даних** | `Microsoft.Data.Sqlite` `v10.0.12` (WAL + Foreign Keys) |
| **Медіарушій** | Спільний **FFmpeg / FFprobe** (`GyanD/codexffmpeg` `full_build-shared`, автооновлення) |
| **AI Upscaler** | Портативний **Real-ESRGAN ncnn-vulkan** `v0.2.5.0` (автозавантаження + FFmpeg fallback) |
| **Хостинг і тести** | `Microsoft.Extensions.Hosting` `v10.0.12`, `xUnit` `v2.9.3` |

---

## 📁 Структура проєкту

```text
├── .github/workflows/               # GitHub Actions CI та реліз-воркфлоу (ci.yml, release.yml)
├── TelegramHandlerBot.sln           # Рішення (хост, Core-бібліотека, xUnit-тести)
├── TelegramHandlerBot.csproj        # Worker Service хост (вбудовує assets/bot-icon.ico)
├── Program.cs                       # DI, FFmpeg і Upscaler бутстрапери, запуск хоста
├── CONTRIBUTING.md                  # Гайд для контриб'юторів і перекладачів
├── appsettings.json                 # Локальна конфігурація (у .gitignore; приклад нижче)
├── assets/
│   ├── bot-icon.png                 # Аватар 1024×1024 для BotFather (/setuserpic)
│   └── bot-icon.ico                 # Мультирозмірна іконка Windows (16/32/48/64/128/256 px)
├── scripts/
│   ├── ensure-ffmpeg.ps1            # Окремий скрипт завантаження/оновлення FFmpeg
│   └── ensure-upscaler.ps1          # Окремий скрипт завантаження Real-ESRGAN (Vulkan)
├── strings/                         # Автопідхоплювані JSON-файли локалізації (uk.json, en.json, ...)
├── tools/                           # Спільні автокеровані бінарники (у .gitignore)
│   ├── ffmpeg/win-x64/              # FFmpeg full_build-shared + ffmpeg-manifest.json
│   └── realesrgan/win-x64/          # realesrgan-ncnn-vulkan.exe + models/
├── Services/                        # Хост-шар Telegram (UpdateHandler, BotBackgroundService, PackManager, Scheduler)
├── TelegramHandlerBot.Core/         # Ядро (FFmpegService, ImageUpscalerService, бутстрапери, SQLite, парсер, форматер, локалізація, черга)
└── TelegramHandlerBot.Tests/        # xUnit модульні та інтеграційні FFmpeg-тести
```

---

## 🚀 Встановлення та запуск

### 1. Вимоги
- Встановіть [.NET 10.0 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).
- **FFmpeg та Real-ESRGAN (Windows x64)**: автоматично завантажуються в `tools/` при першому старті через `FFmpegBootstrapper` і `UpscalerBootstrapper`. За бажанням можна перевірити або завантажити вручну:
  ```powershell
  powershell -ExecutionPolicy Bypass -File .\scripts\ensure-ffmpeg.ps1
  powershell -ExecutionPolicy Bypass -File .\scripts\ensure-upscaler.ps1
  ```
  На Linux/macOS переконайтеся, що `ffmpeg`/`ffprobe` є в `PATH` (або вкажіть `FFmpegPath`/`FFprobePath`/`UpscalerPath` в `appsettings.json`).

### 2. Конфігурація
Створіть `appsettings.json` у корені проєкту:
```json
{
  "Telegram": {
    "Token": "YOUR_TELEGRAM_BOT_TOKEN",
    "BotUsername": "@YourBotUsername",
    "AdminId": "YOUR_ADMIN_CHAT_ID",
    "OfflineMessageLimitMinutes": 5,
    "MaxConcurrentEncodes": 2,
    "MaxUserQueueLimit": 2,
    "ProcessTimeoutSeconds": 60,
    "AutoUpdateFFmpeg": true,
    "FFmpegUpdateCheckHours": 24,
    "AutoDownloadUpscaler": true,
    "MaxConcurrentUpscales": 1,
    "MaxUpscaleInputDimension": 2048,
    "UpscaleTileSize": 256,
    "UpscaleTimeoutSeconds": 180
  }
}
```
*(Опційно: `"DevProcessingSummary": true/false` для явного перевизначення автоповедінки у Debug/Development.)*

### 3. Збірка, тести та запуск
```bash
dotnet restore
dotnet test
dotnet run
```

### 4. Рекомендовані налаштування в BotFather
| Параметр | Значення | Пояснення |
| :--- | :--- | :--- |
| **Allow Groups** (`/setjoingroups`) | `Enabled` | Потрібно для команд `/sticker` і `/upscale` у відповідь на медіа в групах. |
| **Group Privacy** (`/setprivacy`) | `Enabled (ON)` | Бот отримує в групах лише явні команди. |
| **Inline Mode** (`/setinline`) | `Disabled (OFF)` | Не використовується (кодування перевищує таймаут inline-запитів). |
| **Menu Button** | `Commands` | Показує меню команд `/` біля поля вводу. |
| **Права в каналах** | `Post` + `Edit Messages` | Потрібні для створення та автооновлення постів статистики. |
| **Аватар бота** (`/setuserpic`) | `assets/bot-icon.png` | Офіційна іконка бота. |

---

## ⚙️ Команди

### Команди для користувачів
| Команда | Опис |
| :--- | :--- |
| `/start` | Запустити бота та переглянути інструкцію. |
| `/settings` | Відкрити меню налаштувань активного режиму (стікери або Upscale). |
| `/language` | Відкрити окреме меню вибору мови (автоматично формується з `strings/*.json`). |
| `/sticker` | Створити стікер із медіа у відповідь або підписом (групи й приватні чати). |
| `/upscale` | Відкрити режим AI-відновлення та збільшення фото (`1x`/`2x`), або збільшити вказане зображення напряму. |
| `/packs` | Керувати відстежуваними паками, редагувати налаштування, дивитися тренди й керувати каналами. |
| `/addpack` | Запустити майстер додавання нового стікерпака до відстеження статистики. |
| `/packhistory` | Переглянути приріст за 7/30 днів, спарклайн тренду та останні знімки паку. |
| `/setstats` | Оновити статистику вручну (`/setstats <short_name> <used> <installed> <deleted>`) або прив'язати наступний звіт `@Stickers` (`/setstats <short_name>`). |
| `/stats` | Показати загальну статистику роботи бота (медіа, стікери, апскейли, обсяг). |
| `/cancel` | Скасувати поточну чергу медіа або активну сесію `/addpack`, редагування чи `/setstats`. |

### Адмінські команди
| Команда | Опис |
| :--- | :--- |
| `/status` (`/health`, `/check`) | Показати стан бота, активні черги, вільні слоти FFmpeg/Upscale, активний рушій та споживання пам'яті. |
| `/white_list [id\|@username]` | Переглянути білий список або додати/видалити користувачів без ліміту черги. |

---

## 📖 Як відстежувати статистику стікерпаків

1. **Підключіть канал**: додайте бота адміністратором у свій канал статистики з правами **Публікація** та **Редагування повідомлень** (можна підключити кілька каналів).
2. **Додайте пак**: надішліть `/addpack`, оберіть канал (якщо їх кілька), надішліть стікер або посилання, вкажіть дату створення, прив'яжіть існуючий чи новий пост та оберіть частоту нагадувань.
3. **Отримуйте нагадування**: фоновий планувальник надсилає зведені нагадування, коли настає час оновлення.
4. **Оновлюйте звіти**: перешліть відповідь `/packstats` від `@Stickers` напряму боту (або скористайтеся `/setstats`). Бот обчислить дельти, збереже історію та автоматично оновить пост у каналі.
5. **Аналізуйте й редагуйте**: використовуйте `/packs` або `/packhistory`, щоб дивитися тренди за 7/30 днів, змінювати частоту, дату, пост чи канал, а також від'єднувати непотрібні канали й паки.

---

## 🌐 Додавання нової мови (`strings/*.json`)

Бот автоматично підхоплює всі `*.json` файли з папки `strings/` під час запуску (або з кастомної директорії `Telegram:StringsDirectory` у `appsettings.json`). Щоб додати нову мову (наприклад, французьку):

1. Скопіюйте `strings/en.json` у `strings/fr.json`.
2. Оновіть блок `_meta` (`code`, `name`, `nativeName`, `flag`, `order`) та перекладіть значення всередині `"strings"`.
3. Зберігайте всі плейсхолдери (`{0}`, `{1}`) і HTML-теги Telegram (`<b>`, `<code>`, `<a href="...">`). Відсутні ключі автоматично беруться з англійської (`en`).
4. Запустіть `dotnet test` — тести перевірять синтаксис JSON, повноту ключів, збіг плейсхолдерів і валідність HTML для кожної локалі.

---

## 📄 Ліцензія

Цей проєкт розповсюджується за ліцензією **MIT License** — деталі у файлі [LICENSE](LICENSE).

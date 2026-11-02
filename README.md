# 🎬 Telegram Media Encoder Bot

A lightweight, robust, and highly configurable Telegram bot built on **.NET 10.0** that automates the conversion of various media files (photos, videos, GIFs, documents, and stickers) into fully compliant Telegram **WebM Video Stickers** (`.webm`).

It uses **FFmpeg** under the hood for hardware/software video filtering and encoding, and supports a rich set of user-specific configurations via an interactive inline settings menu.

---

## ✨ Features

- **Multi-Format Processing**: Convert photos (JPG, PNG, WebP), videos (MP4, WebM, MOV), transparent/animated GIFs, documents, and existing Telegram stickers.
- **Aspect Ratio & Geometry Preservation**: Scales video dimensions to match Telegram's exact constraints (largest dimension is 512px, the other is scale-proportional and even) without adding empty padding or black bars.
- **Size-Constrained Multi-Pass Encoding**: Strict adherence to Telegram's **256 KB** sticker size limit via adaptive multi-pass VP9 encoding with yuva420p alpha transparency.
- **🎬 Advanced Video Compression Engine**:
  - **Duration Categories**:
    - `⏱ Up to 3s`: Telegram standard video sticker limit.
    - `⏱ Up to 10s`: Extended duration stickers.
  - **Compression Modes**:
    - `🧠 Adaptive (Top-Down)`: Iterative quality search from high-quality down to 256 KB with dynamic step-down ratio and binary mini-step interpolation for maximum visual fidelity without exceeding 256 KB.
    - `✂️ Trim`: Cut video strictly to the target duration while preserving highest possible bitrate and sharpness.
    - `📦 Heavy (Bottom-Up)`: Starts with guaranteed baseline parameters and tests upward quality upgrades, automatically falling back if a pass exceeds 256 KB.
  - **Video Playback Speed**: Accelerate videos by `1x`, `1.5x`, or `2x` via filter-level timestamp manipulation (`setpts`) without redundant re-encodes.
- **Geometric Corner Rounding**: Pixel-level masking via FFmpeg `geq` filter (`None`, `Small: 20px`, `Medium: 40px`, `Large: 80px`, `Circle / Ellipse`) with mathematical radius clamping (`min(r, min(W/2, H/2))`) to prevent distortion on non-square media.
- **Chroma Key Background Removal**: Key out black or white solid backgrounds from GIFs that lost transparency during Telegram's upload compression.
- **Sticker Extraction & Reformatting**: Convert existing Telegram stickers (static WebP -> transparent PNG, animated TGS, video WebM) back to customizable original files.
- **Dual Localization**: Fully localized in **Ukrainian 🇺🇦** and **English 🇬🇧** with reactive language switching.
- **📊 Stickerpack Channel Statistics**:
  - **Automatic Channel Integration**: Detects bot addition to channels as admin via `MyChatMember` updates and verifies post/edit permissions.
  - **Interactive Setup Wizard (`/addpack`)**: Configure sticker packs by sending a sticker, pack link, or short name. Supports creation date (with "Today" shortcut), channel post binding (by forwarding post, message ID, or post link, or auto-generating a new message), and reminder schedule.
  - **@Stickers Report Parser & Sync**: Parses forwarded `/packstats` reports from `@Stickers` (or manual `/setstats`), computes deltas (diffs with `📈`/`📉`), saves historical snapshots to SQLite, and instantly updates the dedicated channel message.
  - **Automated Background Scheduler**: Runs in the background and sends punctual reminders at chosen intervals (daily at 08:00 UTC / 10:00 UTC+2, monthly on 1st day, or custom hours) with direct links to `@Stickers`.
- **Concurrency, DoS Protection & Resilience**:
  - **Per-User Sequential Queue (`UserMediaQueue`)**: Eliminates race conditions and guarantees FIFO order for each user's submissions.
  - **Rate Limiting & Flood Protection**: Rejects extra requests when a user's queue exceeds `MaxUserQueueLimit`.
  - **Global Concurrency Semaphore**: Prevents CPU starvation by throttling simultaneous FFmpeg encodes via `MaxConcurrentEncodes`.
  - **Process Timeout & Zombie Tree Killer**: Enforces `ProcessTimeoutSeconds` on FFmpeg/FFprobe and terminates entire process trees on cancellation or timeout.
  - **20 MB Guard**: Pre-download file size check prevents Telegram API `400 Bad Request: file is too big`.
  - **Task Cancellation (`/cancel`)**: Users can cleanly cancel their currently running and pending jobs at any time.
- **Persistence & Administration**:
  - **SQLite Database**: Thread-safe persistence of user settings, global stats, and username mappings with automatic schema migration.
  - **Whitelist System**: Admin whitelist (`/white_list`) allowing designated users to bypass queue limits.
  - **Automated Temp Cleanup**: Purges leftover temporary files on startup and runs a periodic background cleanup for files older than 1 hour.

---

## 🛠️ Tech Stack & Dependencies

- **Runtime**: [.NET 10.0 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- **Telegram APIs**: [Telegram.Bot v22.10.3.1](https://github.com/TelegramBots/Telegram.Bot)
- **Database**: [Microsoft.Data.Sqlite v10.0.12](https://www.nuget.org/packages/Microsoft.Data.Sqlite)
- **Video Engine**: FFmpeg / FFprobe (VP9, libvpx, yuva420p)
- **Configuration & Hosting**: `Microsoft.Extensions.Hosting v10.0.12` and `Microsoft.Extensions.Configuration.Binder v10.0.12`

---

## 📁 Project Structure

```
├── Program.cs                  # Application bootstrap, DI, and Host configuration
├── TelegramHandlerBot.csproj   # Project file listing target framework and NuGet packages
├── appsettings.json            # Bot settings (Token, Username, AdminId, Limits)
├── usersettings.db             # Local SQLite database persisting user settings and stats
└── Services/
    ├── BotBackgroundService.cs # IHostedService running update loop and temp file cleanup
    ├── BotSettings.cs          # Strong-typed representation of appsettings.json
    ├── FFmpegService.cs        # FFmpeg/FFprobe execution, filters, and compression algorithms
    ├── Localization.cs                 # UA and ENG localized strings dictionary
    ├── StickerPackManagerService.cs    # Stickerpack setup wizard, forward handler, and post synchronizer
    ├── StickerPackModels.cs            # Domain models and enums for channels and sticker pack stats
    ├── StickerStatsFormatter.cs        # Format channel post messages with numbers and deltas
    ├── StickerStatsParser.cs           # Parse @Stickers reports and channel post references
    ├── StickerStatsSchedulerService.cs # Background hosted service sending scheduled reminders
    ├── UpdateHandler.cs        # Orchestrator routing messages, commands, and callback queries
    ├── UserMediaQueue.cs       # Thread-safe per-user sequential processing queue
    ├── UserSettings.cs         # Domain models and enums (Compression, Corners, Language)
    └── UserSettingsService.cs  # SQLite data access layer and schema migration
```

---

## 🚀 Setup & Installation

### 1. Prerequisites
- Install [.NET 10.0 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).
- Ensure **FFmpeg** and **FFprobe** are available in your system `PATH` or specify custom paths in `appsettings.json`.

### 2. Configuration
Create or edit `appsettings.json` in the root of the project:
```json
{
  "Telegram": {
    "Token": "YOUR_TELEGRAM_BOT_TOKEN",
    "BotUsername": "@YourBotUsername",
    "AdminId": "YOUR_ADMIN_CHAT_ID",
    "MaxConcurrentEncodes": 2,
    "MaxUserQueueLimit": 2,
    "ProcessTimeoutSeconds": 60,
    "OfflineMessageLimitMinutes": 5
  }
}
```

### 3. Run the Bot
```bash
dotnet restore
dotnet run
```

---

## ⚙️ Commands & Interactive Settings

### User Commands
- `/start` - Sends welcome message and usage instructions.
- `/settings` - Displays interactive inline keyboard menu.
- `/stats` - Displays global bot statistics (media received, stickers created, reformatted, total volume).
- `/cancel` - Aborts the user's currently processing and queued tasks.
- `/packs` - Displays sticker pack & channel statistics management menu.
- `/addpack` - Starts the interactive wizard to register a sticker pack for statistics tracking.

### Admin Commands
- `/status` - Displays real-time server information, memory usage, active queues, and semaphore slots.
- `/white_list` - Shows and manages whitelisted users (with inline delete buttons).
- `/white_list add <id|@username>` - Adds a user to the whitelist.

### Settings Menu
- **Стиснення (Compression)**:
  - Duration Category: `⏱ До 3 секунд` / `⏱ До 10 секунд`
  - Compression Mode: `🧠 Адаптивний` / `✂️ Обрізання` / `📦 Сильне стиснення`
  - Speed: `1x` / `1.5x` / `2x`
- **Заокруглення кутів (Corners)**: `None`, `Small (20px)`, `Medium (40px)`, `Large (80px)`, `Circle / Ellipse`.
- **Видалення фону GIF (Chroma Key)**: `Вимкнено`, `Чорний`, `Білий`.
- **Реформатування стікерів (Stickers)**: Увімкнено / Вимкнено.
- **Мова (Language)**: `Українська 🇺🇦` / `English 🇬🇧`.
- **Скинути налаштування**: Повертає параметри за замовчуванням (зберігаючи мову інтерфейсу).

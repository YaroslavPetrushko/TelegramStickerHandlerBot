# 🎬 Telegram Media Encoder & Sticker Pack Statistics Bot

A lightweight, robust, and highly configurable Telegram bot built on **.NET 10.0** that combines advanced media-to-WebM video sticker conversion with automated sticker pack statistics tracking and channel synchronization.

It uses **FFmpeg** under the hood for hardware/software video filtering and encoding, **SQLite** for thread-safe state persistence, and provides rich interactive inline interfaces in both **English 🇬🇧** and **Ukrainian 🇺🇦**.

📚 **Project Docs:** [Changelog](CHANGELOG.md) · [Roadmap](ROADMAP.md)  
*(Routine fixes and minor updates are tracked in `CHANGELOG.md`; this README is updated only for major features and setup changes.)*

---

## ✨ Features

### 📊 Sticker Pack Channel Statistics Tracking
- **Automatic Channel Integration**: Detects when the bot is added to a statistics channel as an administrator via `MyChatMember` updates, verifying necessary permissions (`CanPostMessages`, `CanEditMessages`).
- **Interactive Setup Wizard (`/addpack`)**:
  - Configure sticker packs by sending a sticker from the pack, its link, or short name.
  - Set the pack's creation date with a convenient `📅 Today` shortcut or manual date input (`DD.MM.YYYY`).
  - Bind to an existing channel post (via post forward, direct message ID, or channel link) or let the bot automatically generate and track a new channel post.
  - Set reminder schedules: `Daily (08:00 UTC / 10:00 UTC+2)`, `Monthly (1st of each month)`, `Custom interval (hours)`, or `Manual`.
- **Intelligent `@Stickers` Parser**:
  - Parses forwarded `/packstats` reports from `@Stickers` in both **English** and **Ukrainian** localization (e.g. `Статистика набору наліпок`, `Використано/Встановлено/Вилучено сьогодні/вчора`, `Усього використань/встановлень/вилучень`).
  - Supports both `t.me/addstickers/...` and `telegram.me/addstickers/...` links, multi-period summaries, and date ranges.
  - Prevents accidental triggers of the media converter fallback prompt when forwarding text stats.
- **Automated Channel Post Synchronizer**:
  - Computes deltas (`+1 972 📈`, `+91 📈`, `+5`) compared to previous snapshot.
  - Formats and instantly posts or edits the bound post in the channel using Markdown:
    ```markdown
    Stickerpack: [Pack Title](https://t.me/addstickers/pack_name)
    Created - 04.03.2026

    *Last stats*
    All time used: 12 684 (+1 972 📈)
    All time installed: 746 (+91 📈)
    All time deleted: 29 (+5)
    ```
- **Consolidated Reminder Scheduler**:
  - Background service checks for due reminders every minute.
  - If multiple packs trigger simultaneously (e.g. on the 1st of the month), consolidates them into a single summary reminder message with direct links to `@Stickers` `/packstats`.
- **Streamlined Sticker Pack Management (`/packs`)**:
  - Compact **10-pack pagination grid** (5 rows × 2 columns).
  - Clean pagination navigation bar (`⬅️`, `📄 page / totalPages`, `➡️`).
  - Dedicated **Action Card View** per pack (*"What action do you want to perform with this sticker pack?"*) offering `🔄 Refresh Stats`, `🗑 Delete from bot DB`, and `🔙 Back to list` to prevent accidental missclick deletions.

---

### 🎬 Advanced Video & Media Processing
- **Multi-Format Processing**: Convert photos (JPG, PNG, WebP), videos (MP4, WebM, MOV), transparent/animated GIFs, documents, and existing Telegram stickers.
- **Static `.webp` Sticker Mode**: Optional toggle in `/settings` to output static images (PNG, JPG, WebP) as Telegram static `.webp` stickers (`512px` max side, `<= 512 KB`, alpha transparency, corner rounding, and chroma key support) instead of 3s `.webm` video stickers.
- **Aspect Ratio & Geometry Preservation**: Scales video dimensions to match Telegram's exact constraints (largest dimension is 512px, the other is scale-proportional and even) without adding empty padding or black bars.
- **Size-Constrained Multi-Pass Encoding**: Strict adherence to Telegram's **256 KB** sticker size limit via adaptive multi-pass VP9 encoding with yuva420p alpha transparency.
- **Advanced Video Compression Engine**:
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

---

### 🔍 Image Upscale & Restoration Mode (`/upscale`)
- Dedicated mode isolated from Sticker Mode with its own settings (`1x Restore` / `2x Upscale`, `Photo` / `Art & Anime` models, `Denoise`, `Sharpen`, `PNG` / `WebP` output).
- Powered by portable **`realesrgan-ncnn-vulkan`** (Vulkan GPU, auto-downloaded to `tools/realesrgan/win-x64/` or via `scripts/ensure-upscaler.ps1`) with automatic alpha-safe **FFmpeg** fallback (`deblock` / `hqdn3d` / `cas` + `lanczos`).
- Guarded by a dedicated `MaxConcurrentUpscales` semaphore (default `1`), `MaxUpscaleInputDimension` (`2048px`), tiled inference (`UpscaleTileSize = 256`), and uncompressed `SendDocument` delivery (with 48 MB PNG→WebP fallback).

---

### 🛡️ Concurrency, DoS Protection & Resilience
- **Per-User Sequential Queue (`UserMediaQueue`)**: Eliminates race conditions and guarantees FIFO order for each user's submissions.
- **Rate Limiting & Flood Protection**: Rejects extra requests when a user's queue exceeds `MaxUserQueueLimit`.
- **Global Concurrency Semaphore**: Prevents CPU starvation by throttling simultaneous FFmpeg encodes via `MaxConcurrentEncodes`.
- **Process Timeout & Zombie Tree Killer**: Enforces `ProcessTimeoutSeconds` on FFmpeg/FFprobe and terminates entire process trees on cancellation or timeout.
- **20 MB Guard**: Pre-download file size check prevents Telegram API `400 Bad Request: file is too big`.
- **Task Cancellation (`/cancel`)**: Users can cleanly cancel their currently running and pending jobs at any time.
- **Persistence & Administration**:
  - **SQLite Database**: Thread-safe persistence of user settings, tracked packs, stats history, channel configurations, and username mappings.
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
├── TelegramHandlerBot.sln           # Solution referencing host, Core, and Tests
├── Program.cs                       # Application bootstrap, DI, FFmpeg bootstrapper, and Host configuration
├── TelegramHandlerBot.csproj        # Worker Service host project file
├── appsettings.json                 # Bot settings (Token, Username, AdminId, Limits, FFmpeg options)
├── scripts/
│   ├── ensure-ffmpeg.ps1            # Standalone CLI downloader/updater for shared FFmpeg binaries
│   └── ensure-upscaler.ps1          # Standalone CLI downloader for portable Real-ESRGAN (Vulkan)
├── tools/
│   ├── ffmpeg/win-x64/              # Single shared FFmpeg full_build-shared folder (auto-managed)
│   └── realesrgan/win-x64/          # Portable Real-ESRGAN ncnn-vulkan + models (auto-managed)
├── Services/                        # Host layer (UpdateHandler, BotBackgroundService, PackManager, Scheduler)
├── TelegramHandlerBot.Core/         # Core class library (FFmpegService, FFmpegBootstrapper, SQLite, Parser, Formatter, Localization, Queue)
└── TelegramHandlerBot.Tests/        # xUnit unit & FFmpeg integration test suite
```

---

## 🚀 Setup & Installation

### 1. Prerequisites
- Install [.NET 10.0 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).
- **FFmpeg & FFprobe**: On Windows x64, binaries (`full_build-shared`, without `ffplay.exe`) are automatically downloaded and updated into the single shared folder `tools/ffmpeg/win-x64/` on startup via `FFmpegBootstrapper` (configurable via `AutoUpdateFFmpeg`, `FFmpegUpdateCheckHours`, `ToolsDirectory`). You can also manage or pre-fetch them manually:
  ```powershell
  powershell -ExecutionPolicy Bypass -File .\scripts\ensure-ffmpeg.ps1
  powershell -ExecutionPolicy Bypass -File .\scripts\ensure-ffmpeg.ps1 -CheckOnly
  ```
  On Linux/macOS, ensure `ffmpeg` and `ffprobe` are available in `PATH` or set `FFmpegPath`/`FFprobePath` in `appsettings.json`.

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
- `/sticker` - Creates a video sticker from replied media in group or private chats using your individual conversion settings.
- `/upscale` - Opens the Image Upscale & Restoration Mode menu (`1x`/`2x`), or upscales replied/captioned image media directly.
- `/settings` - Displays interactive inline keyboard menu for media conversion.
- `/stats` - Displays global bot statistics (media received, stickers created, reformatted, total volume).
- `/cancel` - Aborts the user's currently processing and queued tasks.
- `/packs` - Opens the sticker pack & channel statistics management menu (paginated list, action card menu).
- `/addpack` - Starts the interactive wizard to register a sticker pack for statistics tracking.
- `/setstats <short_name>` - Manually binds the next forwarded `@Stickers` stats message to a specific sticker pack.

### Admin Commands
- `/status` - Displays real-time server information, memory usage, active queues, and semaphore slots.
- `/white_list` - Shows and manages whitelisted users (with inline delete buttons).
- `/white_list add <id|@username>` - Adds a user to the whitelist.

### Settings Menu (`/settings`)
- **Compression**:
  - Duration Category: `⏱ Up to 3s` / `⏱ Up to 10s`
  - Compression Mode: `🧠 Adaptive` / `✂️ Trim` / `📦 Heavy Compression`
  - Speed: `1x` / `1.5x` / `2x`
- **Corners**: `None`, `Small (20px)`, `Medium (40px)`, `Large (80px)`, `Circle / Ellipse`.
- **Chroma Key (GIF Background Removal)**: `Disabled`, `Black`, `White`.
- **Static Image Format**: `WebM (video)` / `WebP (static)`.
- **Sticker Extraction**: Enabled / Disabled.
- **Language**: `Українська 🇺🇦` / `English 🇬🇧`.
- **Reset Settings**: Restores default preferences while preserving interface language.

---

## 📖 How to Track Sticker Pack Statistics

1. **Add Bot to Your Channel**:
   - Add the bot to your statistics channel (e.g. `@MyStickerStats`) as an administrator with permissions to post and edit messages.
2. **Add a Sticker Pack**:
   - Send `/addpack` to the bot and follow the interactive wizard.
   - Send a sticker from the pack or paste its link/short name.
   - Enter or select the creation date (`📅 Today` or `DD.MM.YYYY`).
   - Forward a post from your channel (or provide its ID/link), or choose to let the bot create a new post.
   - Select your desired reminder schedule.
3. **Receive Scheduled Reminders**:
   - At the scheduled time, the bot will remind you to check your stats from `@Stickers`.
   - If multiple packs are due at the same time, you will receive one consolidated reminder listing all packs with direct links.
4. **Update Channel Statistics**:
   - In `@Stickers`, run `/packstats`, select your pack, and forward the reply directly to your bot.
   - The bot parses the metrics, updates the SQLite database, calculates deltas, and automatically edits/creates the post in your channel.
5. **Manage Packs (`/packs`)**:
   - Browse your packs using the 10-pack pagination grid (`⬅️`, `➡️`).
   - Tap any pack to open its action menu to refresh the channel post or delete the pack from tracking.

<div align="center">
  <img src="assets/bot-icon.png" width="112" height="112" alt="TelegramStickerHandlerBot Icon" />
  <h1>TelegramStickerHandlerBot</h1>
  <p><strong>Telegram Media-to-Sticker, AI Image Upscaler &amp; Sticker Pack Statistics Bot</strong></p>
  <p>
    <a href="https://github.com/YaroslavPetrushko/TelegramStickerHandlerBot/actions/workflows/ci.yml"><img src="https://github.com/YaroslavPetrushko/TelegramStickerHandlerBot/actions/workflows/ci.yml/badge.svg" alt="CI" /></a>
    <a href="https://github.com/YaroslavPetrushko/TelegramStickerHandlerBot/releases"><img src="https://img.shields.io/github/v/release/YaroslavPetrushko/TelegramStickerHandlerBot" alt="Release" /></a>
    <a href="https://dotnet.microsoft.com/download/dotnet/10.0"><img src="https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&amp;logoColor=white" alt=".NET 10.0" /></a>
    <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-green.svg" alt="License: MIT" /></a>
  </p>
  <p>
    🇬🇧 <strong>English</strong> &nbsp;|&nbsp; <a href="README.uk.md">🇺🇦 Українська</a>
  </p>
  <p>
    <a href="CHANGELOG.md">Changelog</a> &nbsp;·&nbsp; <a href="ROADMAP.md">Roadmap</a> &nbsp;·&nbsp; <a href="CONTRIBUTING.md">Contributing</a>
  </p>
</div>

---

A fast, configurable **.NET 10.0** Telegram bot that combines high-efficiency video/static sticker conversion (**WebM VP9**, static **WebP**, transparent **GIF**), portable **Real-ESRGAN (Vulkan)** AI image restoration/upscaling, and automated multi-channel **@Stickers** statistics tracking.

Powered by **FFmpeg**, **Real-ESRGAN ncnn-vulkan**, and **SQLite**, with a fully localized interactive interface in **English 🇬🇧** and **Ukrainian 🇺🇦**.

*(Routine fixes and minor enhancements are tracked in [CHANGELOG.md](CHANGELOG.md); this README covers core features, setup, and usage.)*

---

## ✨ Key Features

### 🎬 Video, GIF & Static Sticker Processing
- **VP9 Video Stickers (`<= 256 KB`)**:
  - Smart alpha detection: opaque clips encode as `yuv420p` to spend 100% of the byte budget on visual detail; alpha/rounded/chroma-keyed clips use `yuva420p`.
  - Pure 2-pass VBR engine (`-aq-mode 2 -enable-tpl 1 -arnr-maxframes 7 -arnr-strength 4`) with `Adaptive` (`-cpu-used 1`, ~96.5% fill window), `Heavy` (`-cpu-used 0`, ~98.5% fill window), and `Trim` modes.
  - Preserves native FPS (`10–30 fps`, automatic step-down `20` → `15` fps when complex clips exceed 256 KB), duration limits (`3s` / `10s`), and speed multipliers (`1x` / `1.5x` / `2x`).
- **Static `.webp` Sticker Mode (`<= 512 KB`)**:
  - Dedicated toggle for static images (`.png`, `.jpg`, `.jpeg`, `.webp`) with premultiplied alpha scaling (`premultiply` / `unpremultiply`) to eliminate white contour halos.
  - Optional **Auto-trim transparent margins** (`alphaextract,bbox`).
  - Flexible delivery: **Sticker** (`.webp`), **PNG File** (lossless RGBA `.png`, avoiding Telegram's automatic `.webp` document-to-sticker promotion), or **Both**.
- **Transparent `.gif` Export**:
  - Single-command 2-pass `palettegen` + `paletteuse` (`format=rgba`, `bayer:bayer_scale=5`, `diff_mode=rectangle`).
  - 3-step adaptive size optimizer (no upscaling, no 30 fps `Crossfade` bump, targeting `<= 2 MB` for 3s / `<= 4 MB` for 10s).
  - Delivered via `SendDocument(..., disableContentTypeDetection: true)` so Telegram skips GIF-to-MP4 conversion and preserves transparency.
- **Time & Loop Effects** *(video/GIF inputs)*: `Crossfade`, `Boomerang`, `Reverse`, and `Freeze Frame`.
- **Aspect Ratio Center-Crop Presets** *(photos, videos & GIFs)*: `Original`, `1:1`, desktop (`16:9`, `4:3`, `3:2`), and mobile (`9:16`, `3:4`, `4:5`) — nearest-even center-crop with zero transparent padding.
- **Corner Rounding & Chroma Key**:
  - Geometric rounding (`None`, `Small`, `Medium`, `Large`, `Circle / Ellipse`) scaled proportionally to frame size.
  - Chroma key presets (`Black`, `White`, `Green`, `Blue`) with 3 tolerance levels (`Low: 0.05`, `Medium: 0.15`, `High: 0.28`).
- **Sticker Extraction & Reformatting**: Forward any sticker (`.webp` → transparent `.png`, `.webm` → `.mp4`/`.webm`, `.tgs`) when reformatting is disabled, or reformat existing stickers using your active settings.

### 🔍 Image Upscale & Restoration Mode (`/upscale`)
- Isolated mode separate from Sticker Mode, plus one-shot `/upscale` as a reply or caption to any image.
- **Scale & Model Presets**: `1x Restore` (denoise & de-artifact without resizing) and `2x Upscale` using **`realesrgan-x4plus`** (`Photo`) or **`realesrgan-x4plus-anime`** (`Art / Anime`).
- **Enhancement Filters**: `Denoise` (`Off` / `Low` / `Med` / `High` via `deblock` + `hqdn3d`, split/merged around the alpha plane to preserve transparency) and `Sharpen` (`Off` / `Subtle` / `Strong` via `cas`).
- **Portable Engine + Automatic Fallback**: Auto-downloads `realesrgan-ncnn-vulkan` (`v0.2.5.0`) into `tools/realesrgan/win-x64/`. If Vulkan GPU or the binary is unavailable, falls back seamlessly to alpha-safe FFmpeg Lanczos + denoise/CAS.
- **Guardrails & Delivery**: Dedicated `MaxConcurrentUpscales` semaphore (default `1`), `MaxUpscaleInputDimension` (`2048px`), tiled inference (`UpscaleTileSize = 256`), timeout + process-tree termination, and uncompressed `SendDocument` delivery (`PNG` / `WebP`, automatic PNG → WebP fallback above `48 MB`).

### 📊 Sticker Pack Statistics & Multi-Channel Manager
- **Multi-Channel Support**: Link multiple statistics channels per user (`UserChannels` composite key `(UserId, ChannelId)` with automatic transactional SQLite migration). Pick the target channel during `/addpack` and manage/unlink channels inside `/packs`.
- **Interactive Setup Wizard (`/addpack`)**: Step-by-step binding of pack short name/sticker, creation date (`Today` or `DD.MM.YYYY`), existing/new channel post, and reminder schedule (`Monthly`, `Daily`, `Every 12h`, `Custom 1–720h`, `Manual`).
- **Pack Management & Editing (`/packs`)**: 10-pack paginated grid (5×2) with an Action Card showing channel, post ID, and interval — plus **Edit Settings** to change reminder frequency, creation date, linked post ID, or linked channel without deleting the pack.
- **Stats History & Trend Reports (`/packhistory`)**: Computes **7-day (weekly)** and **30-day (monthly)** growth deltas, renders Unicode trend sparklines (`▁▂▃▄▅▆▇█`), and lists recent snapshots from `StickerPackStatsHistory`.
- **Localized `@Stickers` Parser & Scheduler**: Parses English, Ukrainian, and Russian `/packstats` reports, supports both 4-argument and 2-step `/setstats <short_name>`, updates channel posts in HTML (`ParseMode.Html`), and sends consolidated multi-pack reminders via `PeriodicTimer`.

### 🛡️ Reliability, Concurrency & Dev Diagnostics
- **Per-User FIFO Queue (`UserMediaQueue`)**: Sequential processing per user with flood protection (`MaxUserQueueLimit`), whitelist bypass (`/white_list`), and idle queue cleanup.
- **Separate Semaphores & Timeouts**: Isolated `_ffmpegSemaphore` and `_upscaleSemaphore`, configurable process timeouts with `Kill(entireProcessTree: true)`, and a **20 MB** Telegram `getFile` guard.
- **Unified `/cancel`**: Aborts active/queued media jobs **and** any active `/addpack`, pack-edit, or 2-step `/setstats` session.
- **SQLite Integrity**: `WAL` journal mode, `busy_timeout = 5000`, `ForeignKeys = true` (`ON DELETE CASCADE`), and domain-scoped `.NET 10` `Lock` synchronization.
- **Dev Mode Processing Summary**: Automatically active in `#if DEBUG` builds or `Development` environment (or overridden via `DevProcessingSummary` in `appsettings.json`), displaying input/output formats, sizes, dimensions, active settings, and encode time (video/GIF only). Attached as document caption for `PNG`/`GIF` or reply message for stickers.
- **Automated Test Suite**: 65 **xUnit** unit and FFmpeg integration tests covering parser, HTML formatters, localization parity/XML validity, SQLite migrations/CRUD, queue invariants, media pipelines, and upscaler fallbacks.

---

## 🛠️ Tech Stack

| Component | Details |
| :--- | :--- |
| **Runtime** | [.NET 10.0 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (C# 14) |
| **Telegram API** | `Telegram.Bot` `v22.10.3.1` |
| **Database** | `Microsoft.Data.Sqlite` `v10.0.12` (WAL + Foreign Keys) |
| **Media Engine** | Shared **FFmpeg / FFprobe** (`GyanD/codexffmpeg` `full_build-shared`, auto-managed) |
| **AI Upscaler** | Portable **Real-ESRGAN ncnn-vulkan** `v0.2.5.0` (auto-managed, optional FFmpeg fallback) |
| **Hosting & Testing** | `Microsoft.Extensions.Hosting` `v10.0.12`, `xUnit` `v2.9.3` |

---

## 📁 Project Structure

```text
├── .github/workflows/               # GitHub Actions CI & release workflows (ci.yml, release.yml)
├── TelegramHandlerBot.sln           # Solution (host, Core library, xUnit tests)
├── TelegramHandlerBot.csproj        # Worker Service host (embeds assets/bot-icon.ico)
├── Program.cs                       # DI setup, FFmpeg & Upscaler bootstrappers, host start
├── CONTRIBUTING.md                  # Contribution guide & translation workflow
├── appsettings.json                 # Local config (gitignored; see setup example below)
├── assets/
│   ├── bot-icon.png                 # 1024×1024 avatar for BotFather (/setuserpic)
│   └── bot-icon.ico                 # Multi-size Windows icon (16/32/48/64/128/256 px)
├── scripts/
│   ├── ensure-ffmpeg.ps1            # Standalone downloader/updater for shared FFmpeg
│   └── ensure-upscaler.ps1          # Standalone downloader for Real-ESRGAN (Vulkan)
├── strings/                         # Auto-discovered JSON localization files (uk.json, en.json, ...)
├── tools/                           # Shared auto-managed binaries (gitignored)
│   ├── ffmpeg/win-x64/              # FFmpeg full_build-shared + ffmpeg-manifest.json
│   └── realesrgan/win-x64/          # realesrgan-ncnn-vulkan.exe + models/
├── Services/                        # Telegram host layer (UpdateHandler, BotBackgroundService, PackManager, Scheduler)
├── TelegramHandlerBot.Core/         # Core library (FFmpegService, ImageUpscalerService, Bootstrappers, SQLite, Parser, Formatter, Localization, Queue)
└── TelegramHandlerBot.Tests/        # xUnit unit & FFmpeg integration test suite
```

---

## 🚀 Setup & Installation

### 1. Prerequisites
- Install [.NET 10.0 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).
- **FFmpeg & Real-ESRGAN (Windows x64)**: Automatically downloaded into `tools/` on startup by `FFmpegBootstrapper` and `UpscalerBootstrapper`. You can also pre-fetch or verify them manually:
  ```powershell
  powershell -ExecutionPolicy Bypass -File .\scripts\ensure-ffmpeg.ps1
  powershell -ExecutionPolicy Bypass -File .\scripts\ensure-upscaler.ps1
  ```
  On Linux/macOS, provide `ffmpeg`/`ffprobe` in `PATH` (or configure `FFmpegPath`/`FFprobePath`/`UpscalerPath` in `appsettings.json`).

### 2. Configuration
Create `appsettings.json` in the repository root:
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
*(Optional: set `"DevProcessingSummary": true/false` to override automatic Debug/Development behavior.)*

### 3. Build, Test & Run
```bash
dotnet restore
dotnet test
dotnet run
```

### 4. Recommended BotFather Settings
| Setting | Value | Reason |
| :--- | :--- | :--- |
| **Allow Groups** (`/setjoingroups`) | `Enabled` | Enables `/sticker` and `/upscale` replies in group chats. |
| **Group Privacy** (`/setprivacy`) | `Enabled (ON)` | Bot only reads explicit commands in groups. |
| **Inline Mode** (`/setinline`) | `Disabled (OFF)` | Not implemented (encoding exceeds inline timeouts). |
| **Menu Button** | `Commands` | Displays the `/` command menu next to the input box. |
| **Channel Admin Rights** | `Post` + `Edit Messages` | Required for publishing and updating stats channel posts. |
| **Bot Avatar** (`/setuserpic`) | `assets/bot-icon.png` | Official bot icon. |

---

## ⚙️ Commands

### User Commands
| Command | Description |
| :--- | :--- |
| `/start` | Start the bot and view usage instructions. |
| `/settings` | Open the active mode settings menu (Sticker Mode or Upscale Mode). |
| `/language` | Open the standalone language selector menu (auto-populated from `strings/*.json`). |
| `/sticker` | Create a sticker from replied or captioned media using your settings (works in groups and private chats). |
| `/upscale` | Open the AI Upscale & Restoration Mode menu (`1x`/`2x`), or upscale a replied/captioned image directly. |
| `/packs` | Manage tracked sticker packs, edit pack settings, view trends, and manage linked channels. |
| `/addpack` | Start the interactive wizard to register a new sticker pack for statistics tracking. |
| `/packhistory` | View 7-day / 30-day growth deltas, trend sparkline, and recent snapshots for a pack. |
| `/setstats` | Update stats directly (`/setstats <short_name> <used> <installed> <deleted>`) or bind the next forwarded `@Stickers` report (`/setstats <short_name>`). |
| `/stats` | Display global bot statistics (media received, stickers created/reformatted, images upscaled, volume). |
| `/cancel` | Cancel the current media queue or active `/addpack`, pack-edit, or `/setstats` session. |

### Admin Commands
| Command | Description |
| :--- | :--- |
| `/status` (`/health`, `/check`) | Show health status, active queues, FFmpeg/Upscale semaphore slots, active upscaler engine, and memory usage. |
| `/white_list [id\|@username]` | View whitelisted users or add/remove users who bypass queue limits. |

---

## 📖 Tracking Sticker Pack Statistics

1. **Link a Channel**: Add the bot as an administrator to your statistics channel with **Post Messages** and **Edit Messages** permissions. (You can link multiple channels.)
2. **Add a Pack**: Run `/addpack`, pick a channel (if you have more than one), send a sticker or pack link, set the creation date, bind an existing post (or let the bot create a new one), and pick your reminder interval.
3. **Receive Reminders**: A background scheduler sends consolidated reminders when updates are due.
4. **Sync Reports**: Forward the `/packstats` reply from `@Stickers` directly to the bot (or use `/setstats`). The bot computes deltas, records history, and edits the channel post automatically.
5. **Analyze & Edit**: Use `/packs` or `/packhistory` to inspect 7-day / 30-day trends, edit reminder frequency/date/post/channel, or unlink channels and packs.

---

## 🌐 Adding a New Language (`strings/*.json`)

The bot automatically discovers all `*.json` files inside `strings/` at startup (or from the custom `Telegram:StringsDirectory` path in `appsettings.json`). To contribute a new language (e.g. French):

1. Copy `strings/en.json` to `strings/fr.json`.
2. Update the `_meta` block (`code`, `name`, `nativeName`, `flag`, `order`) and translate the values inside `"strings"`.
3. Keep all `{0}` / `{1}` placeholders and Telegram HTML tags (`<b>`, `<code>`, `<a href="...">`) intact. Missing keys automatically fall back to English (`en`).
4. Run `dotnet test` — automated tests verify JSON syntax, key parity, placeholder matching, and HTML well-formedness across every locale file.

---

## 📄 License

This project is licensed under the **MIT License** — see the [LICENSE](LICENSE) file for details.

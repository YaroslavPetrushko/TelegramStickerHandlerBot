# 🎬 Telegram Media Encoder Bot
A lightweight, robust, and highly configurable Telegram bot built on **.NET 10.0** that automates the conversion of various media files (photos, videos, GIFs, documents, and stickers) into compliant Telegram **WebM Video Stickers** (`.webm`).
It uses **FFmpeg** under the hood for hardware/software video filtering and encoding, and supports a rich set of user-specific configurations via an interactive inline settings menu.
---
## ✨ Features
- **Multi-Format Processing**: Convert photos, videos, transparent GIFs, documents, and static/video stickers.
- **Dynamic Optimization**: Scales video dimensions to match Telegram's exact constraints (largest dimension is 512px, the other is scale-proportional and even).
- **Size-Constrained Encoding**: Automatically compresses videos using multi-pass/iterative CRF and bitrate adjustments to ensure files do not exceed Telegram's strict **256 KB** sticker size limit.
- **Flexible Video Duration Modes**:
    - `Trim`: Cut video to the first 3 seconds (Telegram standard limit).
    - `10s Sticker`: Speed up the video (up to 1.5x) and trim it to 10 seconds.
    - `Adaptive`: Trim frames dynamically from the end to maintain quality at $\ge 150\text{ Kbps}$ within the size limit.
    - `Heavy`: Keep the full duration (up to 30s) and compress heavily down to $50\text{ Kbps}$.
- **Corner Rounding**: Custom pixel-level masking in FFmpeg to round sticker corners (`None`, `Small: 20px`, `Medium: 40px`, `Large: 80px`, or `Circle/Ellipse`).
- **Chroma Key Background Removal**: Key out black or white backgrounds from GIFs that lost transparency during Telegram's upload conversion.
- **Sticker Reformatting**: Convert existing Telegram stickers (static WebP/video WebM) back to customizable files or reprocess them.
- **Dual Localization**: Fully localized in **Ukrainian 🇺🇦** and **English 🇬🇧**.
- **Performance, Safety & Persistence**:
    - **SQLite Database Integration**: Thread-safe user configuration persistence with automatic schema generation and one-time JSON settings migration (`usersettings.json` to `usersettings.db`).
    - **Auto Temp Cleanup**: Automated housekeeping at startup and periodic background purge of files older than 1 hour from the `temp/` folder.
    - Concurrency control via a global semaphore to prevent CPU starvation from concurrent FFmpeg processes.
    - Discards old messages sent while the bot was offline.
---
## 🛠️ Tech Stack & Dependencies
- **Runtime**: [.NET 10.0 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- **Telegram APIs**: [Telegram.Bot v22.10.3.1](https://github.com/TelegramBots/Telegram.Bot)
- **Database**: [Microsoft.Data.Sqlite v10.0.12](https://www.nuget.org/packages/Microsoft.Data.Sqlite) for lightweight SQLite operations.
- **Video Engine**: FFmpeg (integrated via [FFMpegInstaller.Windows.x64](https://www.nuget.org/packages/FFMpegInstaller.Windows.x64) for local Windows builds, with global fallback for Linux/Docker environments).
- **Configuration & DI**: `Microsoft.Extensions.Hosting v10.0.12` and `Microsoft.Extensions.Configuration.Binder v10.0.12`
---
## 📁 Project Structure
```
├── Program.cs                  # Application bootstrap, DI, and Host configuration
├── TelegramHandlerBot.csproj   # Project file listing target framework and NuGet packages
├── appsettings.json            # Bot settings (Token, Username, AdminId, Limits)
├── usersettings.db             # Local SQLite database persisting user settings
├── usersettings.json.bak       # Backup of legacy JSON configurations (created after migration)
└── Services/
    ├── BotBackgroundService.cs # IHostedService running the update loop and cleaning temp files
    ├── BotSettings.cs          # Strong-typed representation of appsettings.json config
    ├── UserSettings.cs         # Settings models and enums (Language, Rounding, Compression)
    ├── UserSettingsService.cs  # Thread-safe SQLite manager for loading/storing user settings
    ├── Localization.cs         # Dictionary holding UA and ENG localized UI text
    ├── FFmpegService.cs        # Processor executing complex FFmpeg and FFprobe filter chains
    └── UpdateHandler.cs        # Orchestrator route and handler for messages and settings inline query callbacks
```
---
## 🚀 Setup & Installation
### 1. Prerequisites
- Install [.NET 10.0 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).
- Download and install [FFmpeg](https://ffmpeg.org/download.html) and ensure it's in your system `PATH` (if not running on Windows, where the NuGet package auto-extracts it).
### 2. Configuration
Create/edit `appsettings.json` in the root of the project:
```json
{
  "Telegram": {
    "Token": "YOUR_TELEGRAM_BOT_TOKEN",
    "BotUsername": "@YourBotUsername",
    "AdminId": "YOUR_ADMIN_CHAT_ID",
    "OfflineMessageLimitMinutes": 5
  }
}
```
### 3. Run the Bot
Restore dependencies and run the application:
```bash
dotnet restore
dotnet run
```
---
## ⚙️ Commands & Interactive Settings
- `/start` - Sends welcoming message and user guides.
- `/settings` - Displays interactive inline keyboard menu to change:
    - **Language** (UA / ENG)
    - **Long Video Mode** (Trim, 10s sticker, Adaptive quality, Heavy compression)
    - **Corner Rounding** (None, Small, Medium, Large, Circle)
    - **Sticker Reformatting** (Toggle processing of incoming stickers)
    - **Chroma Key BG Removal** (None, Black, White)
    - **Reset to Defaults** (Restores all options to default while preserving language)
---
## 📋 Planned / Work In Progress
- **Integrated Sticker Pack Management**: Use Telegram Bot API methods (`CreateNewStickerSet`, `AddStickerToSet`, `DeleteStickerFromSet`), so users can manage their sticker packs directly through bot.

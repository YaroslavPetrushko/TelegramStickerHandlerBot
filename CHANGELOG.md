# Changelog

All notable changes to **TelegramHandlerBot** are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

> **Documentation policy:** Routine fixes, refactors, and minor improvements are recorded here. `README.md` is updated only when adding or changing major user-facing features or setup requirements.

---

## [Unreleased]

---

## [1.0.0] - 2026-12-27

### Added
- **GitHub Repository & CI/CD**:
  - Added `.github/workflows/ci.yml` for automated `.NET 10` + FFmpeg builds and xUnit tests on pushes/PRs to `main` and `develop`.
  - Added `.github/workflows/release.yml` to verify tests and publish a `win-x64` release ZIP archive (`TelegramHandlerBot-<tag>-win-x64.zip`) automatically on `v*` tags.
  - Added `CONTRIBUTING.md` (branching, local verification, and `strings/*.json` translation guide) plus badges and MIT license references in bilingual `README.md` / `README.uk.md`.
- **Dedicated `/language` Command & Pluggable JSON Localization (`strings/*.json`)**:
  - Replaced hardcoded dictionaries in `Localization.cs` with `LocalizationCatalog` auto-discovering UTF-8 JSON locale files from `strings/` (`strings/uk.json`, `strings/en.json`, plus configurable `BotSettings.StringsDirectory`), supporting optional `_meta` metadata (`code`, `name`, `nativeName`, `flag`, `order`), English fallback for missing keys, and safe skipping of malformed JSON files with startup warning logs.
  - Added `UserSettings.LanguageCode` (ISO string) and SQLite `LanguageCode` column with automatic idempotent `ALTER TABLE` + backfill migration from legacy `BotLanguage` integers (`0 → uk`, `1 → en`).
  - Added standalone `/language` command with a dynamic 2-column inline language picker generated from `Localization.AvailableLocales`, confirmation toast (`LangChangedToast`), and `Close` button; `/settings` → **Language** shares the same dynamic picker with `Back`.
  - Moved `/cancel`, `/stats`, `StickerStatsFormatter.FormatHistoryReport`, and `StickerStatsSchedulerService` reminder messages into JSON locale files.
  - Added xUnit validation tests for key parity, `{0}` placeholder matching, custom locale auto-discovery/fallback/malformed JSON handling, and legacy SQLite `LanguageCode` migration.
- **Sticker Pack Statistics & Channel Manager Enhancements**:
  - **Multi-Channel Support**: Rebuilt `UserChannels` schema with composite `PRIMARY KEY (UserId, ChannelId)` (automatic transactional SQLite migration), added `GetUserChannels` / `RemoveUserChannel`, channel selection in `/addpack` when multiple channels are active, and a **Channels** management screen inside `/packs`.
  - **Edit Existing Pack Settings**: Added **Edit Settings** menu on the `/packs` Action Card to update reminder frequency (`Monthly` / `Daily` / `Every 12h` / `Custom hours` / `Manual`), creation date, linked channel post ID (or create a new post), and linked channel (when multiple channels exist) without deleting the pack.
  - **Stats History & Trend Reports**: Added `GetPackStatsHistory`, `StickerStatsFormatter.BuildSparkline`, `ComputePeriodDelta`, and `FormatHistoryReport` with 7-day/30-day growth deltas, Unicode trend sparklines, and recent snapshots accessible via the Action Card or `/packhistory`.
  - **Session Cancellation & 2-Step `/setstats`**: `/cancel` now aborts active `/addpack`, pack-edit, and 2-step `/setstats <short_name>` sessions alongside queued media jobs. Also fixed legacy Markdown backticks on `/addpack` Step 1 invalid-pack error.
- **Image Upscale & Restoration Mode (`/upscale`)**:
  - Dedicated mode isolated from Sticker Mode (`BotWorkMode.Sticker` / `BotWorkMode.Upscale`) with persisted settings (`UpscaleScale`: `1x`/`2x`, `UpscaleModel`: `Photo`/`ArtAnime`, `UpscaleDenoise`: `Off`/`Low`/`Medium`/`High`, `UpscaleSharpen`: `Off`/`Subtle`/`Strong`, `UpscaleFormat`: `Png`/`Webp`) and automatic SQLite `ALTER TABLE` migrations.
  - Added `UpscalerBootstrapper` (`tools/realesrgan/win-x64/`) + standalone `scripts/ensure-upscaler.ps1` for portable `realesrgan-ncnn-vulkan` (`v0.2.5.0`) auto-download, with safe Zip extraction and manifest tracking.
  - Added `ImageUpscalerService` with alpha-safe FFmpeg pre/post-processing (`hqdn3d` / `deblock` split/merge on alpha plane, `cas` Contrast Adaptive Sharpen), Real-ESRGAN Vulkan inference (`-t 256`), automatic FFmpeg Lanczos fallback when Vulkan/binaries are unavailable, `MaxUpscaleInputDimension` (`2048px`) guard, and 48 MB PNG→WebP Telegram safety fallback.
  - Added dedicated `_upscaleSemaphore` (`MaxConcurrentUpscales = 1`), `/upscale` command (menu + reply/caption support), `ImagesUpscaled` stat, `/status` engine/slot info, and `ProcessingSummaryFormatter.FormatUpscaleHtml` Dev Summary support.
- **Dev Mode Processing Summary (Debug Diagnostics)**:
  - Added `ProcessingSummaryFormatter` (`TelegramHandlerBot.Core`) and nullable `BotSettings.DevProcessingSummary` override (auto-enabled in `#if DEBUG` builds or `IHostEnvironment.IsDevelopment()`, disabled in Release + Production).
  - Added `FFmpegService.GetMediaDimensionsAsync` (`ffprobe`) and encode timing (`Stopwatch`) to report input/output format, file sizes, final resolution, and active settings.
  - Attached directly as `caption` (`ParseMode.Html`) on `PNG`/`GIF` documents, or sent as a compact non-fatal reply message right after `.webp`/`.webm` stickers.
- **Aspect Ratio Center-Crop Presets**:
  - Added `AspectRatioPreset` (`Original`, `1:1`, desktop `16:9` / `4:3` / `3:2`, mobile `9:16` / `3:4` / `4:5`) in `/settings` → **Aspect Ratio (Crop)**, persisted in SQLite (`AspectRatio` column + `ALTER TABLE` migration).
  - Center-crops incoming photos, videos, and GIFs with even dimensions (`round(.../2)*2`) and zero transparent padding (opaque videos remain `yuv420p`).
- **Media Processing Enhancements**:
  - **Custom Chroma Key Presets & Tolerance**: Added `Green` (`0x00FF00`) and `Blue` (`0x0000FF`) presets alongside `Black`/`White`, plus `ChromaKeyTolerance` (`Low: 0.05/0.05`, `Medium: 0.15/0.08`, `High: 0.28/0.12`) shared across video, GIF, and static WebP/PNG pipelines. Tolerance buttons are always visible in the Remove Background submenu.
  - **Transparent `.gif` Video Export**: Added `VideoOutputFormat` (`WebmSticker` / `Gif` via single-command 2-pass `palettegen`+`paletteuse` with explicit `format=rgba`, `reserve_transparent=1`, `bayer:bayer_scale=5`, and `diff_mode=rectangle`) in `/settings` → **Video Format** (video/GIF inputs only; static PNG/JPG/WebP images remain unaffected). Includes adaptive 3-step size optimization (no upscaling, max `480px`/`400px`, no 30 fps `Crossfade` bump, proportional corner rounding) targeting `<= 2 MB` (3s) / `<= 4 MB` (10s). GIF files are sent via `SendDocument` with `disableContentTypeDetection: true` to prevent Telegram's automatic GIF-to-MP4 conversion and preserve transparency. (Animated WebP was dropped because Telegram/Windows treat it as a static 1-frame image; legacy `VideoFormat = 1` DB rows safely fall back to `WebmSticker`.)
  - SQLite columns and `ALTER TABLE` migrations for `ChromaTolerance` and `VideoFormat`.
- **Static `.webp` Image Polish**:
  - Added premultiplied alpha scaling (`premultiply=inplace=1` / `unpremultiply=inplace=1`) in `FFmpegService.ConvertToStaticWebpStickerAsync` to eliminate white/bright contour halos on straight-alpha PNGs during Lanczos downscaling.
  - Added `StaticWebpAutoTrim` setting and two-stage alpha bounding-box detection (`alphaextract,bbox=min_val=4` + `crop`) to automatically trim excess empty transparent margins.
  - Added `StaticWebpSquare1x1` setting (`pad=512:512:(ow-iw)/2:(oh-ih)/2:color=0x00000000`) to center static WebP stickers on a uniform `512×512` transparent square canvas (scaling tight-cropped content to `500px` when both Auto-trim and 1:1 are enabled).
  - Added `WebpDelivery` (`Sticker` / `Document` / `Both`) setting: delivers static `.webp` stickers (`sticker.webp`), lossless RGBA `.png` documents (`sticker.png`, avoiding Telegram's automatic `.webp`-document-to-sticker promotion), or both (reusing the filtered PNG for single-pass filter execution).
  - Added SQLite columns and `ALTER TABLE` migrations for `StaticWebpAutoTrim`, `StaticWebpSquare1x1`, and `WebpDelivery`, plus localized UA/ENG toggles inside `/settings` → **Image Format (WebM/WebP)**.
- **Code Quality, Architecture & Testing**:
  - Extracted **`TelegramHandlerBot.Core`** (`net10.0` class library) containing domain models, `UserSettingsService` (upgraded to `.NET 10` `Lock` + injectable `customDbPath`), `UserMediaQueue` (`Lock`), `Localization` (`FrozenDictionary`), `StickerStatsParser`, `StickerStatsFormatter`, `FFmpegService`, and `FFmpegBootstrapper`.
  - Added **`TelegramHandlerBot.Tests`** (`xUnit`, `net10.0`) covering parser layouts, formatter/HTML template XML validation, SQLite CRUD/`ON DELETE CASCADE`/clone isolation, `UserMediaQueue` FIFO/limits/cancellation, and `FFmpegService` integration tests verified with `ffprobe`.
- **Shared FFmpeg Auto-Bootstrapper (`FFmpegBootstrapper` & `scripts/ensure-ffmpeg.ps1`)**:
  - Switched from three ~212 MB static `.exe` binaries duplicated across `tools/`, `bin/Debug/`, and `bin/Release/` (~1.71 GB total) to a single shared `GyanD/codexffmpeg` **`full_build-shared`** installation in `tools/ffmpeg/win-x64/` (234.78 MB, ~87% smaller, without unused `ffplay.exe`, zero codec/filter loss).
  - Added startup auto-download/update check (`AutoUpdateFFmpeg`, `FFmpegUpdateCheckHours`, `ToolsDirectory` in `BotSettings`) tracked via `ffmpeg-manifest.json`, plus standalone `scripts/ensure-ffmpeg.ps1` (`-Force`, `-CheckOnly`).

### Changed
- Polished `/settings` and `/upscale` menu UX: `/settings` now opens the Upscale Mode menu directly (with language and mode summary) when Upscale Mode is active; split video summary into separate **Video format** (`WebM/GIF - 3s/10s - 1x/1.5x/2x`) and **Compression** lines; synced corner rounding labels with actual `CornerRadius` values (`32px`/`64px`/`128px`); made **Reformatting** a 1-click inline toggle (removing its submenu); shortened Ukrainian **Aspect Ratio** (`Пропорції`) and **Reset** (`Скинути`) labels; and combined **Reset** + **Close** into a single bottom utility row.
- Reorganized `/settings` inline keyboard layout: grouped sticker/media options into the top 4 two-column rows (swapping **Aspect Ratio** into row 2) and placed **Upscale Mode**, **Channel & Packs**, **Language**, **Reset Settings**, and **Close** on dedicated full-width rows at the bottom.
- **Upgraded `Adaptive` & `Heavy` VP9 Video Compression Engine** (`FFmpegService`, video inputs only):
  - Added combined JSON `ffprobe` metadata probe (`ProbeVideoInfoAsync`) detecting codec, `pix_fmt`, duration, `avg_frame_rate`, and alpha presence (`alpha_mode` tag / alpha pixel formats).
  - Smart `yuv420p` vs `yuva420p` encoding: opaque videos skip alpha side-data and spend 100% of the 256 KB budget on RGB detail.
  - Native FPS preservation (`10–30 fps`, keeping `30 fps` for `Crossfade`) instead of upsampling `15–24 fps` clips to `30 fps`, plus automatic FPS step-down fallback (`20` / `15` fps) when a clip cannot fit under 256 KB.
  - Pure 2-pass VBR with `-aq-mode 2 -enable-tpl 1 -arnr-maxframes 7 -arnr-strength 4 -quality good`, `-cpu-used 1` (`Adaptive`, `96.5%` fill window) / `-cpu-used 0` (`Heavy`, `98.5%` fill window), and `flags=lanczos` + premultiplied alpha scaling.
- Migrated all Telegram formatted messages from legacy `ParseMode.Markdown` to **`ParseMode.Html`** with unified `StickerStatsFormatter.EscapeHtml(...)` and properly escaped HTML entities (`&amp;`, `&lt;`, `&gt;`).
- Removed `<Content Include="tools\ffmpeg\win-x64\**\*.*">` copy rule from `TelegramHandlerBot.csproj` so `bin/Debug` and `bin/Release` share one tools folder.

### Removed
- Removed the redundant `StaticWebpSquare1x1` ("Square 1:1" transparent padding) toggle from `/settings` → **Photo Format** because unified **Aspect Ratio Center-Crop Presets** now cover `1:1` and other ratios without conflicting with user-selected presets (existing SQLite columns remain harmlessly ignored with default `0`).

---

## [0.5.0] - 2026-12-11

### Added
- **Static `.webp` Sticker Mode** (`StaticImageAsWebp` setting):
  - Toggleable in `/settings` → **Image Format (WebM/WebP)** (`WebM (video)` / `WebP (static)`), persisted in SQLite (`UserSettings.StaticImageAsWebp`) with automatic `ALTER TABLE` migration.
  - `FFmpegService.ConvertToStaticWebpStickerAsync`: encodes static images (`.png`, `.jpg`, `.jpeg`, `.webp`) via `libwebp` (`512px` max side, Lanczos scaling, RGBA alpha transparency, corner rounding, and chroma key background removal) with iterative quality fallback `[90, 80, 65, 50, 35]` to stay strictly under Telegram's **512 KB** static sticker limit.
  - Safe argument passing via `ProcessStartInfo.ArgumentList` (`RunFFmpegArgumentsAsync`).
  - Improved document image detection in `ExtractMedia` (supports `.webp`, `.png`, `.jpg`, `.jpeg` by both MIME type and file extension).
- **SQLite integrity & concurrency hardening**:
  - Enabled `ForeignKeys = true` in `SqliteConnectionStringBuilder` so `ON DELETE CASCADE` on `StickerPackStatsHistory` executes automatically, plus startup cleanup of legacy orphaned history rows.
  - Enabled SQLite `WAL` journal mode and `busy_timeout = 5000`.
  - Split global database lock into domain locks (`_settingsLock`, `_statsLock`, `_packsLock`).
  - Added `UserSettings.Clone()` so queued media jobs receive an immutable snapshot of user preferences.
  - Added `UserSettingsService.DeactivateUserChannelByChannelId` to deactivate linked channels when the bot is removed or loses admin permissions.
- **Markdown safety helpers**:
  - Added `StickerStatsFormatter.EscapeMarkdown` and `EscapeMarkdownLinkTitle` to prevent `400 Bad Request` parse errors on titles, channel names, `@username`s, and error strings containing `_`, `*`, `` ` ``, or `[`.

### Changed
- Removed unused `UpdateType.ChannelPost` from `BotBackgroundService` `AllowedUpdates`.
- Unified `set_close:{ownerId}` callback format in `/packs` menu to match `/settings` ownership checks.

### Fixed
- Fixed missing `AnswerCallbackQuery` calls in `StickerPackManagerService` on expired wizard sessions or mismatched pack ownership (preventing stuck loading spinners).
- Fixed missing `ParseMode.Markdown` on whitelist removal confirmation message in `UpdateHandler`.
- Guarded `userId <= 0` in `UserSettingsService` and `UpdateHandler` to prevent creating dummy `UserId = 0` rows for anonymous/channel updates.

---

## [0.4.0] - 2026-11-02

### Added
- **Sticker Pack Channel Statistics Tracking**:
  - SQLite tables (`UserChannels`, `TrackedStickerPacks`, `StickerPackStatsHistory`) and domain models (`StickerPackModels.cs`).
  - Automatic channel admin linking via `MyChatMember` permission checks (`CanPostMessages`, `CanEditMessages`).
  - Interactive 4-step `/addpack` setup wizard (pack selection, creation date, existing/new channel post binding, reminder frequency).
  - Localized `@Stickers` `/packstats` parser (`StickerStatsParser.cs`) supporting English, Ukrainian, and Russian layouts plus manual `/setstats`.
  - Automated channel post formatter and synchronizer (`StickerStatsFormatter.cs`, `StickerPackManagerService.cs`) with metric deltas (`+1 972 📈`).
  - Background `StickerStatsSchedulerService` (`PeriodicTimer`) sending consolidated multi-pack reminders.
  - `/packs` management menu with 10-pack pagination grid (5×2) and per-pack Action Card view (`Refresh Stats`, `Delete from DB`, `Back`).
- **Group Chat Support & Settings Isolation**:
  - Added `/sticker` command (reply or media caption) to convert media in group chats using the caller's individual settings.
  - Restricted `/settings` inline keyboard callbacks strictly to the invoking user (`ownerId`) and replied to the triggering `/settings` command.

### Fixed
- Supported exact Ukrainian localized `@Stickers` stats layouts and prevented forwarded stats messages from triggering the media fallback prompt.

---

## [0.3.0] - 2026-09-30

### Added
- **Time & Loop Video Effects**:
  - Effects submenu in `/settings`: `Crossfade` (5-frame alpha loop), `Boomerang` (2x speedup for 3s / full length for 10s), `Reverse`, and `FreezeFrame` (action + 1s frozen frame).
- **Redesigned Video Compression Engine**:
  - Duration categories (`Up to 3s` / `Up to 10s`), playback speed (`1x` / `1.5x` / `2x`), and 3 modes (`Adaptive`, `Trim`, `Heavy`).
  - Unified `SearchBestFitAsync` log-log interpolation + bracketing engine over a single lossless `ffv1` filtered intermediate and reusable VP9 pass-1 stats.
- **Process & Queue Hardening**:
  - Configurable `ProcessTimeoutSeconds` and `TryKillProcessTree` (`entireProcessTree: true`) on timeout or cancellation.
  - Idle per-user queue detachment and hourly `CleanupIdleQueues()` + periodic `temp/` folder cleanup.
  - **"Reset Settings"** button in `/settings` (preserving UI language).

### Changed
- Upgraded project target framework and SDK to **.NET 10.0** (`Microsoft.Data.Sqlite`, `Microsoft.Extensions.*`, `Telegram.Bot` v22).
- Replaced unmaintained `FFMpegInstaller.Windows.x64` NuGet package with bundled static Windows FFmpeg binaries (`tools/ffmpeg/win-x64/`).
- Refactored `/settings` submenus cleanly, eliminating recursive `fakeQuery` calls.

### Fixed
- Eliminated race condition and token lifecycle issues in `UserMediaQueue`.
- Unified sticker extraction (`FetchAndSendOriginalStickerAsync`) under the shared `_ffmpegSemaphore`.
- Enforced Telegram's exact **20 MB** `getFile` download size guard.
- Clamped rounded corner radius to `min(r, min(W/2, H/2))` to avoid geometry distortion on non-square media.
- Persisted `Effect` selection properly in SQLite.

---

## [0.2.0] - 2026-07-11

### Added
- **SQLite Persistence**: Migrated user settings from JSON to SQLite (`UserSettingsService.cs`) with automatic legacy `usersettings.json` migration, `GlobalStats`, and `UsernameMap` tables.
- **Concurrency & Rate Limiting**: Per-user FIFO `UserMediaQueue` with linked cancellation and dynamic global `MaxConcurrentEncodes` semaphore.
- **Commands**:
  - Public: `/stats`, `/cancel`.
  - Admin: `/status` (`/health`, `/check`), `/white_list` (list, add by ID/@username, inline removal).
- Startup cleanup for `temp/` directory and initial `README.md`.

### Fixed
- Refactored `ffprobe` path lookup and fixed `set_val` callback parsing edge cases.
- Improved adaptive compression loop efficiency.

---

## [0.1.0] - 2026-06-23

### Added
- Initial .NET Worker Service Telegram bot (`TelegramHandlerBot`) converting photos, videos, and GIFs into VP9 `.webm` video stickers under **256 KB** with `yuva420p` alpha transparency.
- Interactive `/settings` inline keyboard with Ukrainian (`UA`) and English (`ENG`) localization.
- Adaptive & heavy compression modes, geometric corner rounding, GIF chroma key background removal (black/white), existing sticker reformatting toggle, and static sticker PNG extraction.
- `OfflineMessageLimitMinutes` filter and sample `appsettings.json` template.

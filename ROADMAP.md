# Roadmap — TelegramHandlerBot

This roadmap outlines planned features, technical improvements, and architectural milestones for **TelegramHandlerBot**.

---

## 🎯 Near-Term (Next Up)

### Static `.webp` Image Polish
- [x] **Premultiplied alpha scaling (`premultiply` / `unpremultiply`)**: Prevent bright/white contour halos when downscaling straight-alpha PNGs whose transparent pixels contain white RGB values (`(255, 255, 255, 0)`).
- [x] **Auto-trim transparent margins & optional 1:1 framing**: Optional setting (or toggle under Static Image Format) to trim excess empty transparent borders and center characters into a uniform `512×512` square canvas so stickers from mixed-aspect packs render at consistent visual size.
- [x] **Send as PNG Document option**: Optional toggle (`Sticker` / `PNG File` / `Both`) to return a lossless RGBA `.png` document (since Telegram auto-converts `.webp` documents into stickers) in addition to or instead of the `.webp` sticker message.

### Code Quality & Automated Testing
- [x] **Extract `TelegramHandlerBot.Core` class library**: Separate `FFmpegService`, `FFmpegBootstrapper`, `StickerStatsParser`, `StickerStatsFormatter`, `Localization`, `UserSettingsService`, `UserMediaQueue`, and domain models from the Telegram host layer.
- [x] **Add `TelegramHandlerBot.Tests` (xUnit)**:
  - Unit tests for `StickerStatsParser` (EN/UA `@Stickers` layouts, `TextLink` entities, manual `/setstats`, channel links, edge cases).
  - Unit tests for `StickerStatsFormatter` and `Localization` (number spacing, diffs, HTML escaping, XML well-formedness across all HTML templates in UA/ENG).
  - SQLite & queue tests for `UserSettingsService` (persistence, `Clone()` isolation, `ResetSettings`, `ON DELETE CASCADE`, channel deactivation) and `UserMediaQueue` (FIFO, limits, whitelist bypass, cancellation).
  - Integration tests for `FFmpegService` verifying output codec, dimensions (`512px`), `pix_fmt`, and strict byte caps (`<= 256 KB` for `.webm`, `<= 512 KB` for `.webp`) using `ffprobe`.
- [x] **Migrate `ParseMode.Markdown` → `ParseMode.Html`**: Replace legacy Markdown formatting with HTML tags (`<b>`, `<i>`, `<code>`, `<a href="...">`) and unified `EscapeHtml(...)` across all messages.
- [x] **Shared FFmpeg auto-bootstrapper & footprint cleanup**: Switched to official `GyanD/codexffmpeg` `full_build-shared` stored once in `tools/ffmpeg/win-x64` (no `ffplay.exe`, no `bin/` duplication), auto-bootstrapped/updated at startup (`FFmpegBootstrapper`) and via `scripts/ensure-ffmpeg.ps1`.

---

## 🚀 Mid-Term

### Sticker Pack Statistics & Channel Manager Enhancements
- [x] **Edit existing pack settings from `/packs` Action Card**: Change reminder frequency (`Daily` / `Monthly` / `Custom hours` / `Manual`), creation date, linked channel post ID, or linked channel without deleting and re-adding the pack.
- [x] **Multi-channel support**: Allow a user to link and manage more than one statistics channel (composite primary key `(UserId, ChannelId)` with safe SQLite rebuild migration, channel selector in `/addpack`, and channel manager view in `/packs`).
- [x] **Stats history & trend reports**: Inline button and `/packhistory` command displaying historical 7-day / 30-day growth deltas, Unicode trend sparklines, and recent snapshots from `StickerPackStatsHistory`.
- [x] **Manual `/setstats` & `/addpack` cancellation via `/cancel`**: `/cancel` aborts active `/addpack`, pack-edit, and 2-step `/setstats <short_name>` sessions cleanly (and reports whether queue, session, or both were cancelled).

### Media Processing Enhancements
- [x] **Upgraded `Adaptive` / `Heavy` VP9 compression engine (video only)**: Smart opaque (`yuv420p`) vs alpha (`yuva420p`) detection, native FPS preservation with automatic step-down fallback (`20` / `15` fps when complex clips exceed 256 KB), `-aq-mode 2 -enable-tpl 1 -arnr`, pure 2-pass VBR (`-cpu-used 1`/`0`), tighter fill windows (`96.5%`/`98.5%`), and `lanczos` + premultiplied alpha scaling.
- [x] **Custom chroma key tolerance & color presets**: Green/Blue screen presets alongside Black/White and 3 tolerance levels (`Low: 0.05`, `Medium: 0.15`, `High: 0.28`).
- [x] **Transparent `.gif` output**: Dedicated video format toggle (`WebM Sticker` and palette-optimized `GIF` via `palettegen`/`paletteuse` with `format=rgba`, adaptive size optimization — no upscaling, `bayer` + `diff_mode=rectangle`, 3-step fallback under 2 MB / 4 MB — delivered as a raw document with `disableContentTypeDetection: true` to preserve transparency instead of Telegram's GIF-to-MP4 conversion; static PNG/JPG/WebP images remain unaffected). *(Animated WebP was dropped after testing because Telegram/Windows treat it as a static 1-frame image.)*
- [x] **Aspect Ratio Center-Crop Presets**: Optional presets (`Original`, `1:1`, desktop `16:9` / `4:3` / `3:2`, mobile `9:16` / `3:4` / `4:5`) that center-crop incoming media (video, GIF, and static images) to the chosen ratio without adding transparent padding.
- [ ] **Sticker pack creation / direct upload helper**: Explore Bot API `createNewStickerSet` / `addStickerToSet` to let users build packs directly inside the bot without switching to `@Stickers`.

### 🛠 Developer Experience & Diagnostics
- [x] **Dev Mode Processing Summary (Debug Diagnostics)**: In `Development` / `DEBUG` builds (or via a `BotSettings.DevProcessingSummary` config toggle), send a compact summary message alongside each processed media/sticker listing input format, output format + size/dimensions, and active settings (e.g. `Input: MP4 | Output: Video Sticker (WebM, 241 KB, 410×512) | Effects: Crossfade | AR: 4:5 | Compression: Adaptive 3s 1x`). Attached directly as a document caption for PNG/GIF, or as a short reply message for stickers.

### 🔍 Image Upscale & Restoration Mode (Separate Mode)
- [x] **Dedicated `/upscale` mode & settings submenu** (isolated from Sticker Mode):
  - Scale options: `1x` (restore / denoise / de-JPEG without resizing) and `2x` (super-resolution).
  - Configurable effects: `Denoise` (`Off` / `Low` / `Medium` / `High`), `Sharpen` (`Off` / `Subtle` / `Strong`), model preset (`Photo` vs `Art / Anime`), and output format (`PNG` / `WebP`).
  - **Engine**: Portable `realesrgan-ncnn-vulkan` (`UpscalerBootstrapper` + `scripts/ensure-upscaler.ps1`) with automatic alpha-safe FFmpeg fallback (`hqdn3d` / `deblock` / `cas` + `lanczos`).
  - **Resource & Telegram guardrails**:
    - Dedicated `SemaphoreSlim` (`MaxConcurrentUpscales = 1`) separate from `_ffmpegSemaphore`.
    - Max input resolution cap (`MaxUpscaleInputDimension = 2048`) and tiled inference (`UpscaleTileSize = 256`).
    - Output sent as uncompressed document (`SendDocument`, `PNG`/`WebP`, with `disableContentTypeDetection: true` and 48 MB PNG→WebP fallback).

### 🌐 Localization & UX
- [x] **Dedicated `/language` command**: Standalone `/language` command sending an inline language picker message (ENG / UA, and any future locales) without navigating through `/settings`.
- [x] **Pluggable JSON-based localization (`strings/*.json` / `locales/*.json`)**: Replace hardcoded `Localization.cs` dictionaries with auto-discovered JSON locale files so contributors can add a new language (e.g., `strings/fr.json`) with zero C# changes. Includes ISO language code persistence in SQLite (`LanguageCode` string with automatic migration from legacy `BotLanguage` enum integers), English key fallback, dynamic language selector UI, and xUnit validation tests for key parity, `{0}` placeholders, and well-formed Telegram HTML.

---

## 🌐 Long-Term / Infrastructure

- [ ] **Cross-platform Docker image (`linux/amd64` & `linux/arm64`)**: Multi-stage Dockerfile bundling `.NET 10` runtime + `ffmpeg`/`ffprobe` with volume-mounted SQLite DB and environment-variable configuration (`Telegram__Token`).
- [ ] **Webhook mode option**: Optional ASP.NET Core minimal-API webhook receiver alongside long polling for lower latency on always-on servers.
- [x] **CI/CD pipeline (GitHub Actions)**: Automated `dotnet build`, `dotnet test` (`.github/workflows/ci.yml`), and `win-x64` release artifact packaging (`.github/workflows/release.yml`) on `develop`/`main` and `v*` tags.

---

## ✅ Completed Milestones

- **v1.0.0 (2026-12-27)**: Stable public release — `TelegramHandlerBot.Core` + 65 xUnit tests, `ParseMode.Html`, shared FFmpeg 9.1 bootstrapper, upgraded VP9 compression engine, transparent `.gif` export, aspect ratio center-crop presets, Dev Mode Processing Summary, portable Real-ESRGAN `/upscale` mode, multi-channel pack stats & `/packhistory` trends, `/language` + pluggable `strings/*.json` localization, bilingual READMEs, embedded bot icon, and GitHub Actions CI/CD.

- **v0.5.0 (2026-12-11)**: Static `.webp` sticker conversion mode (`libwebp`, 512px / 512 KB), SQLite `ForeignKeys=True` + WAL + split locks, `UserSettings.Clone()`, Markdown escaping, callback & channel-removal fixes.
- **v0.4.0 (2026-11-02)**: Sticker pack channel statistics tracking, `@Stickers` EN/UA parser, consolidated reminder scheduler, `/packs` pagination UI, `/sticker` group command, and settings owner isolation.
- **v0.3.0 (2026-09-30)**: `.NET 10.0` upgrade, bundled static FFmpeg, unified `SearchBestFitAsync` compression engine, time/loop effects (`Crossfade`, `Boomerang`, `Reverse`, `FreezeFrame`), process timeouts & zombie tree termination, idle queue cleanup.
- **v0.2.0 (2026-07-11)**: SQLite persistence, per-user FIFO queues, admin `/status` & `/white_list`, `/stats` & `/cancel`.
- **v0.1.0 (2026-06-23)**: Initial `.webm` VP9 video sticker converter with alpha transparency, rounding, chroma key, and UA/ENG localization.

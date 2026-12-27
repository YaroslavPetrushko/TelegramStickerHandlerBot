# Contributing to TelegramHandlerBot

Thank you for your interest in contributing! This guide covers branches, local setup, tests, and adding new translations.

---

## Branching & Pull Requests

- Target the **`develop`** branch for feature, fix, and translation pull requests (`main` holds stable releases).
- Keep PRs focused on a single change or topic.
- Add a concise entry under `## [Unreleased]` in [CHANGELOG.md](CHANGELOG.md) when your change affects user-facing behavior or setup.
- All PRs run through the GitHub Actions CI workflow (`.github/workflows/ci.yml`), which builds the solution and runs the xUnit suite.

---

## Local Setup & Verification

### Prerequisites
- [.NET 10.0 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- **FFmpeg & FFprobe** in `PATH` (Linux/macOS), or auto-downloaded on Windows x64 via `scripts/ensure-ffmpeg.ps1` / bot startup.

### Running Locally
1. Create a local `appsettings.json` following the example in [README.md](README.md). **Never commit real bot tokens or `appsettings.json`.**
2. Restore, build, and test before opening a PR:
   ```bash
   dotnet restore TelegramHandlerBot.sln
   dotnet build TelegramHandlerBot.sln --configuration Release --no-restore
   dotnet test TelegramHandlerBot.sln --configuration Release --no-build
   ```

---

## Adding or Updating a Translation (`strings/*.json`)

The bot automatically discovers every `*.json` file in [`strings/`](strings/) at startup with zero C# changes required.

1. Copy [`strings/en.json`](strings/en.json) to `strings/<iso-code>.json` (for example, `strings/fr.json`).
2. Update the `_meta` object:
   ```json
   "_meta": {
     "code": "fr",
     "name": "French",
     "nativeName": "Français",
     "flag": "🇫🇷",
     "order": 3
   }
   ```
3. Translate the values inside `"strings"`:
   - Keep every composite format placeholder (`{0}`, `{1}`, etc.) intact.
   - Keep Telegram HTML tags balanced (`<b>`, `<code>`, `<a href="...">`) and escape literal `&`, `<`, `>` as `&amp;`, `&lt;`, `&gt;`.
   - Keep slash commands (`/settings`, `/upscale`, `/language`, `/packstats`) in Latin script.
   - Missing keys automatically fall back to English (`en`).
4. Run `dotnet test` — automated tests verify JSON syntax, key parity, placeholder matching, and valid HTML across all locale files.

---

## Reporting Bugs & Feature Ideas

When opening an issue, please include:
- Steps to reproduce and expected vs. actual behavior.
- Input media format, resolution, and duration (for sticker, GIF, or upscale issues).
- Operating system, `.NET` SDK version, and whether Real-ESRGAN Vulkan or the FFmpeg fallback was active.

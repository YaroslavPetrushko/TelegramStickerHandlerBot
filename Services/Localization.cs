namespace TelegramHandlerBot.Services;

public static class Localization
{
    private static readonly Dictionary<string, Dictionary<BotLanguage, string>> _strings = new()
    {
        { "Welcome", new() {
            { BotLanguage.UA, "🎬 *Telegram Media Encoder Bot*\n\nЯ можу допомогти вам створювати відеостікери (`.webm`) з фото, відео або GIF!\n\n👉 *Як користуватись:*\n1. Надішліть мені будь-яке фото, відео або GIF анімацію.\n2. Я завантажу її, оптимізую розмір (до 512px) та заокруглю кути (якщо налаштовано).\n3. Поверну результат як готовий відеостікер!\n\n⚙️ *Налаштування:*\nВикористовуйте команду /settings для зміни мови, обробки довгих відео, заокруглення кутів та інших опцій." },
            { BotLanguage.ENG, "🎬 *Telegram Media Encoder Bot*\n\nI can help you create video stickers (`.webm`) from photos, videos, or GIFs!\n\n👉 *How to use:*\n1. Send me any photo, video, or GIF animation.\n2. I will download it, optimize the dimensions (to 512px), and round corners (if configured).\n3. I'll return the result as a video sticker!\n\n⚙️ *Settings:*\nUse the /settings command to change language, long video behavior, corner rounding, and other options." }
        }},
        { "FallbackPrompt", new() {
            { BotLanguage.UA, "👋 Надішліть мені фото, відео, GIF або стікер, і я реформатую його у відеостікер WebM! Ви також можете змінити налаштування за допомогою /settings." },
            { BotLanguage.ENG, "👋 Send me a photo, video, GIF, or sticker, and I'll reformat it into a WebM video sticker! You can change settings using /settings." }
        }},
        { "AnimatedStickerWarning", new() {
            { BotLanguage.UA, "⚠️ Анімовані стікери (.tgs) не підтримуються. Будь ласка, надішліть відеостікер (.webm) або звичайний стікер (.webp)." },
            { BotLanguage.ENG, "⚠️ Animated stickers (.tgs) are not supported. Please send a video sticker (.webm) or a regular static sticker (.webp)." }
        }},
        { "ReformatDisabledNotice", new() {
            { BotLanguage.UA, "⚠️ Реформатування стікерів вимкнено у ваших налаштуваннях (/settings)." },
            { BotLanguage.ENG, "⚠️ Sticker reformatting is disabled in your settings (/settings)." }
        }},
        { "Processing", new() {
            { BotLanguage.UA, "⏳ Завантаження та обробка медіа... Зачекайте хвилинку." },
            { BotLanguage.ENG, "⏳ Downloading and processing media... Please wait a moment." }
        }},
        { "QueueFull", new() {
            { BotLanguage.UA, "⚠️ Ви вже надіслали медіа на обробку. Будь ласка, зачекайте завершення поточної черги." },
            { BotLanguage.ENG, "⚠️ You already have media processing. Please wait for the current queue to finish." }
        }},
        { "ErrorFileTooLarge", new() {
            { BotLanguage.UA, "⚠️ Файл занадто великий. Максимальний дозволений розмір файлу — 25 МБ." },
            { BotLanguage.ENG, "⚠️ File is too large. The maximum allowed file size is 25 MB." }
        }},
        { "ErrorDownloadPath", new() {
            { BotLanguage.UA, "Не вдалося отримати шлях до файлу від Telegram." },
            { BotLanguage.ENG, "Failed to get file path from Telegram." }
        }},
        { "ErrorProcessing", new() {
            { BotLanguage.UA, "❌ Виникла помилка під час обробки медіа:\n{0}" },
            { BotLanguage.ENG, "❌ An error occurred while processing media:\n{0}" }
        }},
        { "SettingsTitle", new() {
            { BotLanguage.UA, "⚙️ *Налаштування створення стікерів*\n\n• *Мова (Language):* {0}\n• *Довге відео:* {1}\n• *Заокруглення кутів:* {2}\n• *Реформатування стікерів:* {3}\n• *Видалення фону:* {4}\n\nВиберіть опцію нижче для зміни:" },
            { BotLanguage.ENG, "⚙️ *Sticker Creation Settings*\n\n• *Language:* {0}\n• *Long video:* {1}\n• *Corner rounding:* {2}\n• *Sticker reformatting:* {3}\n• *Background removal:* {4}\n\nSelect an option below to change:" }
        }},
        // Options strings
        { "LangUA", new() { { BotLanguage.UA, "Українська 🇺🇦" }, { BotLanguage.ENG, "Ukrainian 🇺🇦" } }},
        { "LangENG", new() { { BotLanguage.UA, "Англійська 🇬🇧" }, { BotLanguage.ENG, "English 🇬🇧" } }},
        { "LongVideoTrim", new() { { BotLanguage.UA, "Обрізати до 3с" }, { BotLanguage.ENG, "Trim to 3s" } }},
        { "LongVideoCompress10s", new() { { BotLanguage.UA, "10s стікер (прискорити+обрізати)" }, { BotLanguage.ENG, "10s sticker (speedup+trim)" } }},
        { "LongVideoCompressAdaptive", new() { { BotLanguage.UA, "Адаптивно (якість >= 150 Kbps)" }, { BotLanguage.ENG, "Adaptive (quality >= 150 Kbps)" } }},
        { "LongVideoCompressHeavy", new() { { BotLanguage.UA, "Сильне стиснення (до 30с, min 50 Kbps)" }, { BotLanguage.ENG, "Heavy compress (up to 30s, min 50 Kbps)" } }},
        { "CornersNone", new() { { BotLanguage.UA, "Ні (гострі кути)" }, { BotLanguage.ENG, "None (sharp corners)" } }},
        { "CornersSmall", new() { { BotLanguage.UA, "Мале (20px)" }, { BotLanguage.ENG, "Small (20px)" } }},
        { "CornersMedium", new() { { BotLanguage.UA, "Середнє (40px)" }, { BotLanguage.ENG, "Medium (40px)" } }},
        { "CornersLarge", new() { { BotLanguage.UA, "Велике (80px)" }, { BotLanguage.ENG, "Large (80px)" } }},
        { "CornersCircle", new() { { BotLanguage.UA, "Кругле (Еліпс)" }, { BotLanguage.ENG, "Circle (Ellipse)" } }},
        { "ReformatEnabled", new() { { BotLanguage.UA, "Увімкнено" }, { BotLanguage.ENG, "Enabled" } }},
        { "ReformatDisabled", new() { { BotLanguage.UA, "Вимкнено" }, { BotLanguage.ENG, "Disabled" } }},
        // Buttons
        { "BtnLongVideo", new() { { BotLanguage.UA, "⏱️ Довге відео" }, { BotLanguage.ENG, "⏱️ Long video" } }},
        { "BtnCorners", new() { { BotLanguage.UA, "📐 Заокруглення" }, { BotLanguage.ENG, "📐 Rounding" } }},
        { "BtnReformat", new() { { BotLanguage.UA, "🩹 Реформатування" }, { BotLanguage.ENG, "🩹 Reformatting" } }},
        { "BtnLanguage", new() { { BotLanguage.UA, "🌐 Мова / Language" }, { BotLanguage.ENG, "🌐 Language / Мова" } }},
        { "BtnResetDefaults", new() { { BotLanguage.UA, "🔄 Скинути налаштування" }, { BotLanguage.ENG, "🔄 Reset Settings" } }},
        { "ResetSuccessAlert", new() { { BotLanguage.UA, "✅ Налаштування скинуто до стандартних!" }, { BotLanguage.ENG, "✅ Settings have been reset to defaults!" } }},
        { "BtnClose", new() { { BotLanguage.UA, "❌ Закрити" }, { BotLanguage.ENG, "❌ Close" } }},
        { "BtnBack", new() { { BotLanguage.UA, "🔙 Назад" }, { BotLanguage.ENG, "🔙 Back" } }},
        // Submenu: Long video
        { "SubLongVideoTitle", new() {
            { BotLanguage.UA, "⏱️ *Дія для довгих відео (> 3с)*\n\nВиберіть режим стиснення для довгих відео:\n\n• *Обрізати:* обрізає відео до перших 3 секунд.\n• *10s стікер:* прискорює та обрізає відео, щоб вмістити його в 10 секунд.\n• *Адаптивно:* обрізає кінець відео рівно настільки, щоб якість була не менше 150 Kbps.\n• *Сильне стиснення:* стискає відео будь-якої довжини (до 30с) навіть за падіння бітрейту до 50 Kbps." },
            { BotLanguage.ENG, "⏱️ *Action for long videos (> 3s)*\n\nSelect compression mode for long videos:\n\n• *Trim:* trims the video to the first 3 seconds.\n• *10s sticker:* speeds up and trims video to fit exactly within 10 seconds.\n• *Adaptive:* trims frames off the end just enough to maintain quality of at least 150 Kbps.\n• *Heavy:* compresses full duration (up to 30s) down to 50 Kbps." }
        }},
        { "BtnOptTrim", new() { { BotLanguage.UA, "✂️ Обрізати до 3с" }, { BotLanguage.ENG, "✂️ Trim to 3s" } }},
        { "BtnOptCompress10s", new() { { BotLanguage.UA, "⚡ 10s стікер" }, { BotLanguage.ENG, "⚡ 10s sticker" } }},
        { "BtnOptCompressAdaptive", new() { { BotLanguage.UA, "🧠 Адаптивно" }, { BotLanguage.ENG, "🧠 Adaptive" } }},
        { "BtnOptCompressHeavy", new() { { BotLanguage.UA, "📦 Сильне стиснення" }, { BotLanguage.ENG, "📦 Heavy compress" } }},
        // Submenu: Corners
        { "SubCornersTitle", new() {
            { BotLanguage.UA, "📐 *Заокруглення кутів відеостікера*\n\nВиберіть бажаний радіус заокруглення кутів для стікера:" },
            { BotLanguage.ENG, "📐 *Sticker Corner Rounding*\n\nSelect the desired corner rounding radius for the sticker:" }
        }},
        { "BtnOptNone", new() { { BotLanguage.UA, "⬜ Ні" }, { BotLanguage.ENG, "⬜ None" } }},
        { "BtnOptSmall", new() { { BotLanguage.UA, "▪️ Мале" }, { BotLanguage.ENG, "▪️ Small" } }},
        { "BtnOptMedium", new() { { BotLanguage.UA, "◽ Середнє" }, { BotLanguage.ENG, "◽ Medium" } }},
        { "BtnOptLarge", new() { { BotLanguage.UA, "◻️ Велике" }, { BotLanguage.ENG, "◻️ Large" } }},
        { "BtnOptCircle", new() { { BotLanguage.UA, "⚫ Коло (Еліпс)" }, { BotLanguage.ENG, "⚫ Circle (Ellipse)" } }},
        // Submenu: Reformat
        { "SubReformatTitle", new() {
            { BotLanguage.UA, "🩹 *Реформатування стікерів (ON/OFF)*\n\nВиберіть чи має бот обробляти та конвертувати надіслані йому готові стікери (WebP/WebM) за вашими поточними налаштуваннями:" },
            { BotLanguage.ENG, "🩹 *Sticker Reformatting (ON/OFF)*\n\nSelect whether the bot should process and convert stickers (WebP/WebM) sent to it according to your current settings:" }
        }},
        { "BtnOptEnabled", new() { { BotLanguage.UA, "🟢 Увімкнено" }, { BotLanguage.ENG, "🟢 Enabled" } }},
        { "BtnOptDisabled", new() { { BotLanguage.UA, "🔴 Вимкнено" }, { BotLanguage.ENG, "🔴 Disabled" } }},
        // Submenu: Language
        { "SubLangTitle", new() {
            { BotLanguage.UA, "🌐 *Вибір мови бота / Language selection*\n\nВиберіть мову спілкування з ботом:" },
            { BotLanguage.ENG, "🌐 *Choose Bot Language / Вибір мови*\n\nSelect the communication language for the bot:" }
        }},
        // Background removal
        { "BtnRemoveBg", new() { { BotLanguage.UA, "🧼 Видалення фону" }, { BotLanguage.ENG, "🧼 Remove Background" } }},
        { "SubRemoveBgTitle", new() {
            { BotLanguage.UA, "🧼 *Видалення фону (хромакей)*\n\nКоли Telegram конвертує анімації (GIF) з прозорістю, вони втрачають прозорість і отримають чорний або білий фон.\nВиберіть колір фону, який бот має видалити (зробити прозорим) при створенні стікера:" },
            { BotLanguage.ENG, "🧼 *Background Removal (Chroma Key)*\n\nWhen Telegram converts transparent GIFs, they lose transparency and get a black or white background.\nSelect which background color the bot should remove (make transparent) when creating the sticker:" }
        }},
        { "BtnBgNone", new() { { BotLanguage.UA, "⚪ Ні (зберегти)" }, { BotLanguage.ENG, "⚪ None (keep)" } }},
        { "BtnBgBlack", new() { { BotLanguage.UA, "⚫ Чорний фон" }, { BotLanguage.ENG, "⚫ Black background" } }},
        { "BtnBgWhite", new() { { BotLanguage.UA, "⚪ Білий фон" }, { BotLanguage.ENG, "⚪ White background" } }},
        { "BgNone", new() { { BotLanguage.UA, "Ні" }, { BotLanguage.ENG, "None" } }},
        { "BgBlack", new() { { BotLanguage.UA, "Чорний" }, { BotLanguage.ENG, "Black" } }},
        { "BgWhite", new() { { BotLanguage.UA, "Білий" }, { BotLanguage.ENG, "White" } }}
    };

    public static string Get(string key, BotLanguage lang)
    {
        if (_strings.TryGetValue(key, out var dict) && dict.TryGetValue(lang, out var value))
        {
            return value;
        }
        return $"[{key}]";
    }

    public static string Format(string key, BotLanguage lang, params object[] args)
    {
        var raw = Get(key, lang);
        try
        {
            return string.Format(raw, args);
        }
        catch
        {
            return raw;
        }
    }
}

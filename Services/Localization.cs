namespace TelegramHandlerBot.Services;

public static class Localization
{
    private static readonly Dictionary<string, Dictionary<BotLanguage, string>> _strings = new()
    {
        { "Welcome", new() {
            { BotLanguage.UA, "🎬 *Telegram Media Encoder & Stickerpack Stats Bot*\n\nЯ можу допомогти вам створювати відеостікери (`.webm`) з фото, відео або GIF, а також автоматично вести та оновлювати статистику ваших стікерпаків у каналі!\n\n👉 *Як користуватися стікерами:*\n1. В особистих повідомленнях: надішліть будь-яке фото, відео або GIF.\n2. У групах: надішліть команду /sticker у відповідь на медіа!\n\n📊 *Статистика стікерпаків у каналі:*\n1. Додайте бота в адміністратори каналу статистики.\n2. Налаштуйте пак через /addpack або /packs.\n3. Пересилайте боту звіти від @Stickers — бот автоматично оновить пост у каналі!\n\n⚙️ *Налаштування:*\nВикористовуйте команду /settings для налаштувань відео, або /packs для стікерпаків." },
            { BotLanguage.ENG, "🎬 *Telegram Media Encoder & Stickerpack Stats Bot*\n\nI can help you create video stickers (`.webm`) from photos, videos, or GIFs, and automatically track and update sticker pack statistics in your channel!\n\n👉 *How to create stickers:*\n1. In private chat: send any photo, video, or GIF.\n2. In groups: send the /sticker command as a reply to any media!\n\n📊 *Sticker Pack Channel Statistics:*\n1. Add the bot as an administrator to your stats channel.\n2. Configure your pack via /addpack or /packs.\n3. Forward reports from @Stickers — the bot will update your channel post automatically!\n\n⚙️ *Settings:*\nUse /settings for video options, or /packs for sticker pack management." }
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
        { "StickerReplyPrompt", new() {
            { BotLanguage.UA, "ℹ️ Надішліть команду `/sticker` у відповідь на повідомлення з медіа (фото, відео, GIF або стікер), щоб створити відеостікер з вашими налаштуваннями." },
            { BotLanguage.ENG, "ℹ️ Send the `/sticker` command as a reply to a media message (photo, video, GIF, or sticker) to create a video sticker using your settings." }
        }},
        { "StickerNoMediaInReply", new() {
            { BotLanguage.UA, "❌ У повідомленні, на яке ви відповіли, немає підтримуваного медіа (фото, відео, GIF, документ або стікер)." },
            { BotLanguage.ENG, "❌ The replied message does not contain supported media (photo, video, GIF, document, or sticker)." }
        }},
        { "ErrorFileTooLarge", new() {
            { BotLanguage.UA, "⚠️ Файл занадто великий. Максимальний дозволений розмір файлу — 20 МБ." },
            { BotLanguage.ENG, "⚠️ File is too large. The maximum allowed file size is 20 MB." }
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
            { BotLanguage.UA, "⚙️ *Налаштування створення стікерів*\n\n• *Мова (Language):* {0}\n• *Стиснення:* {1}\n• *Заокруглення кутів:* {2}\n• *Реформатування стікерів:* {3}\n• *Видалення фону:* {4}\n• *Ефекти:* {5}\n• *Формат зображень:* {6}\n\nВиберіть опцію нижче для зміни:" },
            { BotLanguage.ENG, "⚙️ *Sticker Creation Settings*\n\n• *Language:* {0}\n• *Compression:* {1}\n• *Corner rounding:* {2}\n• *Sticker reformatting:* {3}\n• *Background removal:* {4}\n• *Effects:* {5}\n• *Static image format:* {6}\n\nSelect an option below to change:" }
        }},
        // Options strings
        { "LangUA", new() { { BotLanguage.UA, "Українська 🇺🇦" }, { BotLanguage.ENG, "Ukrainian 🇺🇦" } } },
        { "LangENG", new() { { BotLanguage.UA, "Англійська 🇬🇧" }, { BotLanguage.ENG, "English 🇬🇧" } } },
        { "CornersNone", new() { { BotLanguage.UA, "Ні (гострі кути)" }, { BotLanguage.ENG, "None (sharp corners)" } } },
        { "CornersSmall", new() { { BotLanguage.UA, "Мале (20px)" }, { BotLanguage.ENG, "Small (20px)" } } },
        { "CornersMedium", new() { { BotLanguage.UA, "Середнє (40px)" }, { BotLanguage.ENG, "Medium (40px)" } } },
        { "CornersLarge", new() { { BotLanguage.UA, "Велике (80px)" }, { BotLanguage.ENG, "Large (80px)" } } },
        { "CornersCircle", new() { { BotLanguage.UA, "Коло (Еліпс)" }, { BotLanguage.ENG, "Circle (Ellipse)" } } },
        { "ReformatEnabled", new() { { BotLanguage.UA, "Увімкнено" }, { BotLanguage.ENG, "Enabled" } } },
        { "ReformatDisabled", new() { { BotLanguage.UA, "Вимкнено" }, { BotLanguage.ENG, "Disabled" } } },
        { "StaticFormatWebM", new() { { BotLanguage.UA, "WebM (відео)" }, { BotLanguage.ENG, "WebM (video)" } } },
        { "StaticFormatWebP", new() { { BotLanguage.UA, "WebP (статичний)" }, { BotLanguage.ENG, "WebP (static)" } } },
        
        // Buttons
        { "BtnCompression", new() { { BotLanguage.UA, "🎬 Стиснення" }, { BotLanguage.ENG, "🎬 Compression" } } },
        { "BtnCorners", new() { { BotLanguage.UA, "📐 Заокруглення" }, { BotLanguage.ENG, "📐 Rounding" } } },
        { "BtnEffects", new() { { BotLanguage.UA, "✨ Ефекти" }, { BotLanguage.ENG, "✨ Effects" } } },
        { "BtnReformat", new() { { BotLanguage.UA, "🩹 Реформатування" }, { BotLanguage.ENG, "🩹 Reformatting" } } },
        { "BtnLanguage", new() { { BotLanguage.UA, "🌐 Мова / Language" }, { BotLanguage.ENG, "🌐 Language / Мова" } } },
        { "BtnStaticFormat", new() { { BotLanguage.UA, "🖼 Формат зображень (WebM/WebP)" }, { BotLanguage.ENG, "🖼 Image Format (WebM/WebP)" } } },
        { "BtnPacksChannel", new() { { BotLanguage.UA, "📊 Канал та стікерпаки" }, { BotLanguage.ENG, "📊 Channel & Packs" } } },
        { "BtnResetDefaults", new() { { BotLanguage.UA, "🔄 Скинути налаштування" }, { BotLanguage.ENG, "🔄 Reset Settings" } } },
        { "ResetSuccessAlert", new() { { BotLanguage.UA, "✅ Налаштування скинуто до стандартних!" }, { BotLanguage.ENG, "✅ Settings have been reset to defaults!" } } },
        { "NotYourSettings", new() { { BotLanguage.UA, "Це не ваші налаштування. Викличте команду /settings" }, { BotLanguage.ENG, "These are not your settings. Use the /settings command" } } },
        { "BtnClose", new() { { BotLanguage.UA, "❌ Закрити" }, { BotLanguage.ENG, "❌ Close" } } },
        { "BtnBack", new() { { BotLanguage.UA, "🔙 Назад" }, { BotLanguage.ENG, "🔙 Back" } } },

        // Submenu: Compression
        { "SubCompressionTitle", new() {
            { BotLanguage.UA, "🎬 *Налаштування стиснення відео*\n\nВиберіть категорію тривалості, режим та швидкість для створення відеостікера:\n\n• *До 3 секунд / До 10 секунд:* максимальна тривалість відео.\n• *Адаптивний (Adaptive):* баланс якості та ліміту 256 КБ (підбір від високої якості до прийнятної).\n• *Обрізання (Trim):* збереження вихідної якості та обрізання до вибраного ліміту.\n• *Сильне стиснення (Heavy):* гарантоване вміщення у 256 КБ з максимізацією якості.\n• *Швидкість:* прискорення відео перед стисненням.\n\n📌 *Встановлено:* {0}" },
            { BotLanguage.ENG, "🎬 *Video Compression Settings*\n\nChoose duration category, compression mode, and speed for creating video stickers:\n\n• *Up to 3s / Up to 10s:* maximum video duration.\n• *Adaptive:* balances quality and 256 KB limit (steps from high quality down to acceptable).\n• *Trim:* preserves original quality and trims to chosen duration limit.\n• *Heavy compress:* ensures file fits in 256 KB while maximizing quality.\n• *Speed:* speeds up video before compression.\n\n📌 *Configured:* {0}" }
        }},
        { "BtnCmpUpTo3s", new() { { BotLanguage.UA, "⏱ До 3 секунд" }, { BotLanguage.ENG, "⏱ Up to 3s" } } },
        { "BtnCmpUpTo10s", new() { { BotLanguage.UA, "⏱ До 10 секунд" }, { BotLanguage.ENG, "⏱ Up to 10s" } } },
        { "BtnCmpModeAdaptive", new() { { BotLanguage.UA, "🧠 Адаптивний" }, { BotLanguage.ENG, "🧠 Adaptive" } } },
        { "BtnCmpModeTrim", new() { { BotLanguage.UA, "✂️ Обрізання" }, { BotLanguage.ENG, "✂️ Trim" } } },
        { "BtnCmpModeHeavy", new() { { BotLanguage.UA, "📦 Сильне стиснення" }, { BotLanguage.ENG, "📦 Heavy compress" } } },

        // Submenu: Corners
        { "SubCornersTitle", new() {
            { BotLanguage.UA, "📐 *Заокруглення кутів відеостікера*\n\nВиберіть бажаний радіус заокруглення кутів для стікера:" },
            { BotLanguage.ENG, "📐 *Sticker Corner Rounding*\n\nSelect the desired corner rounding radius for the sticker:" }
        }},
        { "BtnOptNone", new() { { BotLanguage.UA, "⬜ Ні" }, { BotLanguage.ENG, "⬜ None" } } },
        { "BtnOptSmall", new() { { BotLanguage.UA, "▪️ Мале" }, { BotLanguage.ENG, "▪️ Small" } } },
        { "BtnOptMedium", new() { { BotLanguage.UA, "◽ Середнє" }, { BotLanguage.ENG, "◽ Medium" } } },
        { "BtnOptLarge", new() { { BotLanguage.UA, "◻️ Велике" }, { BotLanguage.ENG, "◻️ Large" } } },
        { "BtnOptCircle", new() { { BotLanguage.UA, "⚫ Коло (Еліпс)" }, { BotLanguage.ENG, "⚫ Circle (Ellipse)" } } },

        // Submenu: Effects
        { "SubEffectsTitle", new() {
            { BotLanguage.UA, "✨ *Ефекти часу та циклу (Time & Loop)*\n\nВиберіть ефект для відеостікера:\n\n• *Вимкнено:* стандартне відтворення.\n• *Плавне зациклення (Crossfade):* плавний перехід (5 кадрів) між кінцем і початком через альфа-канал.\n• *Бумеранг (Boomerang):* відтворення вперед і назад (обрізка на половину ліміту для збереження повної тривалості).\n• *Реверс (Reverse):* зворотне відтворення відео.\n• *Стоп-кадр (Freeze Frame):* 2 секунди руху + 1 секунда завмирання фінального кадру." },
            { BotLanguage.ENG, "✨ *Time & Loop Effects*\n\nSelect an effect for the video sticker:\n\n• *Disabled:* normal playback.\n• *Crossfade:* smooth 5-frame transition between the end and start using alpha channel.\n• *Boomerang:* plays forward then reverse (trimmed to half duration limit to fit standard loop).\n• *Reverse:* plays the video backwards.\n• *Freeze Frame:* 2 seconds of movement + 1 second frozen final frame." }
        }},
        { "EffNone", new() { { BotLanguage.UA, "Вимкнено" }, { BotLanguage.ENG, "Disabled" } } },
        { "EffCrossfade", new() { { BotLanguage.UA, "Плавне зациклення" }, { BotLanguage.ENG, "Crossfade" } } },
        { "EffBoomerang", new() { { BotLanguage.UA, "Бумеранг" }, { BotLanguage.ENG, "Boomerang" } } },
        { "EffReverse", new() { { BotLanguage.UA, "Реверс" }, { BotLanguage.ENG, "Reverse" } } },
        { "EffFreezeFrame", new() { { BotLanguage.UA, "Стоп-кадр" }, { BotLanguage.ENG, "Freeze Frame" } } },
        { "BtnEffNone", new() { { BotLanguage.UA, "❌ Вимкнено" }, { BotLanguage.ENG, "❌ Disabled" } } },
        { "BtnEffCrossfade", new() { { BotLanguage.UA, "🔁 Плавне зациклення" }, { BotLanguage.ENG, "🔁 Crossfade Loop" } } },
        { "BtnEffBoomerang", new() { { BotLanguage.UA, "🪃 Бумеранг" }, { BotLanguage.ENG, "🪃 Boomerang" } } },
        { "BtnEffReverse", new() { { BotLanguage.UA, "◀️ Реверс" }, { BotLanguage.ENG, "◀️ Reverse" } } },
        { "BtnEffFreezeFrame", new() { { BotLanguage.UA, "⏸ Стоп-кадр" }, { BotLanguage.ENG, "⏸ Freeze Frame" } } },

        // Submenu: Reformat
        { "SubReformatTitle", new() {
            { BotLanguage.UA, "🩹 *Реформатування стікерів (ON/OFF)*\n\nВиберіть чи має бот обробляти та конвертувати надіслані йому готові стікери (WebP/WebM) за вашими поточними налаштуваннями:" },
            { BotLanguage.ENG, "🩹 *Sticker Reformatting (ON/OFF)*\n\nSelect whether the bot should process and convert stickers (WebP/WebM) sent to it according to your current settings:" }
        }},
        { "BtnOptEnabled", new() { { BotLanguage.UA, "🟢 Увімкнено" }, { BotLanguage.ENG, "🟢 Enabled" } } },
        { "BtnOptDisabled", new() { { BotLanguage.UA, "🔴 Вимкнено" }, { BotLanguage.ENG, "🔴 Disabled" } } },

        // Submenu: Static Image Format
        { "SubStaticFormatTitle", new() {
            { BotLanguage.UA, "🖼 *Формат для статичних зображень (PNG / JPG / WebP)*\n\nОберіть формат та параметри обробки для фото і картинок:\n\n• *WebM (відео):* 3-секундний відеостікер (`.webm`, до 256 КБ).\n• *WebP (статичний):* статичний стікер (`.webp`, 512px, до 512 КБ) зі збереженням прозорості, анти-ореолом, заокругленням та хромакеєм.\n• *Автообрізка полів:* видаляє зайві прозорі краї.\n• *Квадрат 1:1 (512×512):* центрує результат на прозорому квадратному полотні.\n• *Надсилання:* стікером (`.webp`), файлом (`.png` з прозорістю) або обома." },
            { BotLanguage.ENG, "🖼 *Static Image Format (PNG / JPG / WebP)*\n\nChoose output format and polish options for photos and static images:\n\n• *WebM (video):* 3-second video sticker (`.webm`, up to 256 KB).\n• *WebP (static):* static sticker (`.webp`, 512px, up to 512 KB) with transparency, anti-halo scaling, corner rounding, and chroma key.\n• *Auto-trim margins:* crops excess empty transparent borders.\n• *Square 1:1 (512×512):* centers output on a transparent square canvas.\n• *Delivery:* as Sticker (`.webp`), transparent PNG file, or Both." }
        }},
        { "BtnStaticWebM", new() { { BotLanguage.UA, "🎬 WebM (відео)" }, { BotLanguage.ENG, "🎬 WebM (video)" } } },
        { "BtnStaticWebP", new() { { BotLanguage.UA, "🖼 WebP (статичний)" }, { BotLanguage.ENG, "🖼 WebP (static)" } } },
        { "BtnStaticAutoTrimOn", new() { { BotLanguage.UA, "✂️ Автообрізка полів: Увімк ✅" }, { BotLanguage.ENG, "✂️ Auto-trim margins: ON ✅" } } },
        { "BtnStaticAutoTrimOff", new() { { BotLanguage.UA, "✂️ Автообрізка полів: Вимк" }, { BotLanguage.ENG, "✂️ Auto-trim margins: OFF" } } },
        { "BtnStaticSquareOn", new() { { BotLanguage.UA, "⬛ Квадрат 1:1 (512×512): Увімк ✅" }, { BotLanguage.ENG, "⬛ Square 1:1 (512×512): ON ✅" } } },
        { "BtnStaticSquareOff", new() { { BotLanguage.UA, "⬛ Квадрат 1:1 (512×512): Вимк" }, { BotLanguage.ENG, "⬛ Square 1:1 (512×512): OFF" } } },
        { "BtnWebpDelSticker", new() { { BotLanguage.UA, "🩹 Стікер" }, { BotLanguage.ENG, "🩹 Sticker" } } },
        { "BtnWebpDelDoc", new() { { BotLanguage.UA, "📄 PNG файл" }, { BotLanguage.ENG, "📄 PNG File" } } },
        { "BtnWebpDelBoth", new() { { BotLanguage.UA, "📦 Обидва" }, { BotLanguage.ENG, "📦 Both" } } },
        { "StaticTagDoc", new() { { BotLanguage.UA, "PNG" }, { BotLanguage.ENG, "PNG" } } },
        { "StaticTagBoth", new() { { BotLanguage.UA, "Стікер+PNG" }, { BotLanguage.ENG, "Sticker+PNG" } } },

        // Submenu: Language
        { "SubLangTitle", new() {
            { BotLanguage.UA, "🌐 *Вибір мови бота / Language selection*\n\nВиберіть мову спілкування з ботом:" },
            { BotLanguage.ENG, "🌐 *Choose Bot Language / Вибір мови*\n\nSelect the communication language for the bot:" }
        }},

        // Background removal
        { "BtnRemoveBg", new() { { BotLanguage.UA, "🧼 Видалення фону" }, { BotLanguage.ENG, "🧼 Remove Background" } } },
        { "SubRemoveBgTitle", new() {
            { BotLanguage.UA, "🧼 *Видалення фону (хромакей)*\n\nКоли Telegram конвертує анімації (GIF) з прозорістю, вони втрачають прозорість і отримають чорний або білий фон.\nВиберіть колір фону, який бот має видалити (зробити прозорим) при створенні стікера:" },
            { BotLanguage.ENG, "🧼 *Background Removal (Chroma Key)*\n\nWhen Telegram converts transparent GIFs, they lose transparency and get a black or white background.\nSelect which background color the bot should remove (make transparent) when creating the sticker:" }
        }},
        { "BtnBgNone", new() { { BotLanguage.UA, "⚪ Ні (зберегти)" }, { BotLanguage.ENG, "⚪ None (keep)" } } },
        { "BtnBgBlack", new() { { BotLanguage.UA, "⚫ Чорний фон" }, { BotLanguage.ENG, "⚫ Black background" } } },
        { "BtnBgWhite", new() { { BotLanguage.UA, "⚪ Білий фон" }, { BotLanguage.ENG, "⚪ White background" } } },
        { "BgNone", new() { { BotLanguage.UA, "Ні" }, { BotLanguage.ENG, "None" } } },
        { "BgBlack", new() { { BotLanguage.UA, "Чорний" }, { BotLanguage.ENG, "Black" } } },
        { "BgWhite", new() { { BotLanguage.UA, "Білий" }, { BotLanguage.ENG, "White" } } }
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
        var template = Get(key, lang);
        try
        {
            return string.Format(template, args);
        }
        catch
        {
            return template;
        }
    }
}

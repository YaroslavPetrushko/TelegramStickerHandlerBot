using System.Collections.Frozen;

namespace TelegramHandlerBot.Services;

public static class Localization
{
    public static IReadOnlyList<string> HtmlTemplateKeys { get; } =
    [
        "Welcome",
        "StickerReplyPrompt",
        "StickerNoMediaInReply",
        "SettingsTitle",
        "SubCompressionTitle",
        "SubCornersTitle",
        "SubEffectsTitle",
        "SubReformatTitle",
        "SubStaticFormatTitle",
        "SubVideoFormatTitle",
        "SubAspectRatioTitle",
        "SubLangTitle",
        "SubRemoveBgTitle",
        "UpscaleMenuTitle",
        "UpscaleReplyPrompt"
    ];

    private static readonly FrozenDictionary<string, FrozenDictionary<BotLanguage, string>> _strings =
        new Dictionary<string, Dictionary<BotLanguage, string>>
        {
        { "Welcome", new() {
            { BotLanguage.UA, "🎬 <b>Telegram Media Encoder &amp; Stickerpack Stats Bot</b>\n\nЯ можу допомогти вам створювати відеостікери (<code>.webm</code>) з фото, відео або GIF, покращувати зображення через AI Upscale, а також автоматично вести статистику ваших стікерпаків у каналі!\n\n👉 <b>Як користуватися стікерами:</b>\n1. В особистих повідомленнях: надішліть будь-яке фото, відео або GIF.\n2. У групах: надішліть команду /sticker у відповідь на медіа!\n\n🔍 <b>Режим Upscale (1x/2x):</b>\nНадішліть /upscale, щоб увімкнути окремий режим покращення й масштабування зображень.\n\n📊 <b>Статистика стікерпаків у каналі:</b>\n1. Додайте бота в адміністратори каналу статистики.\n2. Налаштуйте пак через /addpack або /packs.\n3. Пересилайте боту звіти від @Stickers — бот автоматично оновить пост у каналі!\n\n⚙️ <b>Налаштування:</b>\nВикористовуйте команду /settings для налаштувань відео, /upscale для апскейлінгу, або /packs для стікерпаків." },
            { BotLanguage.ENG, "🎬 <b>Telegram Media Encoder &amp; Stickerpack Stats Bot</b>\n\nI can help you create video stickers (<code>.webm</code>) from photos, videos, or GIFs, restore &amp; upscale images via AI Upscale, and automatically track sticker pack statistics in your channel!\n\n👉 <b>How to create stickers:</b>\n1. In private chat: send any photo, video, or GIF.\n2. In groups: send the /sticker command as a reply to any media!\n\n🔍 <b>Upscale Mode (1x/2x):</b>\nSend /upscale to open the dedicated image restoration and upscaling mode.\n\n📊 <b>Sticker Pack Channel Statistics:</b>\n1. Add the bot as an administrator to your stats channel.\n2. Configure your pack via /addpack or /packs.\n3. Forward reports from @Stickers — the bot will update your channel post automatically!\n\n⚙️ <b>Settings:</b>\nUse /settings for video options, /upscale for upscaling, or /packs for sticker pack management." }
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
            { BotLanguage.UA, "ℹ️ Надішліть команду <code>/sticker</code> у відповідь на повідомлення з медіа (фото, відео, GIF або стікер), щоб створити відеостікер з вашими налаштуваннями." },
            { BotLanguage.ENG, "ℹ️ Send the <code>/sticker</code> command as a reply to a media message (photo, video, GIF, or sticker) to create a video sticker using your settings." }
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
            { BotLanguage.UA, "⚙️ <b>Налаштування створення стікерів</b>\n\n• <b>Мова (Language):</b> {0}\n• <b>Стиснення:</b> {1}\n• <b>Заокруглення кутів:</b> {2}\n• <b>Реформатування стікерів:</b> {3}\n• <b>Видалення фону:</b> {4}\n• <b>Ефекти:</b> {5}\n• <b>Формат зображень:</b> {6}\n• <b>Співвідношення сторін:</b> {7}\n\nВиберіть опцію нижче для зміни:" },
            { BotLanguage.ENG, "⚙️ <b>Sticker Creation Settings</b>\n\n• <b>Language:</b> {0}\n• <b>Compression:</b> {1}\n• <b>Corner rounding:</b> {2}\n• <b>Sticker reformatting:</b> {3}\n• <b>Background removal:</b> {4}\n• <b>Effects:</b> {5}\n• <b>Static image format:</b> {6}\n• <b>Aspect ratio:</b> {7}\n\nSelect an option below to change:" }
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
        { "BtnVideoFormat", new() { { BotLanguage.UA, "🎞 Формат відео" }, { BotLanguage.ENG, "🎞 Video Format" } } },
        { "BtnStaticFormat", new() { { BotLanguage.UA, "🖼 Формат фото" }, { BotLanguage.ENG, "🖼 Photo Format" } } },
        { "BtnAspectRatio", new() { { BotLanguage.UA, "✂️ Співвідношення сторін" }, { BotLanguage.ENG, "✂️ Aspect Ratio (Crop)" } } },
        { "BtnPacksChannel", new() { { BotLanguage.UA, "📊 Канал та стікерпаки" }, { BotLanguage.ENG, "📊 Channel & Packs" } } },
        { "BtnUpscaleMode", new() { { BotLanguage.UA, "🔍 Режим Upscale" }, { BotLanguage.ENG, "🔍 Upscale Mode" } } },
        { "BtnBackToStickers", new() { { BotLanguage.UA, "🎬 Налаштування стікерів" }, { BotLanguage.ENG, "🎬 Sticker Settings" } } },
        { "BtnResetDefaults", new() { { BotLanguage.UA, "🔄 Скинути налаштування" }, { BotLanguage.ENG, "🔄 Reset Settings" } } },
        { "ResetSuccessAlert", new() { { BotLanguage.UA, "✅ Налаштування скинуто до стандартних!" }, { BotLanguage.ENG, "✅ Settings have been reset to defaults!" } } },
        { "NotYourSettings", new() { { BotLanguage.UA, "Це не ваші налаштування. Викличте команду /settings" }, { BotLanguage.ENG, "These are not your settings. Use the /settings command" } } },
        { "BtnClose", new() { { BotLanguage.UA, "❌ Закрити" }, { BotLanguage.ENG, "❌ Close" } } },
        { "BtnBack", new() { { BotLanguage.UA, "🔙 Назад" }, { BotLanguage.ENG, "🔙 Back" } } },

        // Submenu: Compression
        { "SubCompressionTitle", new() {
            { BotLanguage.UA, "🎬 <b>Налаштування стиснення відео</b>\n\nВиберіть категорію тривалості, режим та швидкість для створення відеостікера:\n\n• <b>До 3 секунд / До 10 секунд:</b> максимальна тривалість відео.\n• <b>Адаптивний (Adaptive):</b> баланс якості та ліміту 256 КБ (підбір від високої якості до прийнятної).\n• <b>Обрізання (Trim):</b> збереження вихідної якості та обрізання до вибраного ліміту.\n• <b>Сильне стиснення (Heavy):</b> гарантоване вміщення у 256 КБ з максимізацією якості.\n• <b>Швидкість:</b> прискорення відео перед стисненням.\n\n📌 <b>Встановлено:</b> {0}" },
            { BotLanguage.ENG, "🎬 <b>Video Compression Settings</b>\n\nChoose duration category, compression mode, and speed for creating video stickers:\n\n• <b>Up to 3s / Up to 10s:</b> maximum video duration.\n• <b>Adaptive:</b> balances quality and 256 KB limit (steps from high quality down to acceptable).\n• <b>Trim:</b> preserves original quality and trims to chosen duration limit.\n• <b>Heavy compress:</b> ensures file fits in 256 KB while maximizing quality.\n• <b>Speed:</b> speeds up video before compression.\n\n📌 <b>Configured:</b> {0}" }
        }},
        { "BtnCmpUpTo3s", new() { { BotLanguage.UA, "⏱ До 3 секунд" }, { BotLanguage.ENG, "⏱ Up to 3s" } } },
        { "BtnCmpUpTo10s", new() { { BotLanguage.UA, "⏱ До 10 секунд" }, { BotLanguage.ENG, "⏱ Up to 10s" } } },
        { "BtnCmpModeAdaptive", new() { { BotLanguage.UA, "🧠 Адаптивний" }, { BotLanguage.ENG, "🧠 Adaptive" } } },
        { "BtnCmpModeTrim", new() { { BotLanguage.UA, "✂️ Обрізання" }, { BotLanguage.ENG, "✂️ Trim" } } },
        { "BtnCmpModeHeavy", new() { { BotLanguage.UA, "📦 Сильне стиснення" }, { BotLanguage.ENG, "📦 Heavy compress" } } },

        // Submenu: Corners
        { "SubCornersTitle", new() {
            { BotLanguage.UA, "📐 <b>Заокруглення кутів відеостікера</b>\n\nВиберіть бажаний радіус заокруглення кутів для стікера:" },
            { BotLanguage.ENG, "📐 <b>Sticker Corner Rounding</b>\n\nSelect the desired corner rounding radius for the sticker:" }
        }},
        { "BtnOptNone", new() { { BotLanguage.UA, "⬜ Ні" }, { BotLanguage.ENG, "⬜ None" } } },
        { "BtnOptSmall", new() { { BotLanguage.UA, "▪️ Мале" }, { BotLanguage.ENG, "▪️ Small" } } },
        { "BtnOptMedium", new() { { BotLanguage.UA, "◽ Середнє" }, { BotLanguage.ENG, "◽ Medium" } } },
        { "BtnOptLarge", new() { { BotLanguage.UA, "◻️ Велике" }, { BotLanguage.ENG, "◻️ Large" } } },
        { "BtnOptCircle", new() { { BotLanguage.UA, "⚫ Коло (Еліпс)" }, { BotLanguage.ENG, "⚫ Circle (Ellipse)" } } },

        // Submenu: Effects
        { "SubEffectsTitle", new() {
            { BotLanguage.UA, "✨ <b>Ефекти часу та циклу (Time &amp; Loop)</b>\n\nВиберіть ефект для відеостікера:\n\n• <b>Вимкнено:</b> стандартне відтворення.\n• <b>Плавне зациклення (Crossfade):</b> плавний перехід (5 кадрів) між кінцем і початком через альфа-канал.\n• <b>Бумеранг (Boomerang):</b> відтворення вперед і назад (обрізка на половину ліміту для збереження повної тривалості).\n• <b>Реверс (Reverse):</b> зворотне відтворення відео.\n• <b>Стоп-кадр (Freeze Frame):</b> 2 секунди руху + 1 секунда завмирання фінального кадру." },
            { BotLanguage.ENG, "✨ <b>Time &amp; Loop Effects</b>\n\nSelect an effect for the video sticker:\n\n• <b>Disabled:</b> normal playback.\n• <b>Crossfade:</b> smooth 5-frame transition between the end and start using alpha channel.\n• <b>Boomerang:</b> plays forward then reverse (trimmed to half duration limit to fit standard loop).\n• <b>Reverse:</b> plays the video backwards.\n• <b>Freeze Frame:</b> 2 seconds of movement + 1 second frozen final frame." }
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
            { BotLanguage.UA, "🩹 <b>Реформатування стікерів (ON/OFF)</b>\n\nВиберіть чи має бот обробляти та конвертувати надіслані йому готові стікери (WebP/WebM) за вашими поточними налаштуваннями:" },
            { BotLanguage.ENG, "🩹 <b>Sticker Reformatting (ON/OFF)</b>\n\nSelect whether the bot should process and convert stickers (WebP/WebM) sent to it according to your current settings:" }
        }},
        { "BtnOptEnabled", new() { { BotLanguage.UA, "🟢 Увімкнено" }, { BotLanguage.ENG, "🟢 Enabled" } } },
        { "BtnOptDisabled", new() { { BotLanguage.UA, "🔴 Вимкнено" }, { BotLanguage.ENG, "🔴 Disabled" } } },

        // Submenu: Static Image Format
        { "SubStaticFormatTitle", new() {
            { BotLanguage.UA, "🖼 <b>Формат для статичних зображень (PNG / JPG / WebP)</b>\n\nОберіть формат та параметри обробки для фото і картинок:\n\n• <b>WebM (відео):</b> 3-секундний відеостікер (<code>.webm</code>, до 256 КБ).\n• <b>WebP (статичний):</b> статичний стікер (<code>.webp</code>, 512px, до 512 КБ) зі збереженням прозорості, анти-ореолом, заокругленням та хромакеєм.\n• <b>Автообрізка полів:</b> видаляє зайві прозорі краї.\n• <b>Надсилання:</b> стікером (<code>.webp</code>), файлом (<code>.png</code> з прозорістю) або обома." },
            { BotLanguage.ENG, "🖼 <b>Static Image Format (PNG / JPG / WebP)</b>\n\nChoose output format and polish options for photos and static images:\n\n• <b>WebM (video):</b> 3-second video sticker (<code>.webm</code>, up to 256 KB).\n• <b>WebP (static):</b> static sticker (<code>.webp</code>, 512px, up to 512 KB) with transparency, anti-halo scaling, corner rounding, and chroma key.\n• <b>Auto-trim margins:</b> crops excess empty transparent borders.\n• <b>Delivery:</b> as Sticker (<code>.webp</code>), transparent PNG file, or Both." }
        }},
        { "BtnStaticWebM", new() { { BotLanguage.UA, "🎬 WebM (відео)" }, { BotLanguage.ENG, "🎬 WebM (video)" } } },
        { "BtnStaticWebP", new() { { BotLanguage.UA, "🖼 WebP (статичний)" }, { BotLanguage.ENG, "🖼 WebP (static)" } } },
        { "BtnStaticAutoTrimOn", new() { { BotLanguage.UA, "✂️ Автообрізка полів: Увімк ✅" }, { BotLanguage.ENG, "✂️ Auto-trim margins: ON ✅" } } },
        { "BtnStaticAutoTrimOff", new() { { BotLanguage.UA, "✂️ Автообрізка полів: Вимк" }, { BotLanguage.ENG, "✂️ Auto-trim margins: OFF" } } },
        { "BtnWebpDelSticker", new() { { BotLanguage.UA, "🩹 Стікер" }, { BotLanguage.ENG, "🩹 Sticker" } } },
        { "BtnWebpDelDoc", new() { { BotLanguage.UA, "📄 PNG файл" }, { BotLanguage.ENG, "📄 PNG File" } } },
        { "BtnWebpDelBoth", new() { { BotLanguage.UA, "📦 Обидва" }, { BotLanguage.ENG, "📦 Both" } } },
        { "StaticTagDoc", new() { { BotLanguage.UA, "PNG" }, { BotLanguage.ENG, "PNG" } } },
        { "StaticTagBoth", new() { { BotLanguage.UA, "Стікер+PNG" }, { BotLanguage.ENG, "Sticker+PNG" } } },

        // Submenu: Video Output Format
        { "SubVideoFormatTitle", new() {
            { BotLanguage.UA, "🎞 <b>Вихідний формат для відео та GIF</b>\n\nОберіть формат для вхідних відео та анімацій (не впливає на статичні картинки PNG/JPG/WebP):\n\n• <b>WebM стікер:</b> відеостікер VP9 (<code>.webm</code>, до 256 КБ) з розумним стисненням та повним альфа-каналом.\n• <b>GIF (файл):</b> оптимізована 2-прохідна палітра <code>palettegen/paletteuse</code> (до 15 fps). Надсилається файлом без автоконвертації Telegram у MP4, щоб зберегти прозорий шар." },
            { BotLanguage.ENG, "🎞 <b>Output Format for Video &amp; GIF</b>\n\nChoose output format for videos and animations (does not affect static PNG/JPG/WebP images):\n\n• <b>WebM Sticker:</b> VP9 video sticker (<code>.webm</code>, up to 256 KB) with smart compression and full alpha channel.\n• <b>GIF (file):</b> optimized 2-pass palette GIF (up to 15 fps). Sent as a raw document without Telegram's GIF-to-MP4 conversion so transparency is preserved." }
        }},
        { "BtnVidWebm", new() { { BotLanguage.UA, "🎬 WebM стікер" }, { BotLanguage.ENG, "🎬 WebM Sticker" } } },
        { "BtnVidGif", new() { { BotLanguage.UA, "👾 GIF" }, { BotLanguage.ENG, "👾 GIF" } } },

        // Submenu: Aspect Ratio Center-Crop Presets
        { "SubAspectRatioTitle", new() {
            { BotLanguage.UA, "✂️ <b>Співвідношення сторін (кадрування по центру)</b>\n\nОберіть пресет для автоматичного кадрування вхідних фото, відео та GIF по центру (без додавання прозорих полів):\n\n• <b>Оригінал:</b> зберегти вихідні пропорції.\n• <b>1:1:</b> квадратний кадр.\n• <b>Десктоп:</b> <code>16:9</code>, <code>4:3</code>, <code>3:2</code>.\n• <b>Мобільні:</b> <code>9:16</code>, <code>3:4</code>, <code>4:5</code>." },
            { BotLanguage.ENG, "✂️ <b>Aspect Ratio (Center-Crop Presets)</b>\n\nChoose a preset to center-crop incoming photos, videos, and GIFs to the target ratio (no transparent padding added):\n\n• <b>Original:</b> keep source aspect ratio.\n• <b>1:1:</b> square crop.\n• <b>Desktop:</b> <code>16:9</code>, <code>4:3</code>, <code>3:2</code>.\n• <b>Mobile:</b> <code>9:16</code>, <code>3:4</code>, <code>4:5</code>." }
        }},
        { "BtnArOriginal", new() { { BotLanguage.UA, "🔄 Оригінал" }, { BotLanguage.ENG, "🔄 Original" } } },
        { "ArOriginal", new() { { BotLanguage.UA, "Оригінал" }, { BotLanguage.ENG, "Original" } } },

        // Submenu: Language
        { "SubLangTitle", new() {
            { BotLanguage.UA, "🌐 <b>Вибір мови бота / Language selection</b>\n\nВиберіть мову спілкування з ботом:" },
            { BotLanguage.ENG, "🌐 <b>Choose Bot Language / Вибір мови</b>\n\nSelect the communication language for the bot:" }
        }},

        // Background removal
        { "BtnRemoveBg", new() { { BotLanguage.UA, "🧼 Видалення фону" }, { BotLanguage.ENG, "🧼 Remove Background" } } },
        { "SubRemoveBgTitle", new() {
            { BotLanguage.UA, "🧼 <b>Видалення фону (хромакей)</b>\n\nОберіть колір фону для видалення (чорний, білий, зелений або синій хромакей) та допуск (tolerance):\n\n• <b>Низька (0.05):</b> тільки точний колір.\n• <b>Середня (0.15):</b> для відео та GIF із легкими артефактами стиснення.\n• <b>Висока (0.28):</b> агресивне видалення для неоднорідного фону." },
            { BotLanguage.ENG, "🧼 <b>Background Removal (Chroma Key)</b>\n\nChoose a background color preset (black, white, green, or blue screen) and tolerance:\n\n• <b>Low (0.05):</b> exact color match only.\n• <b>Medium (0.15):</b> handles mild compression artifacts.\n• <b>High (0.28):</b> aggressive removal for uneven backgrounds." }
        }},
        { "BtnBgNone", new() { { BotLanguage.UA, "⚪ Ні (зберегти)" }, { BotLanguage.ENG, "⚪ None (keep)" } } },
        { "BtnBgBlack", new() { { BotLanguage.UA, "⚫ Чорний" }, { BotLanguage.ENG, "⚫ Black" } } },
        { "BtnBgWhite", new() { { BotLanguage.UA, "⚪ Білий" }, { BotLanguage.ENG, "⚪ White" } } },
        { "BtnBgGreen", new() { { BotLanguage.UA, "🟢 Зелений" }, { BotLanguage.ENG, "🟢 Green" } } },
        { "BtnBgBlue", new() { { BotLanguage.UA, "🔵 Синій" }, { BotLanguage.ENG, "🔵 Blue" } } },
        { "BgNone", new() { { BotLanguage.UA, "Ні" }, { BotLanguage.ENG, "None" } } },
        { "BgBlack", new() { { BotLanguage.UA, "Чорний" }, { BotLanguage.ENG, "Black" } } },
        { "BgWhite", new() { { BotLanguage.UA, "Білий" }, { BotLanguage.ENG, "White" } } },
        { "BgGreen", new() { { BotLanguage.UA, "Зелений" }, { BotLanguage.ENG, "Green" } } },
        { "BgBlue", new() { { BotLanguage.UA, "Синій" }, { BotLanguage.ENG, "Blue" } } },
        { "BtnTolLow", new() { { BotLanguage.UA, "🎯 Низька" }, { BotLanguage.ENG, "🎯 Low" } } },
        { "BtnTolMed", new() { { BotLanguage.UA, "🎯 Середня" }, { BotLanguage.ENG, "🎯 Medium" } } },
        { "BtnTolHigh", new() { { BotLanguage.UA, "🎯 Висока" }, { BotLanguage.ENG, "🎯 High" } } },
        { "TolLow", new() { { BotLanguage.UA, "Низька" }, { BotLanguage.ENG, "Low" } } },
        { "TolMed", new() { { BotLanguage.UA, "Середня" }, { BotLanguage.ENG, "Medium" } } },
        { "TolHigh", new() { { BotLanguage.UA, "Висока" }, { BotLanguage.ENG, "High" } } },

        // Upscale Mode (/upscale)
        { "UpscaleMenuTitle", new() {
            { BotLanguage.UA, "🔍 <b>Режим Upscale та відновлення (1x / 2x)</b>\n\nОкремий від стікерів режим для покращення якості фото й ілюстрацій. Результат надсилається без стиснення документом (<code>.png</code> / <code>.webp</code>).\n\n• <b>Статус режиму:</b> {0}\n• <b>Рушій:</b> <code>{1}</code>\n• <b>Макс. вхідна сторона:</b> <code>{2}px</code>\n\n• <b>1x Restore:</b> очищення шумів/артефактів без збільшення.\n• <b>2x Upscale:</b> збільшення роздільності удвічі.\n• <b>Фото / Арт &amp; Аніме:</b> вибір моделі Real-ESRGAN." },
            { BotLanguage.ENG, "🔍 <b>Image Upscale &amp; Restoration Mode (1x / 2x)</b>\n\nDedicated mode separate from stickers for restoring and upscaling photos and artwork. Output is sent uncompressed as a document (<code>.png</code> / <code>.webp</code>).\n\n• <b>Mode status:</b> {0}\n• <b>Engine:</b> <code>{1}</code>\n• <b>Max input side:</b> <code>{2}px</code>\n\n• <b>1x Restore:</b> denoise &amp; de-artifact without resizing.\n• <b>2x Upscale:</b> double resolution super-resolution.\n• <b>Photo / Art &amp; Anime:</b> Real-ESRGAN model preset." }
        }},
        { "UpscaleStatusOn", new() { { BotLanguage.UA, "🟢 УВІМКНЕНО (фото йдуть в Upscale)" }, { BotLanguage.ENG, "🟢 ON (images route to Upscale)" } } },
        { "UpscaleStatusOff", new() { { BotLanguage.UA, "⚪ ВИМКНЕНО (режим стікерів)" }, { BotLanguage.ENG, "⚪ OFF (Sticker Mode active)" } } },
        { "BtnUpsEnable", new() { { BotLanguage.UA, "🟢 Увімкнути Upscale" }, { BotLanguage.ENG, "🟢 Enable Upscale Mode" } } },
        { "BtnUpsDisable", new() { { BotLanguage.UA, "🔴 Повернутися до Стікерів" }, { BotLanguage.ENG, "🔴 Switch to Sticker Mode" } } },
        { "BtnUpsScale1x", new() { { BotLanguage.UA, "📐 1x Restore" }, { BotLanguage.ENG, "📐 1x Restore" } } },
        { "BtnUpsScale2x", new() { { BotLanguage.UA, "📈 2x Upscale" }, { BotLanguage.ENG, "📈 2x Upscale" } } },
        { "BtnUpsModelPhoto", new() { { BotLanguage.UA, "📷 Фото" }, { BotLanguage.ENG, "📷 Photo" } } },
        { "BtnUpsModelAnime", new() { { BotLanguage.UA, "🎨 Арт / Аніме" }, { BotLanguage.ENG, "🎨 Art / Anime" } } },
        { "BtnUpsDenoiseOff", new() { { BotLanguage.UA, "🔇 Вимк" }, { BotLanguage.ENG, "🔇 Off" } } },
        { "BtnUpsDenoiseLow", new() { { BotLanguage.UA, "🔹 Low" }, { BotLanguage.ENG, "🔹 Low" } } },
        { "BtnUpsDenoiseMed", new() { { BotLanguage.UA, "🔸 Med" }, { BotLanguage.ENG, "🔸 Med" } } },
        { "BtnUpsDenoiseHigh", new() { { BotLanguage.UA, "🔺 High" }, { BotLanguage.ENG, "🔺 High" } } },
        { "BtnUpsSharpenOff", new() { { BotLanguage.UA, "✨ Різкість: Вимк" }, { BotLanguage.ENG, "✨ Sharpen: Off" } } },
        { "BtnUpsSharpenSubtle", new() { { BotLanguage.UA, "✨ Легка" }, { BotLanguage.ENG, "✨ Subtle" } } },
        { "BtnUpsSharpenStrong", new() { { BotLanguage.UA, "✨ Сильна" }, { BotLanguage.ENG, "✨ Strong" } } },
        { "BtnUpsFmtPng", new() { { BotLanguage.UA, "📄 PNG" }, { BotLanguage.ENG, "📄 PNG" } } },
        { "BtnUpsFmtWebp", new() { { BotLanguage.UA, "🖼 WebP" }, { BotLanguage.ENG, "🖼 WebP" } } },
        { "BtnUpsReset", new() { { BotLanguage.UA, "🔄 Скинути Upscale" }, { BotLanguage.ENG, "🔄 Reset Upscale" } } },
        { "UpscaleResetAlert", new() { { BotLanguage.UA, "✅ Параметри Upscale скинуто!" }, { BotLanguage.ENG, "✅ Upscale settings reset!" } } },
        { "UpscaleProcessing", new() { { BotLanguage.UA, "🔍 Покращення та масштабування зображення... Зачекайте." }, { BotLanguage.ENG, "🔍 Restoring and upscaling image... Please wait." } } },
        { "UpscaleImagesOnlyWarning", new() { { BotLanguage.UA, "⚠️ Режим Upscale підтримує лише статичні зображення (PNG, JPG, WebP). Надішліть картинку або перемкніться назад у режим стікерів." }, { BotLanguage.ENG, "⚠️ Upscale Mode supports static images only (PNG, JPG, WebP). Send an image or switch back to Sticker Mode." } } },
        { "BtnSwitchToStickers", new() { { BotLanguage.UA, "🎬 Перемкнути на Стікери" }, { BotLanguage.ENG, "🎬 Switch to Sticker Mode" } } },
        { "UpscaleInputTooLarge", new() { { BotLanguage.UA, "⚠️ Зображення занадто велике ({0}×{1}). Максимальний розмір сторони для Upscale — {2}px." }, { BotLanguage.ENG, "⚠️ Image resolution is too large ({0}×{1}). Maximum input side for Upscale is {2}px." } } },
        { "UpscaleReplyPrompt", new() { { BotLanguage.UA, "ℹ️ Надішліть команду <code>/upscale</code> у відповідь на фото чи картинку, або відкрийте меню <code>/upscale</code> для ввімкнення режиму." }, { BotLanguage.ENG, "ℹ️ Send <code>/upscale</code> as a reply to an image, or use <code>/upscale</code> to open the Upscale Mode menu." } } }
        }.ToFrozenDictionary(kvp => kvp.Key, kvp => kvp.Value.ToFrozenDictionary());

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

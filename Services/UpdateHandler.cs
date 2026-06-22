using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;

namespace TelegramHandlerBot.Services;

public class UpdateHandler
{
    private readonly ITelegramBotClient _bot;
    private readonly FFmpegService _ffmpegService;
    private readonly UserSettingsService _userSettingsService;
    private readonly ILogger<UpdateHandler> _logger;

    public UpdateHandler(
        ITelegramBotClient bot, 
        FFmpegService ffmpegService, 
        UserSettingsService userSettingsService,
        ILogger<UpdateHandler> logger)
    {
        _bot = bot;
        _ffmpegService = ffmpegService;
        _userSettingsService = userSettingsService;
        _logger = logger;
    }

    public async Task HandleUpdateAsync(Update update, CancellationToken cancellationToken)
    {
        // Handle Callback Queries (from settings inline keyboard)
        if (update.CallbackQuery is { } callbackQuery)
        {
            await HandleCallbackQueryAsync(callbackQuery, cancellationToken);
            return;
        }

        // We only handle message updates
        if (update.Message is not { } message)
            return;

        var chatId = message.Chat.Id;
        var userId = message.From?.Id ?? 0;
        _logger.LogInformation("Received message '{MessageType}' from chat {ChatId}", message.Type, chatId);

        // Handle text commands
        if (message.Text is { } text)
        {
            if (text.StartsWith("/start"))
            {
                await SendInstructionsAsync(chatId, cancellationToken);
                return;
            }
            if (text.StartsWith("/settings"))
            {
                if (userId > 0)
                {
                    await SendSettingsMenuAsync(chatId, userId, null, cancellationToken);
                }
                return;
            }
        }

        // Try to identify media in the message
        string? fileId = null;
        bool isPhoto = false;
        string extension = ".bin";

        if (message.Photo is { Length: > 0 } photoSizes)
        {
            var largestPhoto = photoSizes[^1];
            fileId = largestPhoto.FileId;
            isPhoto = true;
            extension = ".jpg";
        }
        else if (message.Video is { } video)
        {
            fileId = video.FileId;
            isPhoto = false;
            extension = ".mp4";
        }
        else if (message.Animation is { } animation)
        {
            fileId = animation.FileId;
            isPhoto = false;
            extension = ".mp4";
        }
        else if (message.Document is { } document)
        {
            var mime = document.MimeType ?? "";
            if (mime.StartsWith("image/"))
            {
                fileId = document.FileId;
                isPhoto = true;
                extension = mime.Contains("png") ? ".png" : ".jpg";
            }
            else if (mime.StartsWith("video/"))
            {
                fileId = document.FileId;
                isPhoto = false;
                extension = ".mp4";
            }
        }
        else if (message.Sticker is { } sticker)
        {
            fileId = sticker.FileId;
            if (sticker.IsVideo)
            {
                isPhoto = false;
                extension = ".webm";
            }
            else if (sticker.IsAnimated)
            {
                await _bot.SendMessage(
                    chatId: chatId,
                    text: "⚠️ Анімовані стікери (.tgs) не підтримуються. Будь ласка, надішліть відеостікер (.webm) або звичайний стікер (.webp).",
                    replyParameters: new ReplyParameters { MessageId = message.Id },
                    cancellationToken: cancellationToken
                );
                return;
            }
            else // Static webp sticker
            {
                isPhoto = true;
                extension = ".webp";
            }
        }

        if (fileId == null)
        {
            if (message.Chat.Type == ChatType.Private)
            {
                await _bot.SendMessage(
                    chatId: chatId,
                    text: "👋 Надішліть мені фото, відео, GIF або стікер, і я реформатую його у відеостікер WebM! Ви також можете змінити налаштування за допомогою /settings.",
                    replyParameters: new ReplyParameters { MessageId = message.Id },
                    cancellationToken: cancellationToken
                );
            }
            return;
        }

        // Process the media file with user settings
        await ProcessMediaToStickerAsync(chatId, userId, message.Id, fileId, isPhoto, extension, cancellationToken);
    }

    private async Task ProcessMediaToStickerAsync(long chatId, long userId, int messageId, string fileId, bool isPhoto, string extension, CancellationToken cancellationToken)
    {
        Message? progressMessage = null;
        string? tempInputPath = null;
        string? tempOutputPath = null;

        try
        {
            progressMessage = await _bot.SendMessage(
                chatId: chatId,
                text: "⏳ Завантаження та обробка медіа... Зачекайте хвилинку.",
                replyParameters: new ReplyParameters { MessageId = messageId },
                cancellationToken: cancellationToken
            );

            var file = await _bot.GetFile(fileId, cancellationToken);
            if (string.IsNullOrEmpty(file.FilePath))
            {
                throw new Exception("Не вдалося отримати шлях до файлу від Telegram.");
            }

            var tempDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "temp");
            Directory.CreateDirectory(tempDir);

            tempInputPath = Path.Combine(tempDir, $"{Guid.NewGuid()}{extension}");
            tempOutputPath = Path.Combine(tempDir, $"{Guid.NewGuid()}.webm");

            using (var inputFs = new FileStream(tempInputPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await _bot.DownloadFile(file.FilePath, inputFs, cancellationToken);
            }

            // Retrieve user settings
            var settings = _userSettingsService.GetSettings(userId);

            // Convert to WebM using FFmpeg
            await _ffmpegService.ConvertToWebmStickerAsync(
                tempInputPath, 
                tempOutputPath, 
                isPhoto, 
                settings.LongVideo, 
                settings.Corners, 
                cancellationToken);

            // Send WebM as sticker
            using (var outputFs = new FileStream(tempOutputPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                await _bot.SendSticker(
                    chatId: chatId,
                    sticker: InputFile.FromStream(outputFs, "sticker.webm"),
                    replyParameters: new ReplyParameters { MessageId = messageId },
                    cancellationToken: cancellationToken
                );
            }

            await _bot.DeleteMessage(chatId, progressMessage.Id, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error processing sticker for chat {ChatId}, message {MessageId}", chatId, messageId);

            string errorUserMsg = $"❌ Виникла помилка під час обробки медіа:\n{ex.Message}";
            
            if (progressMessage != null)
            {
                try
                {
                    await _bot.EditMessageText(
                        chatId: chatId,
                        messageId: progressMessage.Id,
                        text: errorUserMsg,
                        cancellationToken: cancellationToken
                    );
                }
                catch (Exception editEx)
                {
                    _logger.LogError(editEx, "Failed to edit progress message to display error.");
                }
            }
            else
            {
                await _bot.SendMessage(
                    chatId: chatId,
                    text: errorUserMsg,
                    replyParameters: new ReplyParameters { MessageId = messageId },
                    cancellationToken: cancellationToken
                );
            }
        }
        finally
        {
            TryDeleteFile(tempInputPath);
            TryDeleteFile(tempOutputPath);
        }
    }

    #region Settings Menu

    private async Task SendSettingsMenuAsync(long chatId, long userId, int? editMessageId, CancellationToken cancellationToken)
    {
        var settings = _userSettingsService.GetSettings(userId);

        string cornersText = settings.Corners switch
        {
            CornerRadius.None => "Ні (гострі кути)",
            CornerRadius.Small => "Мале (20px)",
            CornerRadius.Medium => "Середнє (40px)",
            CornerRadius.Large => "Велике (80px)",
            CornerRadius.Circle => "Кругле (Еліпс)",
            _ => "Невідомо"
        };

        string longVideoText = settings.LongVideo switch
        {
            LongVideoAction.Trim => "Обрізати перші 3 секунди",
            LongVideoAction.Compress => "Зберегти всю тривалість та стиснути розмір",
            _ => "Невідомо"
        };

        string text = 
            "⚙️ *Налаштування створення стікерів*\n\n" +
            $"• *Довге відео:* {longVideoText}\n" +
            $"• *Заокруглення кутів:* {cornersText}\n\n" +
            "Виберіть опцію нижче для зміни:";

        var keyboard = new InlineKeyboardMarkup(new[]
        {
            new[]
            {
                InlineKeyboardButton.WithCallbackData("⏱️ Довге відео", "set_menu:duration"),
                InlineKeyboardButton.WithCallbackData("📐 Заокруглення кутів", "set_menu:corners")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData("❌ Закрити", "set_close")
            }
        });

        if (editMessageId.HasValue)
        {
            await _bot.EditMessageText(
                chatId: chatId,
                messageId: editMessageId.Value,
                text: text,
                parseMode: ParseMode.Markdown,
                replyMarkup: keyboard,
                cancellationToken: cancellationToken
            );
        }
        else
        {
            await _bot.SendMessage(
                chatId: chatId,
                text: text,
                parseMode: ParseMode.Markdown,
                replyMarkup: keyboard,
                cancellationToken: cancellationToken
            );
        }
    }

    private async Task HandleCallbackQueryAsync(CallbackQuery query, CancellationToken cancellationToken)
    {
        var chatId = query.Message?.Chat.Id ?? 0;
        var messageId = query.Message?.Id ?? 0;
        var userId = query.From.Id;
        var data = query.Data ?? "";

        if (chatId == 0 || messageId == 0 || string.IsNullOrEmpty(data))
        {
            await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
            return;
        }

        _logger.LogInformation("Callback query '{Data}' received from user {UserId}", data, userId);

        if (data == "set_close")
        {
            try
            {
                await _bot.DeleteMessage(chatId, messageId, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to delete settings message.");
            }
            await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
            return;
        }

        if (data == "set_menu:main")
        {
            await SendSettingsMenuAsync(chatId, userId, messageId, cancellationToken);
            await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
            return;
        }

        if (data == "set_menu:duration")
        {
            var settings = _userSettingsService.GetSettings(userId);
            string activeTrim = settings.LongVideo == LongVideoAction.Trim ? " ✅" : "";
            string activeCompress = settings.LongVideo == LongVideoAction.Compress ? " ✅" : "";

            string text = 
                "⏱️ *Дія для довгих відео (> 3с)*\n\n" +
                "Виберіть як бот має поводитись з відео, тривалість яких перевищує 3 секунди:\n\n" +
                "• *Обрізати:* виріжеться лише перші 3 секунди з високою якістю.\n" +
                "• *Стиснути:* збережеться повна тривалість (до 10 секунд), але файл буде автоматично сильно стиснений, щоб вміститись у ліміт 256 KB.";

            var keyboard = new InlineKeyboardMarkup(new[]
            {
                new[]
                {
                    InlineKeyboardButton.WithCallbackData($"✂️ Обрізати до 3с{activeTrim}", "set_val:dur:trim"),
                    InlineKeyboardButton.WithCallbackData($"📦 Стиснути{activeCompress}", "set_val:dur:compress")
                },
                new[]
                {
                    InlineKeyboardButton.WithCallbackData("🔙 Назад", "set_menu:main")
                }
            });

            await _bot.EditMessageText(
                chatId: chatId,
                messageId: messageId,
                text: text,
                parseMode: ParseMode.Markdown,
                replyMarkup: keyboard,
                cancellationToken: cancellationToken
            );
            await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
            return;
        }

        if (data == "set_menu:corners")
        {
            var settings = _userSettingsService.GetSettings(userId);
            string activeNone = settings.Corners == CornerRadius.None ? " ✅" : "";
            string activeSmall = settings.Corners == CornerRadius.Small ? " ✅" : "";
            string activeMedium = settings.Corners == CornerRadius.Medium ? " ✅" : "";
            string activeLarge = settings.Corners == CornerRadius.Large ? " ✅" : "";
            string activeCircle = settings.Corners == CornerRadius.Circle ? " ✅" : "";

            string text = "📐 *Заокруглення кутів відеостікера*\n\nВиберіть бажаний радіус заокруглення кутів:";

            var keyboard = new InlineKeyboardMarkup(new[]
            {
                new[]
                {
                    InlineKeyboardButton.WithCallbackData($"⬜ Ні{activeNone}", "set_val:cor:none"),
                    InlineKeyboardButton.WithCallbackData($"▫️ Мале{activeSmall}", "set_val:cor:small")
                },
                new[]
                {
                    InlineKeyboardButton.WithCallbackData($"◽ Середнє{activeMedium}", "set_val:cor:medium"),
                    InlineKeyboardButton.WithCallbackData($"◻️ Велике{activeLarge}", "set_val:cor:large")
                },
                new[]
                {
                    InlineKeyboardButton.WithCallbackData($"⚫ Коло (Еліпс){activeCircle}", "set_val:cor:circle")
                },
                new[]
                {
                    InlineKeyboardButton.WithCallbackData("🔙 Назад", "set_menu:main")
                }
            });

            await _bot.EditMessageText(
                chatId: chatId,
                messageId: messageId,
                text: text,
                parseMode: ParseMode.Markdown,
                replyMarkup: keyboard,
                cancellationToken: cancellationToken
            );
            await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
            return;
        }

        // Handle value updates
        if (data.StartsWith("set_val:"))
        {
            var parts = data.Split(':');
            string category = parts[1];
            string value = parts[2];

            _userSettingsService.UpdateSettings(userId, s =>
            {
                if (category == "dur")
                {
                    s.LongVideo = value switch
                    {
                        "trim" => LongVideoAction.Trim,
                        "compress" => LongVideoAction.Compress,
                        _ => s.LongVideo
                    };
                }
                else if (category == "cor")
                {
                    s.Corners = value switch
                    {
                        "none" => CornerRadius.None,
                        "small" => CornerRadius.Small,
                        "medium" => CornerRadius.Medium,
                        "large" => CornerRadius.Large,
                        "circle" => CornerRadius.Circle,
                        _ => s.Corners
                    };
                }
            });

            // Redirect back to the active sub-menu to show updated checkmark
            string redirectMenu = category == "dur" ? "set_menu:duration" : "set_menu:corners";
            
            // Invoke query handler with updated route
            var fakeQuery = new CallbackQuery
            {
                Id = query.Id,
                From = query.From,
                Message = query.Message,
                Data = redirectMenu
            };
            
            await HandleCallbackQueryAsync(fakeQuery, cancellationToken);
            return;
        }

        await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
    }

    #endregion

    private void TryDeleteFile(string? path)
    {
        if (string.IsNullOrEmpty(path)) return;
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
                _logger.LogDebug("Deleted temporary file: {Path}", path);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to delete temporary file: {Path}", path);
        }
    }

    private async Task SendInstructionsAsync(long chatId, CancellationToken cancellationToken)
    {
        string instructions = 
            "🎬 *Telegram Media Encoder Bot*\n\n" +
            "Я можу допомогти вам створювати відеостікери (`.webm`) з фото, відео або GIF!\n\n" +
            "👉 *Як користуватись:*\n" +
            "1. Надішліть мені будь-яке фото, відео або GIF анімацію.\n" +
            "2. Я завантажу її, оптимізую розмір (до 512px) та заокруглю кути (якщо налаштовано).\n" +
            "3. Поверну результат як готовий відеостікер!\n\n" +
            "⚙️ *Налаштування:*\n" +
            "Використовуйте команду /settings для налаштування поведінки з довгими відео та радіусу заокруглення кутів.";

        await _bot.SendMessage(
            chatId: chatId,
            text: instructions,
            parseMode: ParseMode.Markdown,
            cancellationToken: cancellationToken
        );
    }

    public Task HandleErrorAsync(Exception exception, CancellationToken cancellationToken)
    {
        _logger.LogError(exception, "Unhandled error in update receiver loop.");
        return Task.CompletedTask;
    }
}

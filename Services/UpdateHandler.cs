using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;

namespace TelegramHandlerBot.Services;

public class UpdateHandler
{
    private readonly ITelegramBotClient _bot;
    private readonly FFmpegService _ffmpegService;
    private readonly UserSettingsService _userSettingsService;
    private readonly BotSettings _botSettings;
    private readonly ILogger<UpdateHandler> _logger;

    // Limit concurrent FFmpeg / media processing processes to protect CPU from overload
    private readonly SemaphoreSlim _ffmpegSemaphore;

    // Per-user sequential media processing queues (rate limiting)
    private readonly System.Collections.Concurrent.ConcurrentDictionary<long, UserMediaQueue> _userQueues = new();

    public UpdateHandler(
        ITelegramBotClient bot, 
        FFmpegService ffmpegService, 
        UserSettingsService userSettingsService,
        IOptions<BotSettings> botSettings,
        ILogger<UpdateHandler> logger)
    {
        _bot = bot;
        _ffmpegService = ffmpegService;
        _userSettingsService = userSettingsService;
        _botSettings = botSettings.Value;
        _logger = logger;

        int maxEncodes = _botSettings.MaxConcurrentEncodes > 0 ? _botSettings.MaxConcurrentEncodes : 2;
        _ffmpegSemaphore = new SemaphoreSlim(maxEncodes, maxEncodes);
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

        // Startup/Offline message filtering: Ignore messages older than configured limit (0 means no limit)
        if (_botSettings.OfflineMessageLimitMinutes > 0)
        {
            var messageAge = DateTime.UtcNow - message.Date.ToUniversalTime();
            if (messageAge > TimeSpan.FromMinutes(_botSettings.OfflineMessageLimitMinutes))
            {
                _logger.LogInformation("Discarded offline update {UpdateId} from chat {ChatId} because it is older than {Limit} minutes ({AgeMinutes:F1}m).", 
                    update.Id, chatId, _botSettings.OfflineMessageLimitMinutes, messageAge.TotalMinutes);
                return;
            }
        }

        _logger.LogInformation("Received message '{MessageType}' from chat {ChatId}", message.Type, chatId);

        // Retrieve user settings
        var settings = _userSettingsService.GetSettings(userId);

        // Save username map
        if (message.From is { } from && !string.IsNullOrEmpty(from.Username))
        {
            _userSettingsService.SaveUsernameMap(from.Username, from.Id);
        }

        // Determine if user is admin
        bool isAdmin = IsAdmin(userId);

        // Handle text commands
        if (message.Text is { } text)
        {
            if (text.StartsWith("/start"))
            {
                await SendInstructionsAsync(chatId, settings.Language, cancellationToken);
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
            if (text.StartsWith("/cancel"))
            {
                var userQueue = _userQueues.TryGetValue(userId, out var q) ? q : null;
                bool cancelled = userQueue != null && userQueue.CancelActiveAndPending();

                string responseText = cancelled
                    ? (settings.Language == BotLanguage.UA ? "✅ Поточну чергу скасовано." : "✅ Current queue has been cancelled.")
                    : (settings.Language == BotLanguage.UA ? "ℹ️ У вас немає активних завдань для скасування." : "ℹ️ You have no active tasks to cancel.");

                await _bot.SendMessage(
                    chatId: chatId,
                    text: responseText,
                    replyParameters: new ReplyParameters { MessageId = message.Id },
                    cancellationToken: cancellationToken
                );
                return;
            }
            if (text.StartsWith("/stats"))
            {
                var stats = _userSettingsService.GetGlobalStats();
                long mediaReceived = stats["MediaReceived"];
                long stickersCreated = stats["StickersCreated"];
                long stickersReformatted = stats["StickersReformatted"];
                long bytes = stats["ProcessedBytes"];

                string volumeText;
                double mb = bytes / (1024.0 * 1024.0);
                if (mb >= 1024.0 * 1024.0)
                {
                    volumeText = $"{mb / (1024.0 * 1024.0):F2} TB";
                }
                else if (mb >= 1024.0)
                {
                    volumeText = $"{mb / 1024.0:F2} GB";
                }
                else
                {
                    volumeText = $"{mb:F2} MB";
                }

                string statsText = settings.Language == BotLanguage.UA
                    ? $"📊 *Загальна статистика бота:*\n\n" +
                      $"• Отримано медіа: {mediaReceived}\n" +
                      $"• Створено стікерів (з медіа): {stickersCreated}\n" +
                      $"• Реформатовано стікерів: {stickersReformatted}\n" +
                      $"• Обсяг оброблених файлів: {volumeText}"
                    : $"📊 *Global Bot Statistics:*\n\n" +
                      $"• Media received: {mediaReceived}\n" +
                      $"• Stickers created (from media): {stickersCreated}\n" +
                      $"• Stickers reformatted: {stickersReformatted}\n" +
                      $"• Processed files volume: {volumeText}";

                await _bot.SendMessage(
                    chatId: chatId,
                    text: statsText,
                    parseMode: ParseMode.Markdown,
                    replyParameters: new ReplyParameters { MessageId = message.Id },
                    cancellationToken: cancellationToken
                );
                return;
            }
            if (text.StartsWith("/status") || (text.StartsWith("/health")) || (text.StartsWith("/check")))
            {
                if (!isAdmin) return;

                int activeUsers = 0;
                foreach (var q in _userQueues.Values)
                {
                    if (q.IsActive) activeUsers++;
                }

                var statusText = $"🏥 *Bot Status (Health Check)*\n\n" +
                                 $"• *Status:* Healthy\n" +
                                 $"• *Active Users in Queue:* {activeUsers}\n" +
                                 $"• *FFmpeg Semaphore Slots:* {_ffmpegSemaphore.CurrentCount} / {_botSettings.MaxConcurrentEncodes} available\n" +
                                 $"• *Max User Queue Limit:* {(_botSettings.MaxUserQueueLimit > 0 ? _botSettings.MaxUserQueueLimit : 2)}\n" +
                                 $"• *Process Timeout:* {(_botSettings.ProcessTimeoutSeconds > 0 ? _botSettings.ProcessTimeoutSeconds : 60)}s\n" +
                                 $"• *Memory Usage:* {GC.GetTotalMemory(false) / (1024.0 * 1024.0):F2} MB";

                await _bot.SendMessage(
                    chatId: chatId,
                    text: statusText,
                    parseMode: ParseMode.Markdown,
                    replyParameters: new ReplyParameters { MessageId = message.Id },
                    cancellationToken: cancellationToken
                );
                return;
            }
            if (text.StartsWith("/white_list"))
            {
                if (!isAdmin) return;

                var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 1)
                {
                    var whitelisted = _userSettingsService.GetWhitelistedUsers();
                    if (whitelisted.Count == 0)
                    {
                        await _bot.SendMessage(
                            chatId: chatId,
                            text: "⚪ Whitelist is currently empty.",
                            replyParameters: new ReplyParameters { MessageId = message.Id },
                            cancellationToken: cancellationToken
                        );
                    }
                    else
                    {
                        var listText = "📝 *Whitelisted Users:*\n\n" + string.Join("\n", whitelisted.Select(u => 
                            $"- `{u.UserId}`" + (string.IsNullOrEmpty(u.Username) ? "" : $" (@{u.Username})")));

                        await _bot.SendMessage(
                            chatId: chatId,
                            text: listText,
                            parseMode: ParseMode.Markdown,
                            replyParameters: new ReplyParameters { MessageId = message.Id },
                            cancellationToken: cancellationToken
                        );
                    }
                    return;
                }

                string targetArg = parts[1];
                long? targetUserId = null;

                if (long.TryParse(targetArg, out long idVal))
                {
                    targetUserId = idVal;
                }
                else if (targetArg.StartsWith("@"))
                {
                    targetUserId = _userSettingsService.GetUserIdByUsername(targetArg);
                }

                if (!targetUserId.HasValue)
                {
                    await _bot.SendMessage(
                        chatId: chatId,
                        text: $"❌ Could not resolve target user `{targetArg}`. The user must have messaged the bot first.",
                        parseMode: ParseMode.Markdown,
                        replyParameters: new ReplyParameters { MessageId = message.Id },
                        cancellationToken: cancellationToken
                    );
                    return;
                }

                var targetSettings = _userSettingsService.GetSettings(targetUserId.Value);
                if (targetSettings.IsWhitelisted)
                {
                    var inlineKeyboard = new InlineKeyboardMarkup(new[]
                    {
                        new[]
                        {
                            InlineKeyboardButton.WithCallbackData("Delete from Whitelist", $"delete_whitelist:{targetUserId.Value}")
                        }
                    });

                    await _bot.SendMessage(
                        chatId: chatId,
                        text: $"ℹ️ User `{targetUserId.Value}` is already in the whitelist.",
                        parseMode: ParseMode.Markdown,
                        replyMarkup: inlineKeyboard,
                        replyParameters: new ReplyParameters { MessageId = message.Id },
                        cancellationToken: cancellationToken
                    );
                }
                else
                {
                    _userSettingsService.UpdateSettings(targetUserId.Value, s => s.IsWhitelisted = true);
                    await _bot.SendMessage(
                        chatId: chatId,
                        text: $"✅ Added user `{targetUserId.Value}` to whitelist.",
                        parseMode: ParseMode.Markdown,
                        replyParameters: new ReplyParameters { MessageId = message.Id },
                        cancellationToken: cancellationToken
                    );
                }
                return;
            }
        }

        // Try to identify media in the message
        string? fileId = null;
        long? fileSize = null;
        bool isPhoto = false;
        string extension = ".bin";

        if (message.Photo is { Length: > 0 } photoSizes)
        {
            var largestPhoto = photoSizes[^1];
            fileId = largestPhoto.FileId;
            fileSize = largestPhoto.FileSize;
            isPhoto = true;
            extension = ".jpg";
        }
        else if (message.Video is { } video)
        {
            fileId = video.FileId;
            fileSize = video.FileSize;
            isPhoto = false;
            extension = ".mp4";
        }
        else if (message.Animation is { } animation)
        {
            fileId = animation.FileId;
            fileSize = animation.FileSize;
            isPhoto = false;
            extension = (animation.MimeType ?? "").Contains("gif") ? ".gif" : ".mp4";
        }
        else if (message.Document is { } document)
        {
            var mime = document.MimeType ?? "";
            var fileName = document.FileName ?? "";
            if (mime.Contains("gif") || fileName.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
            {
                fileId = document.FileId;
                fileSize = document.FileSize;
                isPhoto = false;
                extension = ".gif";
            }
            else if (mime.StartsWith("image/"))
            {
                fileId = document.FileId;
                fileSize = document.FileSize;
                isPhoto = true;
                extension = mime.Contains("png") ? ".png" : ".jpg";
            }
            else if (mime.StartsWith("video/"))
            {
                fileId = document.FileId;
                fileSize = document.FileSize;
                isPhoto = false;
                extension = ".mp4";
            }
        }
        else if (message.Sticker is { } sticker)
        {
            // Check if sticker reformatting is disabled
            if (!settings.ReformatStickers)
            {
                if (message.Chat.Type != ChatType.Private)
                {
                    return;
                }

                // Route through shared UserMediaQueue as well to protect from DoS and preserve ordering
                var stickerQueueItem = new QueueItem
                {
                    ChatId = chatId,
                    UserId = userId,
                    MessageId = message.Id,
                    FileId = sticker.FileId,
                    IsPhoto = false,
                    Extension = sticker.IsVideo ? ".webm" : (sticker.IsAnimated ? ".tgs" : ".webp"),
                    Settings = settings,
                    CancellationToken = cancellationToken,
                    RawSticker = sticker
                };

                await EnqueueMediaItemAsync(userId, stickerQueueItem, settings, cancellationToken);
                return;
            }

            fileId = sticker.FileId;
            fileSize = sticker.FileSize;
            if (sticker.IsVideo)
            {
                isPhoto = false;
                extension = ".webm";
            }
            else if (sticker.IsAnimated)
            {
                await _bot.SendMessage(
                    chatId: chatId,
                    text: Localization.Get("AnimatedStickerWarning", settings.Language),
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
                    text: Localization.Get("FallbackPrompt", settings.Language),
                    replyParameters: new ReplyParameters { MessageId = message.Id },
                    cancellationToken: cancellationToken
                );
            }
            return;
        }

        // Check file size limit (20 MB)
        if (fileSize.HasValue && fileSize.Value > 20 * 1024 * 1024)
        {
            await _bot.SendMessage(
                chatId: chatId,
                text: Localization.Get("ErrorFileTooLarge", settings.Language),
                replyParameters: new ReplyParameters { MessageId = message.Id },
                cancellationToken: cancellationToken
            );
            return;
        }

        // Enqueue regular media file for user-specific sequential processing
        var queueItem = new QueueItem
        {
            ChatId = chatId,
            UserId = userId,
            MessageId = message.Id,
            FileId = fileId,
            IsPhoto = isPhoto,
            Extension = extension,
            Settings = settings,
            CancellationToken = cancellationToken
        };

        await EnqueueMediaItemAsync(userId, queueItem, settings, cancellationToken);
    }

    private async Task EnqueueMediaItemAsync(long userId, QueueItem queueItem, UserSettings settings, CancellationToken cancellationToken)
    {
        bool isFull = false;
        int maxUserQueue = _botSettings.MaxUserQueueLimit > 0 ? _botSettings.MaxUserQueueLimit : 2;

        while (true)
        {
            var queue = _userQueues.GetOrAdd(userId, uid => new UserMediaQueue(async (item, token) =>
            {
                try
                {
                    if (item.RawSticker != null)
                    {
                        await FetchAndSendOriginalStickerAsync(item.ChatId, item.MessageId, item.RawSticker, item.Settings, token);
                    }
                    else
                    {
                        await ProcessMediaToStickerAsync(item.ChatId, item.UserId, item.MessageId, item.FileId, item.IsPhoto, item.Extension, item.Settings, token);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error processing queued item for user {UserId}", item.UserId);
                }
            }, () =>
            {
                // Clean up idle queue to prevent memory leak
                if (_userQueues.TryGetValue(userId, out var currentQueue) && currentQueue.TryDetach())
                {
                    _userQueues.TryRemove(new KeyValuePair<long, UserMediaQueue>(userId, currentQueue));
                }
            }));

            if (queue.TryEnqueue(queueItem, settings.IsWhitelisted, maxUserQueue, out isFull))
            {
                break;
            }
        }

        if (isFull)
        {
            await _bot.SendMessage(
                chatId: queueItem.ChatId,
                text: Localization.Get("QueueFull", settings.Language),
                replyParameters: new ReplyParameters { MessageId = queueItem.MessageId },
                cancellationToken: cancellationToken
            );
        }
    }

    private async Task ProcessMediaToStickerAsync(
        long chatId, 
        long userId, 
        int messageId, 
        string fileId, 
        bool isPhoto, 
        string extension, 
        UserSettings settings,
        CancellationToken cancellationToken)
    {
        Message? progressMessage = null;
        string? tempInputPath = null;
        string? tempOutputPath = null;

        try
        {
            _userSettingsService.IncrementStat("MediaReceived");

            progressMessage = await _bot.SendMessage(
                chatId: chatId,
                text: Localization.Get("Processing", settings.Language),
                replyParameters: new ReplyParameters { MessageId = messageId },
                cancellationToken: cancellationToken
            );

            var file = await _bot.GetFile(fileId, cancellationToken);
            if (string.IsNullOrEmpty(file.FilePath))
            {
                throw new Exception(Localization.Get("ErrorDownloadPath", settings.Language));
            }

            if (file.FileSize.HasValue)
            {
                _userSettingsService.IncrementStat("ProcessedBytes", file.FileSize.Value);
            }

            var tempDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "temp");
            Directory.CreateDirectory(tempDir);

            tempInputPath = Path.Combine(tempDir, $"{Guid.NewGuid()}{extension}");
            tempOutputPath = Path.Combine(tempDir, $"{Guid.NewGuid()}.webm");

            using (var inputFs = new FileStream(tempInputPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await _bot.DownloadFile(file.FilePath, inputFs, cancellationToken);
            }

            // Limit concurrent encodes globally using Semaphore
            _logger.LogInformation("Chat {ChatId} waiting for FFmpeg queue slot...", chatId);
            await _ffmpegSemaphore.WaitAsync(cancellationToken);
            _logger.LogInformation("Chat {ChatId} acquired FFmpeg slot. Starting encode.", chatId);

            try
            {
                // Convert to WebM using FFmpeg
                await _ffmpegService.ConvertToWebmStickerAsync(
                    tempInputPath, 
                    tempOutputPath, 
                    isPhoto, 
                    settings.CompressionCategory,
                    settings.CompressionMode,
                    settings.Speed,
                    settings.Corners, 
                    settings.RemoveGifBackground,
                    settings.Effect,
                    cancellationToken);
            }
            finally
            {
                // Release the slot immediately after encoding finishes
                _ffmpegSemaphore.Release();
                _logger.LogInformation("Chat {ChatId} released FFmpeg slot.", chatId);
            }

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
            _logger.LogInformation("Sticker was sent back in .webm format to chat {ChatId}, message {MessageId}", chatId, messageId);

            if (extension == ".webm" || extension == ".webp" || extension == ".tgs")
            {
                _userSettingsService.IncrementStat("StickersReformatted");
            }
            else
            {
                _userSettingsService.IncrementStat("StickersCreated");
            }

            await _bot.DeleteMessage(chatId, progressMessage.Id, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Sticker processing was cancelled for chat {ChatId}, message {MessageId}", chatId, messageId);
            if (progressMessage != null)
            {
                try
                {
                    await _bot.DeleteMessage(chatId, progressMessage.Id, CancellationToken.None);
                }
                catch
                {
                    // Ignore deletion failure on cancellation
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error processing sticker for chat {ChatId}, message {MessageId}", chatId, messageId);

            string errorUserMsg = Localization.Format("ErrorProcessing", settings.Language, ex.Message);
            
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

        string langValueText = settings.Language switch
        {
            BotLanguage.UA => "Українська 🇺🇦",
            BotLanguage.ENG => "English 🇬🇧",
            _ => "Unknown"
        };

        string cornersValueText = settings.Corners switch
        {
            CornerRadius.None => Localization.Get("CornersNone", settings.Language),
            CornerRadius.Small => Localization.Get("CornersSmall", settings.Language),
            CornerRadius.Medium => Localization.Get("CornersMedium", settings.Language),
            CornerRadius.Large => Localization.Get("CornersLarge", settings.Language),
            CornerRadius.Circle => Localization.Get("CornersCircle", settings.Language),
            _ => "Unknown"
        };

        string compModeName = settings.CompressionMode switch
        {
            VideoCompressionMode.Adaptive => "Adaptive",
            VideoCompressionMode.Trim => "Trim",
            VideoCompressionMode.Heavy => "Heavy",
            _ => "Adaptive"
        };
        string compCatName = settings.CompressionCategory == VideoCompressionCategory.UpTo10s ? "10s" : "3s";
        string compSpeedName = settings.Speed switch
        {
            VideoSpeed.Speed1_5x => "1.5x",
            VideoSpeed.Speed2x => "2x",
            _ => "1x"
        };
        string longVideoValueText = $"{compModeName} {compCatName} {compSpeedName}";

        string reformatValueText = settings.ReformatStickers 
            ? Localization.Get("ReformatEnabled", settings.Language) 
            : Localization.Get("ReformatDisabled", settings.Language);

        string removeBgValueText = settings.RemoveGifBackground switch
        {
            GifBackground.None => Localization.Get("BgNone", settings.Language),
            GifBackground.Black => Localization.Get("BgBlack", settings.Language),
            GifBackground.White => Localization.Get("BgWhite", settings.Language),
            _ => "Unknown"
        };

        string effectValueText = settings.Effect switch
        {
            VideoEffect.None => Localization.Get("EffNone", settings.Language),
            VideoEffect.Crossfade => Localization.Get("EffCrossfade", settings.Language),
            VideoEffect.Boomerang => Localization.Get("EffBoomerang", settings.Language),
            VideoEffect.Reverse => Localization.Get("EffReverse", settings.Language),
            VideoEffect.FreezeFrame => Localization.Get("EffFreezeFrame", settings.Language),
            _ => "None"
        };

        string text = Localization.Format(
            "SettingsTitle", 
            settings.Language, 
            langValueText, 
            longVideoValueText, 
            cornersValueText, 
            reformatValueText,
            removeBgValueText,
            effectValueText);

        var keyboard = new InlineKeyboardMarkup(new[]
        {
            new[]
            {
                InlineKeyboardButton.WithCallbackData(Localization.Get("BtnCompression", settings.Language), "set_menu:compression"),
                InlineKeyboardButton.WithCallbackData(Localization.Get("BtnCorners", settings.Language), "set_menu:corners")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(Localization.Get("BtnReformat", settings.Language), "set_menu:reformat"),
                InlineKeyboardButton.WithCallbackData(Localization.Get("BtnLanguage", settings.Language), "set_menu:language")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(Localization.Get("BtnRemoveBg", settings.Language), "set_menu:removebg"),
                InlineKeyboardButton.WithCallbackData(Localization.Get("BtnEffects", settings.Language), "set_menu:effects")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(Localization.Get("BtnResetDefaults", settings.Language), "set_val:reset")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(Localization.Get("BtnClose", settings.Language), "set_close")
            }
        });

        if (editMessageId.HasValue)
        {
            await SafeEditMessageTextAsync(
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

    private async Task SendCompressionSubmenuAsync(long chatId, long userId, int messageId, CancellationToken cancellationToken)
    {
        var settings = _userSettingsService.GetSettings(userId);

        string active3s = settings.CompressionCategory == VideoCompressionCategory.UpTo3s ? " ✅" : "";
        string active10s = settings.CompressionCategory == VideoCompressionCategory.UpTo10s ? " ✅" : "";

        string activeAdaptive = settings.CompressionMode == VideoCompressionMode.Adaptive ? " ✅" : "";
        string activeTrim = settings.CompressionMode == VideoCompressionMode.Trim ? " ✅" : "";
        string activeHeavy = settings.CompressionMode == VideoCompressionMode.Heavy ? " ✅" : "";

        string activeSpeed1 = settings.Speed == VideoSpeed.Speed1x ? " ✅" : "";
        string activeSpeed1_5 = settings.Speed == VideoSpeed.Speed1_5x ? " ✅" : "";
        string activeSpeed2 = settings.Speed == VideoSpeed.Speed2x ? " ✅" : "";

        string compModeName = settings.CompressionMode switch
        {
            VideoCompressionMode.Adaptive => "Adaptive",
            VideoCompressionMode.Trim => "Trim",
            VideoCompressionMode.Heavy => "Heavy",
            _ => "Adaptive"
        };
        string compCatName = settings.CompressionCategory == VideoCompressionCategory.UpTo10s ? "10s" : "3s";
        string compSpeedName = settings.Speed switch
        {
            VideoSpeed.Speed1_5x => "1.5x",
            VideoSpeed.Speed2x => "2x",
            _ => "1x"
        };
        string summary = $"{compModeName} {compCatName} {compSpeedName}";

        string text = Localization.Format("SubCompressionTitle", settings.Language, summary);

        var keyboard = new InlineKeyboardMarkup(new[]
        {
            // Row 1: Category (Duration)
            new[]
            {
                InlineKeyboardButton.WithCallbackData($"{Localization.Get("BtnCmpUpTo3s", settings.Language)}{active3s}", "set_val:cmp_cat:3"),
                InlineKeyboardButton.WithCallbackData($"{Localization.Get("BtnCmpUpTo10s", settings.Language)}{active10s}", "set_val:cmp_cat:10")
            },
            // Rows 2-4: Modes (1 per row for mobile readability)
            new[]
            {
                InlineKeyboardButton.WithCallbackData($"{Localization.Get("BtnCmpModeAdaptive", settings.Language)}{activeAdaptive}", "set_val:cmp_mod:adaptive")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData($"{Localization.Get("BtnCmpModeTrim", settings.Language)}{activeTrim}", "set_val:cmp_mod:trim")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData($"{Localization.Get("BtnCmpModeHeavy", settings.Language)}{activeHeavy}", "set_val:cmp_mod:heavy")
            },
            // Row 5: Speed
            new[]
            {
                InlineKeyboardButton.WithCallbackData($"1x{activeSpeed1}", "set_val:cmp_spd:1"),
                InlineKeyboardButton.WithCallbackData($"1.5x{activeSpeed1_5}", "set_val:cmp_spd:1.5"),
                InlineKeyboardButton.WithCallbackData($"2x{activeSpeed2}", "set_val:cmp_spd:2")
            },
            // Row 6: Back
            new[]
            {
                InlineKeyboardButton.WithCallbackData(Localization.Get("BtnBack", settings.Language), "set_menu:main")
            }
        });

        await SafeEditMessageTextAsync(
            chatId: chatId,
            messageId: messageId,
            text: text,
            parseMode: ParseMode.Markdown,
            replyMarkup: keyboard,
            cancellationToken: cancellationToken
        );
    }

    private async Task SendCornersSubmenuAsync(long chatId, long userId, int messageId, CancellationToken cancellationToken)
    {
        var settings = _userSettingsService.GetSettings(userId);
        string activeNone = settings.Corners == CornerRadius.None ? " ✅" : "";
        string activeSmall = settings.Corners == CornerRadius.Small ? " ✅" : "";
        string activeMedium = settings.Corners == CornerRadius.Medium ? " ✅" : "";
        string activeLarge = settings.Corners == CornerRadius.Large ? " ✅" : "";
        string activeCircle = settings.Corners == CornerRadius.Circle ? " ✅" : "";

        string text = Localization.Get("SubCornersTitle", settings.Language);

        var keyboard = new InlineKeyboardMarkup(new[]
        {
            new[]
            {
                InlineKeyboardButton.WithCallbackData($"{Localization.Get("BtnOptNone", settings.Language)}{activeNone}", "set_val:cor:none"),
                InlineKeyboardButton.WithCallbackData($"{Localization.Get("BtnOptSmall", settings.Language)}{activeSmall}", "set_val:cor:small")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData($"{Localization.Get("BtnOptMedium", settings.Language)}{activeMedium}", "set_val:cor:medium"),
                InlineKeyboardButton.WithCallbackData($"{Localization.Get("BtnOptLarge", settings.Language)}{activeLarge}", "set_val:cor:large")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData($"{Localization.Get("BtnOptCircle", settings.Language)}{activeCircle}", "set_val:cor:circle")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(Localization.Get("BtnBack", settings.Language), "set_menu:main")
            }
        });

        await SafeEditMessageTextAsync(
            chatId: chatId,
            messageId: messageId,
            text: text,
            parseMode: ParseMode.Markdown,
            replyMarkup: keyboard,
            cancellationToken: cancellationToken
        );
    }

    private async Task SendReformatSubmenuAsync(long chatId, long userId, int messageId, CancellationToken cancellationToken)
    {
        var settings = _userSettingsService.GetSettings(userId);
        string activeOn = settings.ReformatStickers ? " ✅" : "";
        string activeOff = !settings.ReformatStickers ? " ✅" : "";

        string text = Localization.Get("SubReformatTitle", settings.Language);

        var keyboard = new InlineKeyboardMarkup(new[]
        {
            new[]
            {
                InlineKeyboardButton.WithCallbackData($"{Localization.Get("BtnOptEnabled", settings.Language)}{activeOn}", "set_val:ref:on"),
                InlineKeyboardButton.WithCallbackData($"{Localization.Get("BtnOptDisabled", settings.Language)}{activeOff}", "set_val:ref:off")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(Localization.Get("BtnBack", settings.Language), "set_menu:main")
            }
        });

        await SafeEditMessageTextAsync(
            chatId: chatId,
            messageId: messageId,
            text: text,
            parseMode: ParseMode.Markdown,
            replyMarkup: keyboard,
            cancellationToken: cancellationToken
        );
    }

    private async Task SendLanguageSubmenuAsync(long chatId, long userId, int messageId, CancellationToken cancellationToken)
    {
        var settings = _userSettingsService.GetSettings(userId);
        string activeUa = settings.Language == BotLanguage.UA ? " ✅" : "";
        string activeEng = settings.Language == BotLanguage.ENG ? " ✅" : "";

        string text = Localization.Get("SubLangTitle", settings.Language);

        var keyboard = new InlineKeyboardMarkup(new[]
        {
            new[]
            {
                InlineKeyboardButton.WithCallbackData($"Українська 🇺🇦{activeUa}", "set_val:lng:ua"),
                InlineKeyboardButton.WithCallbackData($"English 🇬🇧{activeEng}", "set_val:lng:eng")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(Localization.Get("BtnBack", settings.Language), "set_menu:main")
            }
        });

        await SafeEditMessageTextAsync(
            chatId: chatId,
            messageId: messageId,
            text: text,
            parseMode: ParseMode.Markdown,
            replyMarkup: keyboard,
            cancellationToken: cancellationToken
        );
    }

    private async Task SendRemoveBgSubmenuAsync(long chatId, long userId, int messageId, CancellationToken cancellationToken)
    {
        var settings = _userSettingsService.GetSettings(userId);
        string activeNone = settings.RemoveGifBackground == GifBackground.None ? " ✅" : "";
        string activeBlack = settings.RemoveGifBackground == GifBackground.Black ? " ✅" : "";
        string activeWhite = settings.RemoveGifBackground == GifBackground.White ? " ✅" : "";

        string text = Localization.Get("SubRemoveBgTitle", settings.Language);

        var keyboard = new InlineKeyboardMarkup(new[]
        {
            new[]
            {
                InlineKeyboardButton.WithCallbackData($"{Localization.Get("BtnBgNone", settings.Language)}{activeNone}", "set_val:bg:none")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData($"{Localization.Get("BtnBgBlack", settings.Language)}{activeBlack}", "set_val:bg:black"),
                InlineKeyboardButton.WithCallbackData($"{Localization.Get("BtnBgWhite", settings.Language)}{activeWhite}", "set_val:bg:white")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(Localization.Get("BtnBack", settings.Language), "set_menu:main")
            }
        });

        await SafeEditMessageTextAsync(
            chatId: chatId,
            messageId: messageId,
            text: text,
            parseMode: ParseMode.Markdown,
            replyMarkup: keyboard,
            cancellationToken: cancellationToken
        );
    }

    private async Task SendEffectsSubmenuAsync(long chatId, long userId, int messageId, CancellationToken cancellationToken)
    {
        var settings = _userSettingsService.GetSettings(userId);
        string activeNone = settings.Effect == VideoEffect.None ? " ✅" : "";
        string activeCrossfade = settings.Effect == VideoEffect.Crossfade ? " ✅" : "";
        string activeBoomerang = settings.Effect == VideoEffect.Boomerang ? " ✅" : "";
        string activeReverse = settings.Effect == VideoEffect.Reverse ? " ✅" : "";
        string activeFreeze = settings.Effect == VideoEffect.FreezeFrame ? " ✅" : "";

        string text = Localization.Get("SubEffectsTitle", settings.Language);

        var keyboard = new InlineKeyboardMarkup(new[]
        {
            new[]
            {
                InlineKeyboardButton.WithCallbackData($"{Localization.Get("BtnEffNone", settings.Language)}{activeNone}", "set_val:eff:none")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData($"{Localization.Get("BtnEffCrossfade", settings.Language)}{activeCrossfade}", "set_val:eff:crossfade")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData($"{Localization.Get("BtnEffBoomerang", settings.Language)}{activeBoomerang}", "set_val:eff:boomerang")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData($"{Localization.Get("BtnEffReverse", settings.Language)}{activeReverse}", "set_val:eff:reverse")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData($"{Localization.Get("BtnEffFreezeFrame", settings.Language)}{activeFreeze}", "set_val:eff:freeze")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(Localization.Get("BtnBack", settings.Language), "set_menu:main")
            }
        });

        await SafeEditMessageTextAsync(
            chatId: chatId,
            messageId: messageId,
            text: text,
            parseMode: ParseMode.Markdown,
            replyMarkup: keyboard,
            cancellationToken: cancellationToken
        );
    }

    private async Task SafeEditMessageTextAsync(
        ChatId chatId,
        int messageId,
        string text,
        ParseMode parseMode = default,
        InlineKeyboardMarkup? replyMarkup = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await _bot.EditMessageText(
                chatId: chatId,
                messageId: messageId,
                text: text,
                parseMode: parseMode,
                replyMarkup: replyMarkup,
                cancellationToken: cancellationToken
            );
        }
        catch (ApiRequestException ex) when (ex.Message.Contains("message is not modified", StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogDebug("EditMessageText ignored: message content is not modified.");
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

        if (data.StartsWith("delete_whitelist:"))
        {
            if (!IsAdmin(userId))
            {
                await _bot.AnswerCallbackQuery(
                    query.Id, 
                    text: "❌ Only the bot admin can delete users from whitelist.", 
                    showAlert: true,
                    cancellationToken: cancellationToken
                );
                return;
            }

            var parts = data.Split(':');
            if (parts.Length >= 2 && long.TryParse(parts[1], out long targetUid))
            {
                _userSettingsService.UpdateSettings(targetUid, s => s.IsWhitelisted = false);
                await _bot.EditMessageText(
                    chatId: chatId,
                    messageId: messageId,
                    text: $"✅ Removed user `{targetUid}` from whitelist.",
                    cancellationToken: cancellationToken
                );
            }
            await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
            return;
        }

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

        if (data == "set_menu:compression")
        {
            await SendCompressionSubmenuAsync(chatId, userId, messageId, cancellationToken);
            await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
            return;
        }

        if (data == "set_menu:corners")
        {
            await SendCornersSubmenuAsync(chatId, userId, messageId, cancellationToken);
            await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
            return;
        }

        if (data == "set_menu:reformat")
        {
            await SendReformatSubmenuAsync(chatId, userId, messageId, cancellationToken);
            await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
            return;
        }

        if (data == "set_menu:language")
        {
            await SendLanguageSubmenuAsync(chatId, userId, messageId, cancellationToken);
            await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
            return;
        }

        if (data == "set_menu:removebg")
        {
            await SendRemoveBgSubmenuAsync(chatId, userId, messageId, cancellationToken);
            await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
            return;
        }

        if (data == "set_menu:effects")
        {
            await SendEffectsSubmenuAsync(chatId, userId, messageId, cancellationToken);
            await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
            return;
        }

        // Handle value updates
        if (data.StartsWith("set_val:"))
        {
            if (data == "set_val:reset")
            {
                _userSettingsService.ResetSettings(userId, preserveLanguage: true);
                var updatedSettings = _userSettingsService.GetSettings(userId);
                await SendSettingsMenuAsync(chatId, userId, messageId, cancellationToken);
                await _bot.AnswerCallbackQuery(
                    query.Id,
                    text: Localization.Get("ResetSuccessAlert", updatedSettings.Language),
                    showAlert: false,
                    cancellationToken: cancellationToken);
                return;
            }

            var parts = data.Split(':');
            if (parts.Length < 3)
            {
                await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
                return;
            }
            string category = parts[1];
            string value = parts[2];

            _userSettingsService.UpdateSettings(userId, s =>
            {
                if (category == "cmp_cat")
                {
                    s.CompressionCategory = value switch
                    {
                        "10" => VideoCompressionCategory.UpTo10s,
                        _ => VideoCompressionCategory.UpTo3s
                    };
                }
                else if (category == "cmp_mod")
                {
                    s.CompressionMode = value switch
                    {
                        "trim" => VideoCompressionMode.Trim,
                        "heavy" => VideoCompressionMode.Heavy,
                        _ => VideoCompressionMode.Adaptive
                    };
                }
                else if (category == "cmp_spd")
                {
                    s.Speed = value switch
                    {
                        "1.5" => VideoSpeed.Speed1_5x,
                        "2" => VideoSpeed.Speed2x,
                        _ => VideoSpeed.Speed1x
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
                else if (category == "ref")
                {
                    s.ReformatStickers = value switch
                    {
                        "on" => true,
                        "off" => false,
                        _ => s.ReformatStickers
                    };
                }
                else if (category == "lng")
                {
                    s.Language = value switch
                    {
                        "ua" => BotLanguage.UA,
                        "eng" => BotLanguage.ENG,
                        _ => s.Language
                    };
                }
                else if (category == "bg")
                {
                    s.RemoveGifBackground = value switch
                    {
                        "none" => GifBackground.None,
                        "black" => GifBackground.Black,
                        "white" => GifBackground.White,
                        _ => s.RemoveGifBackground
                    };
                }
                else if (category == "eff")
                {
                    s.Effect = value switch
                    {
                        "none" => VideoEffect.None,
                        "crossfade" => VideoEffect.Crossfade,
                        "boomerang" => VideoEffect.Boomerang,
                        "reverse" => VideoEffect.Reverse,
                        "freeze" => VideoEffect.FreezeFrame,
                        _ => s.Effect
                    };
                }
            });

            // Answer callback query first
            await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);

            // Re-render submenu to reflect newly selected option
            switch (category)
            {
                case "cmp_cat":
                case "cmp_mod":
                case "cmp_spd":
                    await SendCompressionSubmenuAsync(chatId, userId, messageId, cancellationToken);
                    break;
                case "cor":
                    await SendCornersSubmenuAsync(chatId, userId, messageId, cancellationToken);
                    break;
                case "ref":
                    await SendReformatSubmenuAsync(chatId, userId, messageId, cancellationToken);
                    break;
                case "lng":
                    await SendLanguageSubmenuAsync(chatId, userId, messageId, cancellationToken);
                    break;
                case "bg":
                    await SendRemoveBgSubmenuAsync(chatId, userId, messageId, cancellationToken);
                    break;
                case "eff":
                    await SendEffectsSubmenuAsync(chatId, userId, messageId, cancellationToken);
                    break;
                default:
                    await SendSettingsMenuAsync(chatId, userId, messageId, cancellationToken);
                    break;
            }
            return;
        }

        await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
    }

    #endregion

    private async Task FetchAndSendOriginalStickerAsync(
        long chatId, 
        int messageId, 
        Sticker sticker, 
        UserSettings settings, 
        CancellationToken cancellationToken)
    {
        Message? progressMessage = null;
        string? tempPath = null;

        try
        {
            _userSettingsService.IncrementStat("MediaReceived");

            progressMessage = await _bot.SendMessage(
                chatId: chatId,
                text: Localization.Get("Processing", settings.Language),
                replyParameters: new ReplyParameters { MessageId = messageId },
                cancellationToken: cancellationToken
            );

            // Limit concurrent processing globally using Semaphore
            _logger.LogInformation("Chat {ChatId} waiting for processing slot...", chatId);
            await _ffmpegSemaphore.WaitAsync(cancellationToken);
            _logger.LogInformation("Chat {ChatId} acquired processing slot. Starting sticker extraction.", chatId);

            try
            {
                var file = await _bot.GetFile(sticker.FileId, cancellationToken);
                if (string.IsNullOrEmpty(file.FilePath))
                {
                    throw new Exception(Localization.Get("ErrorDownloadPath", settings.Language));
                }

                if (file.FileSize.HasValue)
                {
                    _userSettingsService.IncrementStat("ProcessedBytes", file.FileSize.Value);
                }

                var tempDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "temp");
                Directory.CreateDirectory(tempDir);

                string fileExtension = sticker.IsVideo ? ".webm" : (sticker.IsAnimated ? ".tgs" : ".webp");
                string fileName = $"sticker{fileExtension}";
                tempPath = Path.Combine(tempDir, $"{Guid.NewGuid()}{fileExtension}");

                using (var inputFs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    await _bot.DownloadFile(file.FilePath, inputFs, cancellationToken);
                }

                if (sticker.IsVideo)
                {
                    using (var outputFs = new FileStream(tempPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        await _bot.SendVideo(
                            chatId: chatId,
                            video: InputFile.FromStream(outputFs, fileName),
                            replyParameters: new ReplyParameters { MessageId = messageId },
                            cancellationToken: cancellationToken
                        );
                    }
                    _logger.LogInformation("Sticker was sent back in .webm format to chat {ChatId}, message {MessageId}", chatId, messageId);
                }
                else if (sticker.IsAnimated)
                {
                    using (var outputFs = new FileStream(tempPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        await _bot.SendDocument(
                            chatId: chatId,
                            document: InputFile.FromStream(outputFs, fileName),
                            replyParameters: new ReplyParameters { MessageId = messageId },
                            cancellationToken: cancellationToken
                        );
                    }
                    _logger.LogInformation("Sticker was sent back in .tgs format to chat {ChatId}, message {MessageId}", chatId, messageId);
                }
                else
                {
                    // Static webp sticker -> convert to png and send as photo
                    string tempPngPath = Path.Combine(tempDir, $"{Guid.NewGuid()}.png");
                    try
                    {
                        await _ffmpegService.ConvertToPngAsync(tempPath, tempPngPath, cancellationToken);
                        using (var pngFs = new FileStream(tempPngPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                        {
                            await _bot.SendDocument(
                                chatId: chatId,
                                document: InputFile.FromStream(pngFs, "photo.png"),
                                replyParameters: new ReplyParameters { MessageId = messageId },
                                cancellationToken: cancellationToken
                            );
                        }
                        _logger.LogInformation("Sticker was sent back in .png format to chat {ChatId}, message {MessageId}", chatId, messageId);
                    }
                    finally
                    {
                        TryDeleteFile(tempPngPath);
                    }
                }
            }
            finally
            {
                _ffmpegSemaphore.Release();
                _logger.LogInformation("Chat {ChatId} released processing slot.", chatId);
            }

            _userSettingsService.IncrementStat("StickersReformatted");
            await _bot.DeleteMessage(chatId, progressMessage.Id, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Fetching original sticker was cancelled for chat {ChatId}, message {MessageId}", chatId, messageId);
            if (progressMessage != null)
            {
                try
                {
                    await _bot.DeleteMessage(chatId, progressMessage.Id, CancellationToken.None);
                }
                catch
                {
                    // Ignore deletion failure on cancellation
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error fetching original sticker for chat {ChatId}, message {MessageId}", chatId, messageId);

            string errorUserMsg = Localization.Format("ErrorProcessing", settings.Language, ex.Message);
            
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
            TryDeleteFile(tempPath);
        }
    }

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

    private async Task SendInstructionsAsync(long chatId, BotLanguage language, CancellationToken cancellationToken)
    {
        string instructions = Localization.Get("Welcome", language);
        await _bot.SendMessage(
            chatId: chatId,
            text: instructions,
            parseMode: ParseMode.Markdown,
            cancellationToken: cancellationToken
        );
    }

    private bool IsAdmin(long userId)
    {
        if (userId <= 0 || string.IsNullOrWhiteSpace(_botSettings.AdminId))
            return false;

        if (long.TryParse(_botSettings.AdminId, out long adminIdVal))
            return userId == adminIdVal;

        return _botSettings.AdminId.Equals(userId.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    public void CleanupIdleQueues()
    {
        int count = 0;
        foreach (var (userId, queue) in _userQueues)
        {
            if (queue.TryDetach())
            {
                if (_userQueues.TryRemove(new KeyValuePair<long, UserMediaQueue>(userId, queue)))
                {
                    count++;
                }
            }
        }
        if (count > 0)
        {
            _logger.LogInformation("Cleaned up {Count} idle user media queues.", count);
        }
    }

    public Task HandleErrorAsync(Exception exception, CancellationToken cancellationToken)
    {
        _logger.LogError(exception, "Unhandled error in update receiver loop.");
        return Task.CompletedTask;
    }
}

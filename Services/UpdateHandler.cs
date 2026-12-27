using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Hosting;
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
    private readonly BotSettings _botSettings;

    // Limit concurrent FFmpeg / media processing processes to protect CPU from overload
    private readonly SemaphoreSlim _ffmpegSemaphore;
    private readonly SemaphoreSlim _upscaleSemaphore;
    private readonly FFmpegService _ffmpegService;
    private readonly ImageUpscalerService _upscalerService;
    private readonly ILogger<UpdateHandler> _logger;

    // Per-user sequential media processing queues (rate limiting)
    private readonly ConcurrentDictionary<long, UserMediaQueue> _userQueues = new();
    private readonly UserSettingsService _userSettingsService;
    private readonly StickerPackManagerService _packManager;
    private readonly IHostEnvironment _hostEnvironment;

    public UpdateHandler(
        ITelegramBotClient bot,
        FFmpegService ffmpegService,
        ImageUpscalerService upscalerService,
        UserSettingsService userSettingsService,
        StickerPackManagerService packManager,
        IOptions<BotSettings> botSettings,
        IHostEnvironment hostEnvironment,
        ILogger<UpdateHandler> logger)
    {
        _bot = bot;
        _ffmpegService = ffmpegService;
        _upscalerService = upscalerService;
        _userSettingsService = userSettingsService;
        _packManager = packManager;
        _botSettings = botSettings.Value;
        _hostEnvironment = hostEnvironment;
        _logger = logger;

        var maxEncodes = _botSettings.MaxConcurrentEncodes > 0 ? _botSettings.MaxConcurrentEncodes : 2;
        var maxUpscales = _botSettings.MaxConcurrentUpscales > 0 ? _botSettings.MaxConcurrentUpscales : 1;

        _ffmpegSemaphore = new SemaphoreSlim(maxEncodes, maxEncodes);
        _upscaleSemaphore = new SemaphoreSlim(maxUpscales, maxUpscales);
    }

    public async Task HandleUpdateAsync(Update update, CancellationToken cancellationToken)
    {
        // Handle Channel membership updates (when bot is added to a stats channel)
        if (update.MyChatMember is { } myChatMember)
        {
            await _packManager.HandleMyChatMemberAsync(myChatMember, cancellationToken);
            return;
        }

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
        if (userId <= 0)
            return;

        // Startup/Offline message filtering: Ignore messages older than configured limit (0 means no limit)
        if (_botSettings.OfflineMessageLimitMinutes > 0)
        {
            var messageAge = DateTime.UtcNow - message.Date.ToUniversalTime();

            if (messageAge > TimeSpan.FromMinutes(_botSettings.OfflineMessageLimitMinutes))
            {
                _logger.LogInformation(
                    "Discarded offline update {UpdateId} from chat {ChatId} because it is older than {Limit} minutes ({AgeMinutes:F1}m).",
                    update.Id, chatId, _botSettings.OfflineMessageLimitMinutes, messageAge.TotalMinutes);

                return;
            }
        }

        _logger.LogInformation("Received message '{MessageType}' from chat {ChatId}", message.Type, chatId);

        // Retrieve user settings
        var settings = _userSettingsService.GetSettings(userId);

        // Save username map
        if (message.From is { } from && !string.IsNullOrEmpty(from.Username))
            _userSettingsService.SaveUsernameMap(from.Username, from.Id);

        // Determine if user is admin
        var isAdmin = IsAdmin(userId);

        // Handle text commands
        if (message.Text is { } text)
        {
            if (text.StartsWith("/start"))
            {
                await SendInstructionsAsync(chatId, settings.LanguageCode, cancellationToken);

                return;
            }

            if (IsStickerCommand(text))
            {
                await HandleStickerCommandAsync(message, settings, cancellationToken);
                return;
            }

            if (IsUpscaleCommand(text))
            {
                await HandleUpscaleCommandAsync(message, settings, cancellationToken);
                return;
            }

            if (text.StartsWith("/packs"))
            {
                if (userId > 0) await _packManager.SendPacksMenuAsync(chatId, userId, null, cancellationToken);
                return;
            }

            if (text.StartsWith("/addpack"))
            {
                if (userId > 0) await _packManager.StartAddPackWizardAsync(chatId, userId, cancellationToken);
                return;
            }

            if (text.StartsWith("/packhistory"))
            {
                if (userId > 0) await _packManager.HandlePackHistoryCommandAsync(message, cancellationToken);
                return;
            }

            if (text.StartsWith("/settings"))
            {
                if (userId > 0)
                {
                    if (settings.WorkMode == BotWorkMode.Upscale)
                        await SendUpscaleMenuAsync(chatId, userId, null, cancellationToken, replyToMessageId: message.Id, ownerUserId: userId);
                    else
                        await SendSettingsMenuAsync(chatId, userId, null, cancellationToken, replyToMessageId: message.Id, ownerUserId: userId);
                }
                return;
            }

            if (text.StartsWith("/language"))
            {
                if (userId > 0)
                {
                    await SendLanguageMenuAsync(chatId, userId, null, cancellationToken, replyToMessageId: message.Id, ownerUserId: userId, isStandalone: true);
                }
                return;
            }

            if (text.StartsWith("/cancel"))
            {
                var userQueue = userId > 0 && _userQueues.TryGetValue(userId, out var q) ? q : null;
                var queueCancelled = userQueue != null && userQueue.CancelActiveAndPending();
                var sessionCancelled = userId > 0 && _packManager.CancelActiveSession(userId);

                var responseKey = (queueCancelled, sessionCancelled) switch
                {
                    (true, true) => "CancelQueueAndSession",
                    (true, false) => "CancelQueueOnly",
                    (false, true) => "CancelSessionOnly",
                    _ => "CancelNothing"
                };

                await _bot.SendMessage(
                    chatId,
                    Localization.Get(responseKey, settings.LanguageCode),
                    replyParameters: new ReplyParameters { MessageId = message.Id },
                    cancellationToken: cancellationToken
                );

                return;
            }

            if (text.StartsWith("/stats"))
            {
                var stats = _userSettingsService.GetGlobalStats();
                var mediaReceived = stats["MediaReceived"];
                var stickersCreated = stats["StickersCreated"];
                var stickersReformatted = stats["StickersReformatted"];
                var imagesUpscaled = stats.GetValueOrDefault("ImagesUpscaled");
                var bytes = stats["ProcessedBytes"];

                string volumeText;

                var mb = bytes / (1024.0 * 1024.0);

                if (mb >= 1024.0 * 1024.0)
                    volumeText = $"{mb / (1024.0 * 1024.0):F2} TB";

                else if (mb >= 1024.0)
                    volumeText = $"{mb / 1024.0:F2} GB";

                else
                    volumeText = $"{mb:F2} MB";

                var statsText = Localization.Format(
                    "StatsSummary",
                    settings.LanguageCode,
                    mediaReceived,
                    stickersCreated,
                    stickersReformatted,
                    imagesUpscaled,
                    StickerStatsFormatter.EscapeHtml(volumeText));

                await _bot.SendMessage(
                    chatId,
                    statsText,
                    ParseMode.Html,
                    new ReplyParameters { MessageId = message.Id },
                    cancellationToken: cancellationToken
                );

                return;
            }

            if (text.StartsWith("/status") || text.StartsWith("/health") || text.StartsWith("/check"))
            {
                if (!isAdmin) return;

                var activeUsers = 0;

                foreach (var q in _userQueues.Values)
                    if (q.IsActive)
                        activeUsers++;

                var maxUpscales = _botSettings.MaxConcurrentUpscales > 0 ? _botSettings.MaxConcurrentUpscales : 1;
                var engineLabel = _upscalerService.IsAiEngineAvailable
                    ? "Real-ESRGAN (Vulkan)"
                    : "FFmpeg (Lanczos Fallback)";

                var statusText = $"🏥 <b>Bot Status (Health Check)</b>\n\n" +
                                 $"• <b>Status:</b> Healthy\n" +
                                 $"• <b>Active Users in Queue:</b> {activeUsers}\n" +
                                 $"• <b>FFmpeg Semaphore Slots:</b> {_ffmpegSemaphore.CurrentCount} / {_botSettings.MaxConcurrentEncodes} available\n" +
                                 $"• <b>Upscale Semaphore Slots:</b> {_upscaleSemaphore.CurrentCount} / {maxUpscales} available\n" +
                                 $"• <b>Upscaler Engine:</b> <code>{StickerStatsFormatter.EscapeHtml(engineLabel)}</code>\n" +
                                 $"• <b>Max User Queue Limit:</b> {(_botSettings.MaxUserQueueLimit > 0 ? _botSettings.MaxUserQueueLimit : 2)}\n" +
                                 $"• <b>Process Timeout:</b> {(_botSettings.ProcessTimeoutSeconds > 0 ? _botSettings.ProcessTimeoutSeconds : 60)}s\n" +
                                 $"• <b>Memory Usage:</b> {GC.GetTotalMemory(false) / (1024.0 * 1024.0):F2} MB";

                await _bot.SendMessage(
                    chatId,
                    statusText,
                    ParseMode.Html,
                    new ReplyParameters { MessageId = message.Id },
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
                            chatId,
                            "⚪ Whitelist is currently empty.",
                            replyParameters: new ReplyParameters { MessageId = message.Id },
                            cancellationToken: cancellationToken
                        );
                    }

                    else
                    {
                        var listText = "📝 <b>Whitelisted Users:</b>\n\n" + string.Join("\n", whitelisted.Select(u =>
                            $"- <code>{u.UserId}</code>" + (string.IsNullOrEmpty(u.Username) ? "" : $" (@{StickerStatsFormatter.EscapeHtml(u.Username)})")));

                        await _bot.SendMessage(
                            chatId,
                            listText,
                            ParseMode.Html,
                            new ReplyParameters { MessageId = message.Id },
                            cancellationToken: cancellationToken
                        );
                    }

                    return;
                }

                var targetArg = parts[1];
                long? targetUserId = null;

                if (long.TryParse(targetArg, out var idVal))
                    targetUserId = idVal;
                else if (targetArg.StartsWith("@")) targetUserId = _userSettingsService.GetUserIdByUsername(targetArg);

                if (!targetUserId.HasValue)
                {
                    var safeTargetArg = StickerStatsFormatter.EscapeHtml(targetArg);
                    await _bot.SendMessage(
                        chatId,
                        $"❌ Could not resolve target user <code>{safeTargetArg}</code>. The user must have messaged the bot first.",
                        ParseMode.Html,
                        new ReplyParameters { MessageId = message.Id },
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
                            InlineKeyboardButton.WithCallbackData("Delete from Whitelist",
                                $"delete_whitelist:{targetUserId.Value}")
                        }
                    });

                    await _bot.SendMessage(
                        chatId,
                        $"ℹ️ User <code>{targetUserId.Value}</code> is already in the whitelist.",
                        ParseMode.Html,
                        replyMarkup: inlineKeyboard,
                        replyParameters: new ReplyParameters { MessageId = message.Id },
                        cancellationToken: cancellationToken
                    );
                }
                else
                {
                    _userSettingsService.UpdateSettings(targetUserId.Value, s => s.IsWhitelisted = true);

                    await _bot.SendMessage(
                        chatId,
                        $"✅ Added user <code>{targetUserId.Value}</code> to whitelist.",
                        ParseMode.Html,
                        new ReplyParameters { MessageId = message.Id },
                        cancellationToken: cancellationToken
                    );
                }

                return;
            }
        }

        // Check caption commands (e.g. /sticker or /upscale sent as media caption)
        if (message.Caption is { } caption)
        {
            if (IsStickerCommand(caption))
            {
                await HandleStickerCommandAsync(message, settings, cancellationToken);
                return;
            }

            if (IsUpscaleCommand(caption))
            {
                await HandleUpscaleCommandAsync(message, settings, cancellationToken);
                return;
            }
        }

        // Check if user has an active add-pack session
        if (await _packManager.HandleAddPackInputAsync(message, cancellationToken))
            return;

        // Check if message is a forwarded stats message from @Stickers (or manual /setstats)
        if (await _packManager.HandleStickersStatsMessageAsync(message, cancellationToken))
            return;

        // Only auto-process direct media in private chats from valid users.
        // In group chats, media is only processed when explicitly triggered via the /sticker command.
        if (message.Chat.Type != ChatType.Private || userId <= 0)
            return;

        var isUpscaleMode = settings.WorkMode == BotWorkMode.Upscale;
        var media = isUpscaleMode ? ExtractImageForUpscale(message) : ExtractMedia(message, settings);
        if (media == null)
        {
            if (isUpscaleMode && HasMedia(message))
            {
                var switchKeyboard = new InlineKeyboardMarkup(new[]
                {
                    new[]
                    {
                        InlineKeyboardButton.WithCallbackData(
                            Localization.Get("BtnSwitchToStickers", settings.LanguageCode),
                            $"ups_mode:sticker:{userId}")
                    }
                });
                await _bot.SendMessage(
                    chatId,
                    Localization.Get("UpscaleImagesOnlyWarning", settings.LanguageCode),
                    replyMarkup: switchKeyboard,
                    replyParameters: new ReplyParameters { MessageId = message.Id },
                    cancellationToken: cancellationToken
                );
                return;
            }

            await _bot.SendMessage(
                chatId,
                Localization.Get("FallbackPrompt", settings.LanguageCode),
                replyParameters: new ReplyParameters { MessageId = message.Id },
                cancellationToken: cancellationToken
            );
            return;
        }

        if (media.IsAnimatedSticker)
        {
            await _bot.SendMessage(
                chatId,
                Localization.Get("AnimatedStickerWarning", settings.LanguageCode),
                replyParameters: new ReplyParameters { MessageId = message.Id },
                cancellationToken: cancellationToken
            );
            return;
        }

        // Check file size limit (20 MB)
        if (media.FileSize.HasValue && media.FileSize.Value > 20 * 1024 * 1024)
        {
            await _bot.SendMessage(
                chatId,
                Localization.Get("ErrorFileTooLarge", settings.LanguageCode),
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
            FileId = media.FileId,
            IsPhoto = media.IsPhoto,
            Extension = media.Extension,
            Settings = settings,
            CancellationToken = cancellationToken,
            RawSticker = media.RawSticker,
            IsUpscaleRequest = isUpscaleMode
        };

        await EnqueueMediaItemAsync(userId, queueItem, settings, cancellationToken);
    }

    private async Task EnqueueMediaItemAsync(long userId, QueueItem queueItem, UserSettings settings,
        CancellationToken cancellationToken)
    {
        var isFull = false;
        var maxUserQueue = _botSettings.MaxUserQueueLimit > 0 ? _botSettings.MaxUserQueueLimit : 2;

        while (true)
        {
            var queue = _userQueues.GetOrAdd(userId, uid => new UserMediaQueue(async (item, token) =>
            {
                try
                {
                    if (item.IsUpscaleRequest)
                        await ProcessImageUpscaleAsync(item.ChatId, item.UserId, item.MessageId, item.FileId,
                            item.Extension, item.Settings, token);
                    else if (item.RawSticker != null)
                        await FetchAndSendOriginalStickerAsync(item.ChatId, item.MessageId, item.RawSticker,
                            item.Settings, token);
                    else
                        await ProcessMediaToStickerAsync(item.ChatId, item.UserId, item.MessageId, item.FileId,
                            item.IsPhoto, item.Extension, item.Settings, token);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error processing queued item for user {UserId}", item.UserId);
                }
            }, () =>
            {
                // Clean up idle queue to prevent memory leak
                if (_userQueues.TryGetValue(userId, out var currentQueue) && currentQueue.TryDetach())
                    _userQueues.TryRemove(new KeyValuePair<long, UserMediaQueue>(userId, currentQueue));
            }));

            if (queue.TryEnqueue(queueItem, settings.IsWhitelisted, maxUserQueue, out isFull)) break;
        }

        if (isFull)
            await _bot.SendMessage(
                queueItem.ChatId,
                Localization.Get("QueueFull", settings.LanguageCode),
                replyParameters: new ReplyParameters { MessageId = queueItem.MessageId },
                cancellationToken: cancellationToken
            );
    }

    private bool ShouldSendDevSummary()
    {
#if DEBUG
        const bool isDebugBuild = true;
#else
        const bool isDebugBuild = false;
#endif
        return ProcessingSummaryFormatter.ShouldSendSummary(
            _botSettings.DevProcessingSummary,
            isDebugBuild,
            _hostEnvironment.IsDevelopment());
    }

    private async Task SendDevSummaryReplyAsync(long chatId, int replyToMessageId, string devSummaryHtml,
        CancellationToken cancellationToken)
    {
        try
        {
            await _bot.SendMessage(
                chatId,
                devSummaryHtml,
                ParseMode.Html,
                replyParameters: new ReplyParameters { MessageId = replyToMessageId },
                cancellationToken: cancellationToken
            );
        }
        catch (Exception devEx)
        {
            _logger.LogWarning(devEx, "Failed to send dev processing summary for chat {ChatId}.", chatId);
        }
    }

    private async Task ProcessImageUpscaleAsync(
        long chatId,
        long userId,
        int messageId,
        string fileId,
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
                chatId,
                Localization.Get("UpscaleProcessing", settings.LanguageCode),
                replyParameters: new ReplyParameters { MessageId = messageId },
                cancellationToken: cancellationToken
            );

            var file = await _bot.GetFile(fileId, cancellationToken);
            if (string.IsNullOrEmpty(file.FilePath))
                throw new Exception(Localization.Get("ErrorDownloadPath", settings.LanguageCode));

            if (file.FileSize.HasValue)
                _userSettingsService.IncrementStat("ProcessedBytes", file.FileSize.Value);

            var tempDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "temp");
            Directory.CreateDirectory(tempDir);

            tempInputPath = Path.Combine(tempDir, $"{Guid.NewGuid()}{extension}");
            var outputBasePath = Path.Combine(tempDir, $"{Guid.NewGuid()}_upscaled");

            using (var inputFs = new FileStream(tempInputPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await _bot.DownloadFile(file.FilePath, inputFs, cancellationToken);
            }

            _logger.LogInformation("Chat {ChatId} (user {UserId}) waiting for Upscale slot...", chatId, userId);
            await _upscaleSemaphore.WaitAsync(cancellationToken);
            _logger.LogInformation("Chat {ChatId} acquired Upscale slot. Starting upscale.", chatId);

            UpscaleResult result;
            var sw = Stopwatch.StartNew();
            try
            {
                result = await _upscalerService.UpscaleImageAsync(
                    tempInputPath,
                    outputBasePath,
                    settings.UpscaleScale,
                    settings.UpscaleModel,
                    settings.UpscaleDenoise,
                    settings.UpscaleSharpen,
                    settings.UpscaleFormat,
                    cancellationToken);
                sw.Stop();
                tempOutputPath = result.OutputPath;
            }
            finally
            {
                _upscaleSemaphore.Release();
                _logger.LogInformation("Chat {ChatId} released Upscale slot.", chatId);
            }

            string? devSummaryHtml = null;
            if (ShouldSendDevSummary())
            {
                var inputBytes = File.Exists(tempInputPath) ? new FileInfo(tempInputPath).Length : 0L;
                devSummaryHtml = ProcessingSummaryFormatter.FormatUpscaleHtml(new UpscaleSummaryInfo(
                    extension,
                    result.EngineName,
                    inputBytes,
                    result.OutputBytes,
                    result.InputWidth,
                    result.InputHeight,
                    result.OutputWidth,
                    result.OutputHeight,
                    result.OutputExtension,
                    sw.Elapsed,
                    settings));
            }

            using (var outFs = new FileStream(result.OutputPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                await _bot.SendDocument(
                    chatId,
                    InputFile.FromStream(outFs, $"upscaled{result.OutputExtension}"),
                    caption: devSummaryHtml,
                    parseMode: devSummaryHtml != null ? ParseMode.Html : ParseMode.None,
                    replyParameters: new ReplyParameters { MessageId = messageId },
                    disableContentTypeDetection: true,
                    cancellationToken: cancellationToken
                );
            }

            _userSettingsService.IncrementStat("ImagesUpscaled");
            await _bot.DeleteMessage(chatId, progressMessage.Id, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Image upscale cancelled for chat {ChatId}, message {MessageId}", chatId, messageId);
            if (progressMessage != null)
            {
                try { await _bot.DeleteMessage(chatId, progressMessage.Id, CancellationToken.None); } catch { }
            }
        }
        catch (UpscaleInputTooLargeException tooLargeEx)
        {
            var msg = Localization.Format("UpscaleInputTooLarge", settings.LanguageCode,
                tooLargeEx.Width, tooLargeEx.Height, tooLargeEx.MaxDimension);
            if (progressMessage != null)
            {
                try { await _bot.EditMessageText(chatId, progressMessage.Id, msg, cancellationToken: cancellationToken); } catch { }
            }
            else
            {
                await _bot.SendMessage(chatId, msg, replyParameters: new ReplyParameters { MessageId = messageId }, cancellationToken: cancellationToken);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error upscaling image for chat {ChatId}, message {MessageId}", chatId, messageId);
            var errorUserMsg = Localization.Format("ErrorProcessing", settings.LanguageCode, ex.Message);
            if (progressMessage != null)
            {
                try { await _bot.EditMessageText(chatId, progressMessage.Id, errorUserMsg, cancellationToken: cancellationToken); } catch { }
            }
            else
            {
                await _bot.SendMessage(chatId, errorUserMsg, replyParameters: new ReplyParameters { MessageId = messageId }, cancellationToken: cancellationToken);
            }
        }
        finally
        {
            TryDeleteFile(tempInputPath);
            TryDeleteFile(tempOutputPath);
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
        string? tempPngOutputPath = null;

        try
        {
            _userSettingsService.IncrementStat("MediaReceived");

            progressMessage = await _bot.SendMessage(
                chatId,
                Localization.Get("Processing", settings.LanguageCode),
                replyParameters: new ReplyParameters { MessageId = messageId },
                cancellationToken: cancellationToken
            );

            var file = await _bot.GetFile(fileId, cancellationToken);

            if (string.IsNullOrEmpty(file.FilePath))
                throw new Exception(Localization.Get("ErrorDownloadPath", settings.LanguageCode));

            if (file.FileSize.HasValue) _userSettingsService.IncrementStat("ProcessedBytes", file.FileSize.Value);

            var tempDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "temp");

            Directory.CreateDirectory(tempDir);

            var outputStaticWebp = isPhoto && settings.StaticImageAsWebp;
            var outputGif = !isPhoto && settings.VideoFormat == VideoOutputFormat.Gif;
            var needSticker = !outputStaticWebp || settings.WebpDelivery is StaticWebpDelivery.Sticker or StaticWebpDelivery.Both;
            var needPngDoc = outputStaticWebp && settings.WebpDelivery is StaticWebpDelivery.Document or StaticWebpDelivery.Both;
            var outputExtension = outputStaticWebp
                ? ".webp"
                : outputGif
                    ? ".gif"
                    : ".webm";
            var outputFileName = outputStaticWebp
                ? "sticker.webp"
                : outputGif
                    ? "animation.gif"
                    : "sticker.webm";

            tempInputPath = Path.Combine(tempDir, $"{Guid.NewGuid()}{extension}");
            tempOutputPath = Path.Combine(tempDir, $"{Guid.NewGuid()}{outputExtension}");
            if (needPngDoc)
            {
                tempPngOutputPath = Path.Combine(tempDir, $"{Guid.NewGuid()}.png");
            }

            using (var inputFs = new FileStream(tempInputPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await _bot.DownloadFile(file.FilePath, inputFs, cancellationToken);
            }

            // Limit concurrent encodes globally using Semaphore
            _logger.LogInformation("Chat {ChatId} waiting for FFmpeg queue slot...", chatId);
            await _ffmpegSemaphore.WaitAsync(cancellationToken);
            _logger.LogInformation("Chat {ChatId} acquired FFmpeg slot. Starting encode.", chatId);

            var encodeStopwatch = Stopwatch.StartNew();
            try
            {
                if (outputStaticWebp)
                {
                    if (needPngDoc && needSticker)
                    {
                        await _ffmpegService.ConvertToStaticPngFileAsync(
                            tempInputPath,
                            tempPngOutputPath!,
                            settings.Corners,
                            settings.RemoveGifBackground,
                            settings.StaticWebpAutoTrim,
                            cancellationToken,
                            settings.ChromaTolerance,
                            settings.AspectRatio);
                        await _ffmpegService.EncodeStaticWebpFromPngAsync(
                            tempPngOutputPath!,
                            tempOutputPath,
                            cancellationToken);
                    }
                    else if (needPngDoc)
                    {
                        await _ffmpegService.ConvertToStaticPngFileAsync(
                            tempInputPath,
                            tempPngOutputPath!,
                            settings.Corners,
                            settings.RemoveGifBackground,
                            settings.StaticWebpAutoTrim,
                            cancellationToken,
                            settings.ChromaTolerance,
                            settings.AspectRatio);
                    }
                    else
                    {
                        await _ffmpegService.ConvertToStaticWebpStickerAsync(
                            tempInputPath,
                            tempOutputPath,
                            settings.Corners,
                            settings.RemoveGifBackground,
                            settings.StaticWebpAutoTrim,
                            cancellationToken,
                            settings.ChromaTolerance,
                            settings.AspectRatio);
                    }
                }
                else if (outputGif)
                {
                    await _ffmpegService.ConvertToGifAsync(
                        tempInputPath,
                        tempOutputPath,
                        settings.CompressionCategory,
                        settings.Speed,
                        settings.Corners,
                        settings.RemoveGifBackground,
                        settings.ChromaTolerance,
                        settings.Effect,
                        cancellationToken,
                        settings.AspectRatio);
                }
                else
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
                        cancellationToken,
                        settings.ChromaTolerance,
                        settings.AspectRatio);
                }

                encodeStopwatch.Stop();
            }
            finally
            {
                // Release the slot immediately after encoding finishes
                _ffmpegSemaphore.Release();
                _logger.LogInformation("Chat {ChatId} released FFmpeg slot.", chatId);
            }

            string? devSummaryHtml = null;
            if (ShouldSendDevSummary())
            {
                var inputBytes = File.Exists(tempInputPath) ? new FileInfo(tempInputPath).Length : 0L;
                string outputLabel;
                string primaryPath;
                string? secondaryPath = null;

                if (outputStaticWebp && needSticker && needPngDoc)
                {
                    outputLabel = "Sticker (WebP) + PNG";
                    primaryPath = tempOutputPath;
                    secondaryPath = tempPngOutputPath!;
                }
                else if (outputStaticWebp && needPngDoc)
                {
                    outputLabel = "PNG File";
                    primaryPath = tempPngOutputPath!;
                }
                else if (outputStaticWebp)
                {
                    outputLabel = "Sticker (WebP)";
                    primaryPath = tempOutputPath;
                }
                else if (outputGif)
                {
                    outputLabel = "GIF";
                    primaryPath = tempOutputPath;
                }
                else
                {
                    outputLabel = "Video Sticker (WebM)";
                    primaryPath = tempOutputPath;
                }

                var primaryBytes = File.Exists(primaryPath) ? new FileInfo(primaryPath).Length : 0L;
                long? secondaryBytes = secondaryPath != null && File.Exists(secondaryPath)
                    ? new FileInfo(secondaryPath).Length
                    : null;
                var dims = await _ffmpegService.GetMediaDimensionsAsync(primaryPath, cancellationToken);

                devSummaryHtml = ProcessingSummaryFormatter.FormatHtml(new ProcessingSummaryInfo(
                    extension,
                    isPhoto,
                    outputLabel,
                    inputBytes,
                    primaryBytes,
                    secondaryBytes,
                    dims?.Width,
                    dims?.Height,
                    encodeStopwatch.Elapsed,
                    settings,
                    outputStaticWebp,
                    outputGif));
            }

            if (outputStaticWebp)
            {
                if (needSticker)
                {
                    using var outputFs = new FileStream(tempOutputPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                    var sentSticker = await _bot.SendSticker(
                        chatId,
                        InputFile.FromStream(outputFs, "sticker.webp"),
                        new ReplyParameters { MessageId = messageId },
                        cancellationToken: cancellationToken
                    );

                    if (devSummaryHtml != null && !needPngDoc)
                    {
                        await SendDevSummaryReplyAsync(chatId, sentSticker.Id, devSummaryHtml, cancellationToken);
                    }
                }

                if (needPngDoc)
                {
                    using var docFs = new FileStream(tempPngOutputPath!, FileMode.Open, FileAccess.Read, FileShare.Read);
                    await _bot.SendDocument(
                        chatId,
                        InputFile.FromStream(docFs, "sticker.png"),
                        caption: devSummaryHtml,
                        parseMode: devSummaryHtml != null ? ParseMode.Html : ParseMode.None,
                        replyParameters: new ReplyParameters { MessageId = messageId },
                        cancellationToken: cancellationToken
                    );
                }
            }
            else if (outputGif)
            {
                using var outputFs = new FileStream(tempOutputPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                await _bot.SendDocument(
                    chatId,
                    InputFile.FromStream(outputFs, outputFileName),
                    caption: devSummaryHtml,
                    parseMode: devSummaryHtml != null ? ParseMode.Html : ParseMode.None,
                    replyParameters: new ReplyParameters { MessageId = messageId },
                    disableContentTypeDetection: true,
                    cancellationToken: cancellationToken
                );
            }
            else
            {
                // Send WebM as sticker
                using var outputFs = new FileStream(tempOutputPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                var sentSticker = await _bot.SendSticker(
                    chatId,
                    InputFile.FromStream(outputFs, outputFileName),
                    new ReplyParameters { MessageId = messageId },
                    cancellationToken: cancellationToken
                );

                if (devSummaryHtml != null)
                {
                    await SendDevSummaryReplyAsync(chatId, sentSticker.Id, devSummaryHtml, cancellationToken);
                }
            }

            _logger.LogInformation("Sticker was sent back in {OutputExtension} format to chat {ChatId}, message {MessageId}",
                outputExtension, chatId, messageId);

            if (extension == ".webm" || extension == ".webp" || extension == ".tgs")
                _userSettingsService.IncrementStat("StickersReformatted");
            else
                _userSettingsService.IncrementStat("StickersCreated");

            await _bot.DeleteMessage(chatId, progressMessage.Id, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Sticker processing was cancelled for chat {ChatId}, message {MessageId}", chatId,
                messageId);

            if (progressMessage != null)
                try
                {
                    await _bot.DeleteMessage(chatId, progressMessage.Id, CancellationToken.None);
                }
                catch
                {
                    // Ignore deletion failure on cancellation
                }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error processing sticker for chat {ChatId}, message {MessageId}", chatId, messageId);

            var errorUserMsg = Localization.Format("ErrorProcessing", settings.LanguageCode, ex.Message);

            if (progressMessage != null)
                try
                {
                    await _bot.EditMessageText(
                        chatId,
                        progressMessage.Id,
                        errorUserMsg,
                        cancellationToken: cancellationToken
                    );
                }
                catch (Exception editEx)
                {
                    _logger.LogError(editEx, "Failed to edit progress message to display error.");
                }
            else
                await _bot.SendMessage(
                    chatId,
                    errorUserMsg,
                    replyParameters: new ReplyParameters { MessageId = messageId },
                    cancellationToken: cancellationToken
                );
        }
        finally
        {
            TryDeleteFile(tempInputPath);
            TryDeleteFile(tempOutputPath);
            TryDeleteFile(tempPngOutputPath);
        }
    }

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
                chatId,
                Localization.Get("Processing", settings.LanguageCode),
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
                    throw new Exception(Localization.Get("ErrorDownloadPath", settings.LanguageCode));

                if (file.FileSize.HasValue) _userSettingsService.IncrementStat("ProcessedBytes", file.FileSize.Value);

                var tempDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "temp");
                Directory.CreateDirectory(tempDir);
                var fileExtension = sticker.IsVideo ? ".webm" : sticker.IsAnimated ? ".tgs" : ".webp";
                var fileName = $"sticker{fileExtension}";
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
                            chatId,
                            InputFile.FromStream(outputFs, fileName),
                            replyParameters: new ReplyParameters { MessageId = messageId },
                            cancellationToken: cancellationToken
                        );
                    }

                    _logger.LogInformation(
                        "Sticker was sent back in .webm format to chat {ChatId}, message {MessageId}", chatId,
                        messageId);
                }
                else if (sticker.IsAnimated)
                {
                    using (var outputFs = new FileStream(tempPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        await _bot.SendDocument(
                            chatId,
                            InputFile.FromStream(outputFs, fileName),
                            replyParameters: new ReplyParameters { MessageId = messageId },
                            cancellationToken: cancellationToken
                        );
                    }

                    _logger.LogInformation("Sticker was sent back in .tgs format to chat {ChatId}, message {MessageId}",
                        chatId, messageId);
                }
                else
                {
                    // Static webp sticker -> convert to png and send as photo
                    var tempPngPath = Path.Combine(tempDir, $"{Guid.NewGuid()}.png");
                    try
                    {
                        await _ffmpegService.ConvertToPngAsync(tempPath, tempPngPath, cancellationToken);
                        using (var pngFs = new FileStream(tempPngPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                        {
                            await _bot.SendDocument(
                                chatId,
                                InputFile.FromStream(pngFs, "photo.png"),
                                replyParameters: new ReplyParameters { MessageId = messageId },
                                cancellationToken: cancellationToken
                            );
                        }

                        _logger.LogInformation(
                            "Sticker was sent back in .png format to chat {ChatId}, message {MessageId}", chatId,
                            messageId);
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
            _logger.LogInformation("Fetching original sticker was cancelled for chat {ChatId}, message {MessageId}",
                chatId, messageId);
            if (progressMessage != null)
                try
                {
                    await _bot.DeleteMessage(chatId, progressMessage.Id, CancellationToken.None);
                }
                catch
                {
                    // Ignore deletion failure on cancellation
                }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error fetching original sticker for chat {ChatId}, message {MessageId}", chatId,
                messageId);

            var errorUserMsg = Localization.Format("ErrorProcessing", settings.LanguageCode, ex.Message);

            if (progressMessage != null)
                try
                {
                    await _bot.EditMessageText(
                        chatId,
                        progressMessage.Id,
                        errorUserMsg,
                        cancellationToken: cancellationToken
                    );
                }
                catch (Exception editEx)
                {
                    _logger.LogError(editEx, "Failed to edit progress message to display error.");
                }
            else
                await _bot.SendMessage(
                    chatId,
                    errorUserMsg,
                    replyParameters: new ReplyParameters { MessageId = messageId },
                    cancellationToken: cancellationToken
                );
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

    private async Task SendInstructionsAsync(long chatId, string languageCode, CancellationToken cancellationToken)
    {
        var instructions = Localization.Get("Welcome", languageCode);

        await _bot.SendMessage(
            chatId,
            instructions,
            ParseMode.Html,
            cancellationToken: cancellationToken
        );
    }

    private bool IsAdmin(long userId)
    {
        if (userId <= 0 || string.IsNullOrWhiteSpace(_botSettings.AdminId))
            return false;

        if (long.TryParse(_botSettings.AdminId, out var adminIdVal))
            return userId == adminIdVal;

        return _botSettings.AdminId.Equals(userId.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    public void CleanupIdleQueues()
    {
        var count = 0;
        foreach (var (userId, queue) in _userQueues)
            if (queue.TryDetach())
                if (_userQueues.TryRemove(new KeyValuePair<long, UserMediaQueue>(userId, queue)))
                    count++;
        if (count > 0) _logger.LogInformation("Cleaned up {Count} idle user media queues.", count);
    }

    public Task HandleErrorAsync(Exception exception, CancellationToken cancellationToken)
    {
        _logger.LogError(exception, "Unhandled error in update receiver loop.");
        return Task.CompletedTask;
    }

    private bool IsStickerCommand(string text)
    {
        var cmd = text.Trim().Split(' ', 2)[0];
        if (cmd.Equals("/sticker", StringComparison.OrdinalIgnoreCase))
            return true;

        if (cmd.StartsWith("/sticker@", StringComparison.OrdinalIgnoreCase))
        {
            var botPart = cmd["/sticker@".Length..];
            if (string.IsNullOrWhiteSpace(_botSettings.BotUsername))
                return true;

            var cleanBot = _botSettings.BotUsername.TrimStart('@');
            return botPart.Equals(cleanBot, StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    private bool IsUpscaleCommand(string text)
    {
        var cmd = text.Trim().Split(' ', 2)[0];
        if (cmd.Equals("/upscale", StringComparison.OrdinalIgnoreCase))
            return true;

        if (cmd.StartsWith("/upscale@", StringComparison.OrdinalIgnoreCase))
        {
            var botPart = cmd["/upscale@".Length..];
            if (string.IsNullOrWhiteSpace(_botSettings.BotUsername))
                return true;

            var cleanBot = _botSettings.BotUsername.TrimStart('@');
            return botPart.Equals(cleanBot, StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    private static ExtractedMedia? ExtractImageForUpscale(Message message)
    {
        if (message.Photo is { Length: > 0 } photoSizes)
        {
            var largestPhoto = photoSizes[^1];
            return new ExtractedMedia
            {
                FileId = largestPhoto.FileId,
                FileSize = largestPhoto.FileSize,
                IsPhoto = true,
                Extension = ".jpg"
            };
        }

        if (message.Document is { } document)
        {
            var mime = document.MimeType ?? "";
            var fileName = document.FileName ?? "";

            if (mime.Contains("gif", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
                return null;

            if (mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase) ||
                fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                fileName.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
                fileName.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase) ||
                fileName.EndsWith(".webp", StringComparison.OrdinalIgnoreCase))
            {
                var imageExtension =
                    mime.Contains("webp", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)
                        ? ".webp"
                        : mime.Contains("png", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                            ? ".png"
                            : ".jpg";

                return new ExtractedMedia
                {
                    FileId = document.FileId,
                    FileSize = document.FileSize,
                    IsPhoto = true,
                    Extension = imageExtension
                };
            }
        }

        if (message.Sticker is { IsVideo: false, IsAnimated: false } staticSticker)
        {
            return new ExtractedMedia
            {
                FileId = staticSticker.FileId,
                FileSize = staticSticker.FileSize,
                IsPhoto = true,
                Extension = ".webp"
            };
        }

        return null;
    }

    private async Task HandleUpscaleCommandAsync(Message message, UserSettings settings, CancellationToken cancellationToken)
    {
        var chatId = message.Chat.Id;
        var userId = message.From?.Id ?? 0;
        if (userId <= 0)
            return;

        // Reply or captioned media -> directly upscale that image once (without toggling WorkMode)
        var targetMessage = message.ReplyToMessage ?? (HasMedia(message) ? message : null);
        if (targetMessage == null)
        {
            await SendUpscaleMenuAsync(chatId, userId, null, cancellationToken, replyToMessageId: message.Id, ownerUserId: userId);
            return;
        }

        var media = ExtractImageForUpscale(targetMessage);
        if (media == null)
        {
            await _bot.SendMessage(
                chatId,
                Localization.Get("UpscaleImagesOnlyWarning", settings.LanguageCode),
                replyParameters: new ReplyParameters { MessageId = message.Id },
                cancellationToken: cancellationToken
            );
            return;
        }

        if (media.FileSize.HasValue && media.FileSize.Value > 20 * 1024 * 1024)
        {
            await _bot.SendMessage(
                chatId,
                Localization.Get("ErrorFileTooLarge", settings.LanguageCode),
                replyParameters: new ReplyParameters { MessageId = message.Id },
                cancellationToken: cancellationToken
            );
            return;
        }

        await EnqueueMediaItemAsync(userId, new QueueItem
        {
            ChatId = chatId,
            UserId = userId,
            MessageId = message.Id,
            FileId = media.FileId,
            IsPhoto = true,
            Extension = media.Extension,
            Settings = settings,
            CancellationToken = cancellationToken,
            IsUpscaleRequest = true
        }, settings, cancellationToken);
    }

    private static bool HasMedia(Message message) =>
        message.Photo is { Length: > 0 } ||
        message.Video != null ||
        message.Animation != null ||
        message.Document != null ||
        message.Sticker != null;

    private async Task HandleStickerCommandAsync(Message message, UserSettings settings, CancellationToken cancellationToken)
    {
        var chatId = message.Chat.Id;
        var userId = message.From?.Id ?? 0;
        if (userId <= 0)
            return;

        // Target message is the replied message, or the current message if it contains media (e.g. caption /sticker)
        var targetMessage = message.ReplyToMessage;
        if (targetMessage == null)
        {
            if (HasMedia(message))
            {
                targetMessage = message;
            }
            else
            {
                await _bot.SendMessage(
                    chatId,
                    Localization.Get("StickerReplyPrompt", settings.LanguageCode),
                    ParseMode.Html,
                    replyParameters: new ReplyParameters { MessageId = message.Id },
                    cancellationToken: cancellationToken
                );
                return;
            }
        }

        var media = ExtractMedia(targetMessage, settings);
        if (media == null)
        {
            await _bot.SendMessage(
                chatId,
                Localization.Get("StickerNoMediaInReply", settings.LanguageCode),
                ParseMode.Html,
                replyParameters: new ReplyParameters { MessageId = message.Id },
                cancellationToken: cancellationToken
            );
            return;
        }

        if (media.IsAnimatedSticker)
        {
            await _bot.SendMessage(
                chatId,
                Localization.Get("AnimatedStickerWarning", settings.LanguageCode),
                replyParameters: new ReplyParameters { MessageId = message.Id },
                cancellationToken: cancellationToken
            );
            return;
        }

        // Check file size limit (20 MB)
        if (media.FileSize.HasValue && media.FileSize.Value > 20 * 1024 * 1024)
        {
            await _bot.SendMessage(
                chatId,
                Localization.Get("ErrorFileTooLarge", settings.LanguageCode),
                replyParameters: new ReplyParameters { MessageId = message.Id },
                cancellationToken: cancellationToken
            );
            return;
        }

        var queueItem = new QueueItem
        {
            ChatId = chatId,
            UserId = userId,
            MessageId = message.Id,
            FileId = media.FileId,
            IsPhoto = media.IsPhoto,
            Extension = media.Extension,
            Settings = settings,
            CancellationToken = cancellationToken,
            RawSticker = media.RawSticker
        };

        await EnqueueMediaItemAsync(userId, queueItem, settings, cancellationToken);
    }

    private static ExtractedMedia? ExtractMedia(Message message, UserSettings settings)
    {
        if (message.Photo is { Length: > 0 } photoSizes)
        {
            var largestPhoto = photoSizes[^1];
            return new ExtractedMedia
            {
                FileId = largestPhoto.FileId,
                FileSize = largestPhoto.FileSize,
                IsPhoto = true,
                Extension = ".jpg"
            };
        }

        if (message.Video is { } video)
        {
            return new ExtractedMedia
            {
                FileId = video.FileId,
                FileSize = video.FileSize,
                IsPhoto = false,
                Extension = ".mp4"
            };
        }

        if (message.Animation is { } animation)
        {
            return new ExtractedMedia
            {
                FileId = animation.FileId,
                FileSize = animation.FileSize,
                IsPhoto = false,
                Extension = (animation.MimeType ?? "").Contains("gif", StringComparison.OrdinalIgnoreCase) ? ".gif" : ".mp4"
            };
        }

        if (message.Document is { } document)
        {
            var mime = document.MimeType ?? "";
            var fileName = document.FileName ?? "";

            if (mime.Contains("gif", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
            {
                return new ExtractedMedia
                {
                    FileId = document.FileId,
                    FileSize = document.FileSize,
                    IsPhoto = false,
                    Extension = ".gif"
                };
            }

            if (mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase) ||
                fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                fileName.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
                fileName.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase) ||
                fileName.EndsWith(".webp", StringComparison.OrdinalIgnoreCase))
            {
                var imageExtension =
                    mime.Contains("webp", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)
                        ? ".webp"
                        : mime.Contains("png", StringComparison.OrdinalIgnoreCase) || fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                            ? ".png"
                            : ".jpg";

                return new ExtractedMedia
                {
                    FileId = document.FileId,
                    FileSize = document.FileSize,
                    IsPhoto = true,
                    Extension = imageExtension
                };
            }

            if (mime.StartsWith("video/", StringComparison.OrdinalIgnoreCase))
            {
                return new ExtractedMedia
                {
                    FileId = document.FileId,
                    FileSize = document.FileSize,
                    IsPhoto = false,
                    Extension = ".mp4"
                };
            }
        }

        if (message.Sticker is { } sticker)
        {
            if (!settings.ReformatStickers)
            {
                return new ExtractedMedia
                {
                    FileId = sticker.FileId,
                    FileSize = sticker.FileSize,
                    IsPhoto = false,
                    Extension = sticker.IsVideo ? ".webm" : sticker.IsAnimated ? ".tgs" : ".webp",
                    RawSticker = sticker
                };
            }

            if (sticker.IsAnimated)
            {
                return new ExtractedMedia
                {
                    FileId = sticker.FileId,
                    IsAnimatedSticker = true
                };
            }

            if (sticker.IsVideo)
            {
                return new ExtractedMedia
                {
                    FileId = sticker.FileId,
                    FileSize = sticker.FileSize,
                    IsPhoto = false,
                    Extension = ".webm"
                };
            }

            // Static webp sticker
            return new ExtractedMedia
            {
                FileId = sticker.FileId,
                FileSize = sticker.FileSize,
                IsPhoto = true,
                Extension = ".webp"
            };
        }

        return null;
    }

    private sealed class ExtractedMedia
    {
        public required string FileId { get; init; }
        public long? FileSize { get; init; }
        public bool IsPhoto { get; init; }
        public string Extension { get; init; } = ".bin";
        public bool IsAnimatedSticker { get; init; }
        public Sticker? RawSticker { get; init; }
    }

    private static bool TryGetSettingsOwnerId(string data, Message? message, out long ownerId)
    {
        ownerId = 0;
        if (!data.StartsWith("set_") && !data.StartsWith("ups_"))
            return false;

        var parts = data.Split(':');
        if (parts.Length > 1 && long.TryParse(parts[^1], out var parsedId))
        {
            ownerId = parsedId;
            return true;
        }

        if (message?.ReplyToMessage?.From?.Id is { } replyOwnerId && replyOwnerId > 0)
        {
            ownerId = replyOwnerId;
            return true;
        }

        return false;
    }

    #region Settings Menu

    private async Task SendSettingsMenuAsync(
        long chatId,
        long userId,
        int? editMessageId,
        CancellationToken cancellationToken,
        int? replyToMessageId = null,
        long? ownerUserId = null)
    {
        var ownerId = ownerUserId ?? userId;
        var settings = _userSettingsService.GetSettings(ownerId);
        var langValueText = Localization.GetLocaleDisplayName(settings.LanguageCode);

        var cornersValueText = settings.Corners switch
        {
            CornerRadius.None => Localization.Get("CornersNone", settings.LanguageCode),
            CornerRadius.Small => Localization.Get("CornersSmall", settings.LanguageCode),
            CornerRadius.Medium => Localization.Get("CornersMedium", settings.LanguageCode),
            CornerRadius.Large => Localization.Get("CornersLarge", settings.LanguageCode),
            CornerRadius.Circle => Localization.Get("CornersCircle", settings.LanguageCode),
            _ => "Unknown"
        };

        var compModeName = settings.CompressionMode switch
        {
            VideoCompressionMode.Adaptive => "Adaptive",
            VideoCompressionMode.Trim => "Trim",
            VideoCompressionMode.Heavy => "Heavy",
            _ => "Adaptive"
        };

        var compCatName = settings.CompressionCategory == VideoCompressionCategory.UpTo10s ? "10s" : "3s";
        var compSpeedName = settings.Speed switch
        {
            VideoSpeed.Speed1_5x => "1.5x",
            VideoSpeed.Speed2x => "2x",
            _ => "1x"
        };

        var videoFmtName = settings.VideoFormat == VideoOutputFormat.Gif ? "GIF" : "WebM";
        var videoFormatValueText = $"{videoFmtName} - {compCatName} - {compSpeedName}";
        var reformatValueText = settings.ReformatStickers
            ? Localization.Get("ReformatEnabled", settings.LanguageCode)
            : Localization.Get("ReformatDisabled", settings.LanguageCode);

        var bgColorText = settings.RemoveGifBackground switch
        {
            GifBackground.None => Localization.Get("BgNone", settings.LanguageCode),
            GifBackground.Black => Localization.Get("BgBlack", settings.LanguageCode),
            GifBackground.White => Localization.Get("BgWhite", settings.LanguageCode),
            GifBackground.Green => Localization.Get("BgGreen", settings.LanguageCode),
            GifBackground.Blue => Localization.Get("BgBlue", settings.LanguageCode),
            _ => "Unknown"
        };
        var tolText = settings.ChromaTolerance switch
        {
            ChromaKeyTolerance.Medium => Localization.Get("TolMed", settings.LanguageCode),
            ChromaKeyTolerance.High => Localization.Get("TolHigh", settings.LanguageCode),
            _ => Localization.Get("TolLow", settings.LanguageCode)
        };
        var removeBgValueText = settings.RemoveGifBackground == GifBackground.None
            ? bgColorText
            : $"{bgColorText} ({tolText})";

        var effectValueText = settings.Effect switch
        {
            VideoEffect.None => Localization.Get("EffNone", settings.LanguageCode),
            VideoEffect.Crossfade => Localization.Get("EffCrossfade", settings.LanguageCode),
            VideoEffect.Boomerang => Localization.Get("EffBoomerang", settings.LanguageCode),
            VideoEffect.Reverse => Localization.Get("EffReverse", settings.LanguageCode),
            VideoEffect.FreezeFrame => Localization.Get("EffFreezeFrame", settings.LanguageCode),
            _ => "None"
        };

        string staticFormatValueText;
        if (!settings.StaticImageAsWebp)
        {
            staticFormatValueText = Localization.Get("StaticFormatWebM", settings.LanguageCode);
        }
        else
        {
            staticFormatValueText = Localization.Get("StaticFormatWebP", settings.LanguageCode);
            var tags = new List<string>();
            if (settings.StaticWebpAutoTrim) tags.Add("Trim");
            if (settings.WebpDelivery == StaticWebpDelivery.Document)
                tags.Add(Localization.Get("StaticTagDoc", settings.LanguageCode));
            else if (settings.WebpDelivery == StaticWebpDelivery.Both)
                tags.Add(Localization.Get("StaticTagBoth", settings.LanguageCode));

            if (tags.Count > 0)
                staticFormatValueText = $"{staticFormatValueText} [{string.Join(", ", tags)}]";
        }

        var aspectRatioValueText = settings.AspectRatio switch
        {
            AspectRatioPreset.Square1x1 => "1:1",
            AspectRatioPreset.Landscape16x9 => "16:9",
            AspectRatioPreset.Landscape4x3 => "4:3",
            AspectRatioPreset.Landscape3x2 => "3:2",
            AspectRatioPreset.Portrait9x16 => "9:16",
            AspectRatioPreset.Portrait3x4 => "3:4",
            AspectRatioPreset.Portrait4x5 => "4:5",
            _ => Localization.Get("ArOriginal", settings.LanguageCode)
        };

        var text = Localization.Format(
            "SettingsTitle",
            settings.LanguageCode,
            StickerStatsFormatter.EscapeHtml(langValueText),
            StickerStatsFormatter.EscapeHtml(videoFormatValueText),
            StickerStatsFormatter.EscapeHtml(compModeName),
            StickerStatsFormatter.EscapeHtml(aspectRatioValueText),
            StickerStatsFormatter.EscapeHtml(cornersValueText),
            StickerStatsFormatter.EscapeHtml(reformatValueText),
            StickerStatsFormatter.EscapeHtml(removeBgValueText),
            StickerStatsFormatter.EscapeHtml(effectValueText),
            StickerStatsFormatter.EscapeHtml(staticFormatValueText));

        var reformatLabel = $"{Localization.Get("BtnReformat", settings.LanguageCode)}{(settings.ReformatStickers ? " ✅" : " ❌")}";
        var reformatCallback = $"set_val:ref:{(settings.ReformatStickers ? "off" : "on")}:{ownerId}";
        var upscaleModeLabel = $"{Localization.Get("BtnUpscaleMode", settings.LanguageCode)}{(settings.WorkMode == BotWorkMode.Upscale ? " ✅" : "")}";

        var keyboard = new InlineKeyboardMarkup(new[]
        {
            new[]
            {
                InlineKeyboardButton.WithCallbackData(Localization.Get("BtnCompression", settings.LanguageCode),
                    $"set_menu:compression:{ownerId}"),
                InlineKeyboardButton.WithCallbackData(Localization.Get("BtnCorners", settings.LanguageCode),
                    $"set_menu:corners:{ownerId}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(reformatLabel, reformatCallback),
                InlineKeyboardButton.WithCallbackData(Localization.Get("BtnAspectRatio", settings.LanguageCode),
                    $"set_menu:aspect:{ownerId}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(Localization.Get("BtnRemoveBg", settings.LanguageCode),
                    $"set_menu:removebg:{ownerId}"),
                InlineKeyboardButton.WithCallbackData(Localization.Get("BtnEffects", settings.LanguageCode),
                    $"set_menu:effects:{ownerId}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(Localization.Get("BtnVideoFormat", settings.LanguageCode),
                    $"set_menu:vidfmt:{ownerId}"),
                InlineKeyboardButton.WithCallbackData(Localization.Get("BtnStaticFormat", settings.LanguageCode),
                    $"set_menu:staticfmt:{ownerId}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(upscaleModeLabel, $"ups_menu:main:{ownerId}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(Localization.Get("BtnPacksChannel", settings.LanguageCode),
                    $"set_menu:stickerpacks:{ownerId}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(Localization.Get("BtnLanguage", settings.LanguageCode),
                    $"set_menu:language:{ownerId}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(Localization.Get("BtnResetDefaults", settings.LanguageCode),
                    $"set_val:reset:{ownerId}"),
                InlineKeyboardButton.WithCallbackData(Localization.Get("BtnClose", settings.LanguageCode), $"set_close:{ownerId}")
            }
        });

        if (editMessageId.HasValue)
            await SafeEditMessageTextAsync(
                chatId,
                editMessageId.Value,
                text,
                ParseMode.Html,
                keyboard,
                cancellationToken
            );
        else
            await _bot.SendMessage(
                chatId,
                text,
                ParseMode.Html,
                replyMarkup: keyboard,
                replyParameters: replyToMessageId.HasValue ? new ReplyParameters { MessageId = replyToMessageId.Value } : null,
                cancellationToken: cancellationToken
            );
    }

    private async Task SendCompressionSubmenuAsync(long chatId, long userId, int messageId,
        CancellationToken cancellationToken, long? ownerUserId = null)
    {
        var ownerId = ownerUserId ?? userId;
        var settings = _userSettingsService.GetSettings(ownerId);
        var active3s = settings.CompressionCategory == VideoCompressionCategory.UpTo3s ? " ✅" : "";
        var active10s = settings.CompressionCategory == VideoCompressionCategory.UpTo10s ? " ✅" : "";
        var activeAdaptive = settings.CompressionMode == VideoCompressionMode.Adaptive ? " ✅" : "";
        var activeTrim = settings.CompressionMode == VideoCompressionMode.Trim ? " ✅" : "";
        var activeHeavy = settings.CompressionMode == VideoCompressionMode.Heavy ? " ✅" : "";
        var activeSpeed1 = settings.Speed == VideoSpeed.Speed1x ? " ✅" : "";
        var activeSpeed1_5 = settings.Speed == VideoSpeed.Speed1_5x ? " ✅" : "";
        var activeSpeed2 = settings.Speed == VideoSpeed.Speed2x ? " ✅" : "";

        var compModeName = settings.CompressionMode switch
        {
            VideoCompressionMode.Adaptive => "Adaptive",
            VideoCompressionMode.Trim => "Trim",
            VideoCompressionMode.Heavy => "Heavy",
            _ => "Adaptive"
        };

        var compCatName = settings.CompressionCategory == VideoCompressionCategory.UpTo10s ? "10s" : "3s";
        var compSpeedName = settings.Speed switch
        {
            VideoSpeed.Speed1_5x => "1.5x",
            VideoSpeed.Speed2x => "2x",
            _ => "1x"
        };

        var summary = $"{compModeName} {compCatName} {compSpeedName}";
        var text = Localization.Format("SubCompressionTitle", settings.LanguageCode, StickerStatsFormatter.EscapeHtml(summary));
        var keyboard = new InlineKeyboardMarkup(new[]
        {
            // Row 1: Category (Duration)
            new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnCmpUpTo3s", settings.LanguageCode)}{active3s}", $"set_val:cmp_cat:3:{ownerId}"),

                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnCmpUpTo10s", settings.LanguageCode)}{active10s}", $"set_val:cmp_cat:10:{ownerId}")
            },
            // Rows 2-4: Modes (1 per row for mobile readability)
            new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnCmpModeAdaptive", settings.LanguageCode)}{activeAdaptive}",
                    $"set_val:cmp_mod:adaptive:{ownerId}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnCmpModeTrim", settings.LanguageCode)}{activeTrim}", $"set_val:cmp_mod:trim:{ownerId}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnCmpModeHeavy", settings.LanguageCode)}{activeHeavy}", $"set_val:cmp_mod:heavy:{ownerId}")
            },
            // Row 5: Speed
            new[]
            {
                InlineKeyboardButton.WithCallbackData($"1x{activeSpeed1}", $"set_val:cmp_spd:1:{ownerId}"),
                InlineKeyboardButton.WithCallbackData($"1.5x{activeSpeed1_5}", $"set_val:cmp_spd:1.5:{ownerId}"),
                InlineKeyboardButton.WithCallbackData($"2x{activeSpeed2}", $"set_val:cmp_spd:2:{ownerId}")
            },
            // Row 6: Back
            new[]
            {
                InlineKeyboardButton.WithCallbackData(Localization.Get("BtnBack", settings.LanguageCode), $"set_menu:main:{ownerId}")
            }
        });

        await SafeEditMessageTextAsync(
            chatId,
            messageId,
            text,
            ParseMode.Html,
            keyboard,
            cancellationToken
        );
    }

    private async Task SendCornersSubmenuAsync(long chatId, long userId, int messageId,
        CancellationToken cancellationToken, long? ownerUserId = null)
    {
        var ownerId = ownerUserId ?? userId;
        var settings = _userSettingsService.GetSettings(ownerId);
        var activeNone = settings.Corners == CornerRadius.None ? " ✅" : "";
        var activeSmall = settings.Corners == CornerRadius.Small ? " ✅" : "";
        var activeMedium = settings.Corners == CornerRadius.Medium ? " ✅" : "";
        var activeLarge = settings.Corners == CornerRadius.Large ? " ✅" : "";
        var activeCircle = settings.Corners == CornerRadius.Circle ? " ✅" : "";

        var text = Localization.Get("SubCornersTitle", settings.LanguageCode);

        var keyboard = new InlineKeyboardMarkup(new[]
        {
            new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnOptNone", settings.LanguageCode)}{activeNone}", $"set_val:cor:none:{ownerId}"),
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnOptSmall", settings.LanguageCode)}{activeSmall}", $"set_val:cor:small:{ownerId}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnOptMedium", settings.LanguageCode)}{activeMedium}", $"set_val:cor:medium:{ownerId}"),
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnOptLarge", settings.LanguageCode)}{activeLarge}", $"set_val:cor:large:{ownerId}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnOptCircle", settings.LanguageCode)}{activeCircle}", $"set_val:cor:circle:{ownerId}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(Localization.Get("BtnBack", settings.LanguageCode), $"set_menu:main:{ownerId}")
            }
        });

        await SafeEditMessageTextAsync(
            chatId,
            messageId,
            text,
            ParseMode.Html,
            keyboard,
            cancellationToken
        );
    }

    private async Task SendLanguageMenuAsync(
        long chatId,
        long userId,
        int? editMessageId,
        CancellationToken cancellationToken,
        int? replyToMessageId = null,
        long? ownerUserId = null,
        bool isStandalone = false)
    {
        var ownerId = ownerUserId ?? userId;
        var settings = _userSettingsService.GetSettings(ownerId);
        var currentCode = Localization.ResolveLanguageCode(settings.LanguageCode);
        var text = Localization.Get("SubLangTitle", settings.LanguageCode);
        var callbackCat = isStandalone ? "lng_cmd" : "lng";

        var rows = new List<InlineKeyboardButton[]>();
        foreach (var chunk in Localization.AvailableLocales.Chunk(2))
        {
            rows.Add(chunk.Select(locale =>
            {
                var activeMark = string.Equals(locale.Code, currentCode, StringComparison.OrdinalIgnoreCase)
                    ? " ✅"
                    : string.Empty;
                return InlineKeyboardButton.WithCallbackData(
                    $"{locale.DisplayLabel}{activeMark}",
                    $"set_val:{callbackCat}:{locale.Code}:{ownerId}");
            }).ToArray());
        }

        rows.Add(new[]
        {
            isStandalone
                ? InlineKeyboardButton.WithCallbackData(Localization.Get("BtnClose", settings.LanguageCode), $"set_close:{ownerId}")
                : InlineKeyboardButton.WithCallbackData(Localization.Get("BtnBack", settings.LanguageCode), $"set_menu:main:{ownerId}")
        });

        var keyboard = new InlineKeyboardMarkup(rows);

        if (editMessageId.HasValue)
        {
            await SafeEditMessageTextAsync(
                chatId,
                editMessageId.Value,
                text,
                ParseMode.Html,
                keyboard,
                cancellationToken
            );
        }
        else
        {
            await _bot.SendMessage(
                chatId,
                text,
                ParseMode.Html,
                replyMarkup: keyboard,
                replyParameters: replyToMessageId.HasValue ? new ReplyParameters { MessageId = replyToMessageId.Value } : null,
                cancellationToken: cancellationToken
            );
        }
    }

    private async Task SendRemoveBgSubmenuAsync(long chatId, long userId, int messageId,
        CancellationToken cancellationToken, long? ownerUserId = null)
    {
        var ownerId = ownerUserId ?? userId;
        var settings = _userSettingsService.GetSettings(ownerId);
        var activeNone = settings.RemoveGifBackground == GifBackground.None ? " ✅" : "";
        var activeBlack = settings.RemoveGifBackground == GifBackground.Black ? " ✅" : "";
        var activeWhite = settings.RemoveGifBackground == GifBackground.White ? " ✅" : "";
        var activeGreen = settings.RemoveGifBackground == GifBackground.Green ? " ✅" : "";
        var activeBlue = settings.RemoveGifBackground == GifBackground.Blue ? " ✅" : "";
        var text = Localization.Get("SubRemoveBgTitle", settings.LanguageCode);

        var rows = new List<InlineKeyboardButton[]>
        {
            new[]
            {
                InlineKeyboardButton.WithCallbackData($"{Localization.Get("BtnBgNone", settings.LanguageCode)}{activeNone}",
                    $"set_val:bg:none:{ownerId}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnBgBlack", settings.LanguageCode)}{activeBlack}", $"set_val:bg:black:{ownerId}"),
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnBgWhite", settings.LanguageCode)}{activeWhite}", $"set_val:bg:white:{ownerId}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnBgGreen", settings.LanguageCode)}{activeGreen}", $"set_val:bg:green:{ownerId}"),
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnBgBlue", settings.LanguageCode)}{activeBlue}", $"set_val:bg:blue:{ownerId}")
            }
        };

        var activeLow = settings.ChromaTolerance == ChromaKeyTolerance.Low ? " ✅" : "";
        var activeMed = settings.ChromaTolerance == ChromaKeyTolerance.Medium ? " ✅" : "";
        var activeHigh = settings.ChromaTolerance == ChromaKeyTolerance.High ? " ✅" : "";

        rows.Add(new[]
        {
            InlineKeyboardButton.WithCallbackData(
                $"{Localization.Get("BtnTolLow", settings.LanguageCode)}{activeLow}", $"set_val:bgtol:low:{ownerId}"),
            InlineKeyboardButton.WithCallbackData(
                $"{Localization.Get("BtnTolMed", settings.LanguageCode)}{activeMed}", $"set_val:bgtol:med:{ownerId}"),
            InlineKeyboardButton.WithCallbackData(
                $"{Localization.Get("BtnTolHigh", settings.LanguageCode)}{activeHigh}", $"set_val:bgtol:high:{ownerId}")
        });

        rows.Add(new[]
        {
            InlineKeyboardButton.WithCallbackData(Localization.Get("BtnBack", settings.LanguageCode), $"set_menu:main:{ownerId}")
        });

        await SafeEditMessageTextAsync(
            chatId,
            messageId,
            text,
            ParseMode.Html,
            new InlineKeyboardMarkup(rows),
            cancellationToken
        );
    }

    private async Task SendVideoFormatSubmenuAsync(long chatId, long userId, int messageId,
        CancellationToken cancellationToken, long? ownerUserId = null)
    {
        var ownerId = ownerUserId ?? userId;
        var settings = _userSettingsService.GetSettings(ownerId);
        var activeWebm = settings.VideoFormat == VideoOutputFormat.WebmSticker ? " ✅" : "";
        var activeGif = settings.VideoFormat == VideoOutputFormat.Gif ? " ✅" : "";
        var text = Localization.Get("SubVideoFormatTitle", settings.LanguageCode);

        var keyboard = new InlineKeyboardMarkup(new[]
        {
            new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnVidWebm", settings.LanguageCode)}{activeWebm}", $"set_val:vfmt:webm:{ownerId}"),
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnVidGif", settings.LanguageCode)}{activeGif}", $"set_val:vfmt:gif:{ownerId}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(Localization.Get("BtnBack", settings.LanguageCode), $"set_menu:main:{ownerId}")
            }
        });

        await SafeEditMessageTextAsync(
            chatId,
            messageId,
            text,
            ParseMode.Html,
            keyboard,
            cancellationToken
        );
    }

    private async Task SendAspectRatioSubmenuAsync(long chatId, long userId, int messageId,
        CancellationToken cancellationToken, long? ownerUserId = null)
    {
        var ownerId = ownerUserId ?? userId;
        var settings = _userSettingsService.GetSettings(ownerId);
        string Mark(AspectRatioPreset p) => settings.AspectRatio == p ? " ✅" : "";
        var text = Localization.Get("SubAspectRatioTitle", settings.LanguageCode);

        var keyboard = new InlineKeyboardMarkup(new[]
        {
            new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnArOriginal", settings.LanguageCode)}{Mark(AspectRatioPreset.Original)}",
                    $"set_val:ar:orig:{ownerId}"),
                InlineKeyboardButton.WithCallbackData(
                    $"⬜ 1:1{Mark(AspectRatioPreset.Square1x1)}",
                    $"set_val:ar:1x1:{ownerId}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"🖥 16:9{Mark(AspectRatioPreset.Landscape16x9)}",
                    $"set_val:ar:16x9:{ownerId}"),
                InlineKeyboardButton.WithCallbackData(
                    $"🖥 4:3{Mark(AspectRatioPreset.Landscape4x3)}",
                    $"set_val:ar:4x3:{ownerId}"),
                InlineKeyboardButton.WithCallbackData(
                    $"🖥 3:2{Mark(AspectRatioPreset.Landscape3x2)}",
                    $"set_val:ar:3x2:{ownerId}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"📱 9:16{Mark(AspectRatioPreset.Portrait9x16)}",
                    $"set_val:ar:9x16:{ownerId}"),
                InlineKeyboardButton.WithCallbackData(
                    $"📱 3:4{Mark(AspectRatioPreset.Portrait3x4)}",
                    $"set_val:ar:3x4:{ownerId}"),
                InlineKeyboardButton.WithCallbackData(
                    $"📱 4:5{Mark(AspectRatioPreset.Portrait4x5)}",
                    $"set_val:ar:4x5:{ownerId}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(Localization.Get("BtnBack", settings.LanguageCode), $"set_menu:main:{ownerId}")
            }
        });

        await SafeEditMessageTextAsync(
            chatId,
            messageId,
            text,
            ParseMode.Html,
            keyboard,
            cancellationToken
        );
    }

    private async Task SendEffectsSubmenuAsync(long chatId, long userId, int messageId,
        CancellationToken cancellationToken, long? ownerUserId = null)
    {
        var ownerId = ownerUserId ?? userId;
        var settings = _userSettingsService.GetSettings(ownerId);
        var activeNone = settings.Effect == VideoEffect.None ? " ✅" : "";
        var activeCrossfade = settings.Effect == VideoEffect.Crossfade ? " ✅" : "";
        var activeBoomerang = settings.Effect == VideoEffect.Boomerang ? " ✅" : "";
        var activeReverse = settings.Effect == VideoEffect.Reverse ? " ✅" : "";
        var activeFreeze = settings.Effect == VideoEffect.FreezeFrame ? " ✅" : "";
        var text = Localization.Get("SubEffectsTitle", settings.LanguageCode);

        var keyboard = new InlineKeyboardMarkup(new[]
        {
            new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnEffNone", settings.LanguageCode)}{activeNone}", $"set_val:eff:none:{ownerId}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnEffCrossfade", settings.LanguageCode)}{activeCrossfade}",
                    $"set_val:eff:crossfade:{ownerId}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnEffBoomerang", settings.LanguageCode)}{activeBoomerang}",
                    $"set_val:eff:boomerang:{ownerId}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnEffReverse", settings.LanguageCode)}{activeReverse}", $"set_val:eff:reverse:{ownerId}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnEffFreezeFrame", settings.LanguageCode)}{activeFreeze}", $"set_val:eff:freeze:{ownerId}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(Localization.Get("BtnBack", settings.LanguageCode), $"set_menu:main:{ownerId}")
            }
        });

        await SafeEditMessageTextAsync(
            chatId,
            messageId,
            text,
            ParseMode.Html,
            keyboard,
            cancellationToken
        );
    }

    private async Task SendStaticFormatSubmenuAsync(long chatId, long userId, int messageId,
        CancellationToken cancellationToken, long? ownerUserId = null)
    {
        var ownerId = ownerUserId ?? userId;
        var settings = _userSettingsService.GetSettings(ownerId);
        var activeWebm = !settings.StaticImageAsWebp ? " ✅" : "";
        var activeWebp = settings.StaticImageAsWebp ? " ✅" : "";
        var text = Localization.Get("SubStaticFormatTitle", settings.LanguageCode);

        var rows = new List<InlineKeyboardButton[]>
        {
            new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnStaticWebM", settings.LanguageCode)}{activeWebm}", $"set_val:stfmt:webm:{ownerId}"),
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnStaticWebP", settings.LanguageCode)}{activeWebp}", $"set_val:stfmt:webp:{ownerId}")
            }
        };

        if (settings.StaticImageAsWebp)
        {
            var trimLabel = Localization.Get(
                settings.StaticWebpAutoTrim ? "BtnStaticAutoTrimOn" : "BtnStaticAutoTrimOff",
                settings.LanguageCode);

            rows.Add(new[]
            {
                InlineKeyboardButton.WithCallbackData(trimLabel, $"set_val:sttrim:{(settings.StaticWebpAutoTrim ? "off" : "on")}:{ownerId}")
            });
            rows.Add(new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnWebpDelSticker", settings.LanguageCode)}{(settings.WebpDelivery == StaticWebpDelivery.Sticker ? " ✅" : "")}",
                    $"set_val:stdel:sticker:{ownerId}"),
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnWebpDelDoc", settings.LanguageCode)}{(settings.WebpDelivery == StaticWebpDelivery.Document ? " ✅" : "")}",
                    $"set_val:stdel:doc:{ownerId}"),
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnWebpDelBoth", settings.LanguageCode)}{(settings.WebpDelivery == StaticWebpDelivery.Both ? " ✅" : "")}",
                    $"set_val:stdel:both:{ownerId}")
            });
        }

        rows.Add(new[]
        {
            InlineKeyboardButton.WithCallbackData(Localization.Get("BtnBack", settings.LanguageCode), $"set_menu:main:{ownerId}")
        });

        var keyboard = new InlineKeyboardMarkup(rows);

        await SafeEditMessageTextAsync(
            chatId,
            messageId,
            text,
            ParseMode.Html,
            keyboard,
            cancellationToken
        );
    }

    private async Task SendUpscaleMenuAsync(
        long chatId,
        long userId,
        int? editMessageId,
        CancellationToken cancellationToken,
        int? replyToMessageId = null,
        long? ownerUserId = null)
    {
        var ownerId = ownerUserId ?? userId;
        var settings = _userSettingsService.GetSettings(ownerId);
        var isUpscaleOn = settings.WorkMode == BotWorkMode.Upscale;
        var statusText = Localization.Get(isUpscaleOn ? "UpscaleStatusOn" : "UpscaleStatusOff", settings.LanguageCode);
        var engineLabel = _upscalerService.IsAiEngineAvailable
            ? "Real-ESRGAN (Vulkan)"
            : "FFmpeg (Lanczos Fallback)";
        var maxDim = _botSettings.MaxUpscaleInputDimension > 0 ? _botSettings.MaxUpscaleInputDimension : 2048;

        var langValueText = Localization.GetLocaleDisplayName(settings.LanguageCode);
        var text = Localization.Format(
            "UpscaleMenuTitle",
            settings.LanguageCode,
            StickerStatsFormatter.EscapeHtml(langValueText),
            statusText,
            StickerStatsFormatter.EscapeHtml(engineLabel),
            maxDim);

        string Mark(bool active) => active ? " ✅" : "";

        var modeButton = isUpscaleOn
            ? InlineKeyboardButton.WithCallbackData(Localization.Get("BtnUpsDisable", settings.LanguageCode), $"ups_mode:sticker:{ownerId}")
            : InlineKeyboardButton.WithCallbackData(Localization.Get("BtnUpsEnable", settings.LanguageCode), $"ups_mode:upscale:{ownerId}");

        var keyboard = new InlineKeyboardMarkup(new[]
        {
            new[] { modeButton },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnUpsScale1x", settings.LanguageCode)}{Mark(settings.UpscaleScale == UpscaleFactor.Restore1x)}",
                    $"ups_val:scale:1:{ownerId}"),
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnUpsScale2x", settings.LanguageCode)}{Mark(settings.UpscaleScale == UpscaleFactor.Upscale2x)}",
                    $"ups_val:scale:2:{ownerId}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnUpsModelPhoto", settings.LanguageCode)}{Mark(settings.UpscaleModel == UpscaleModelPreset.Photo)}",
                    $"ups_val:model:photo:{ownerId}"),
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnUpsModelAnime", settings.LanguageCode)}{Mark(settings.UpscaleModel == UpscaleModelPreset.ArtAnime)}",
                    $"ups_val:model:anime:{ownerId}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnUpsDenoiseOff", settings.LanguageCode)}{Mark(settings.UpscaleDenoise == UpscaleDenoiseLevel.Off)}",
                    $"ups_val:denoise:off:{ownerId}"),
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnUpsDenoiseLow", settings.LanguageCode)}{Mark(settings.UpscaleDenoise == UpscaleDenoiseLevel.Low)}",
                    $"ups_val:denoise:low:{ownerId}"),
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnUpsDenoiseMed", settings.LanguageCode)}{Mark(settings.UpscaleDenoise == UpscaleDenoiseLevel.Medium)}",
                    $"ups_val:denoise:med:{ownerId}"),
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnUpsDenoiseHigh", settings.LanguageCode)}{Mark(settings.UpscaleDenoise == UpscaleDenoiseLevel.High)}",
                    $"ups_val:denoise:high:{ownerId}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnUpsSharpenOff", settings.LanguageCode)}{Mark(settings.UpscaleSharpen == UpscaleSharpenLevel.Off)}",
                    $"ups_val:sharpen:off:{ownerId}"),
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnUpsSharpenSubtle", settings.LanguageCode)}{Mark(settings.UpscaleSharpen == UpscaleSharpenLevel.Subtle)}",
                    $"ups_val:sharpen:subtle:{ownerId}"),
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnUpsSharpenStrong", settings.LanguageCode)}{Mark(settings.UpscaleSharpen == UpscaleSharpenLevel.Strong)}",
                    $"ups_val:sharpen:strong:{ownerId}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnUpsFmtPng", settings.LanguageCode)}{Mark(settings.UpscaleFormat == UpscaleOutputFormat.Png)}",
                    $"ups_val:fmt:png:{ownerId}"),
                InlineKeyboardButton.WithCallbackData(
                    $"{Localization.Get("BtnUpsFmtWebp", settings.LanguageCode)}{Mark(settings.UpscaleFormat == UpscaleOutputFormat.Webp)}",
                    $"ups_val:fmt:webp:{ownerId}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(Localization.Get("BtnBackToStickers", settings.LanguageCode), $"set_menu:main:{ownerId}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(Localization.Get("BtnUpsReset", settings.LanguageCode), $"ups_val:reset:{ownerId}"),
                InlineKeyboardButton.WithCallbackData(Localization.Get("BtnClose", settings.LanguageCode), $"ups_close:{ownerId}")
            }
        });

        if (editMessageId.HasValue)
        {
            await SafeEditMessageTextAsync(chatId, editMessageId.Value, text, ParseMode.Html, keyboard, cancellationToken);
        }
        else
        {
            await _bot.SendMessage(
                chatId,
                text,
                ParseMode.Html,
                replyMarkup: keyboard,
                replyParameters: replyToMessageId.HasValue ? new ReplyParameters { MessageId = replyToMessageId.Value } : null,
                cancellationToken: cancellationToken);
        }
    }

    private async Task SafeEditMessageTextAsync(
        long chatId,
        int messageId,
        string text,
        ParseMode parseMode,
        InlineKeyboardMarkup keyboard,
        CancellationToken cancellationToken)
    {
        try
        {
            await _bot.EditMessageText(
                chatId,
                messageId,
                text,
                parseMode,
                keyboard,
                cancellationToken: cancellationToken
            );
        }
        catch (ApiRequestException ex) when (ex.Message.Contains("message is not modified",
                                                 StringComparison.OrdinalIgnoreCase))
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

        // Security check for /settings and /upscale menus: only the invoking user can interact with their settings
        if (data.StartsWith("set_") || data.StartsWith("ups_"))
        {
            if (TryGetSettingsOwnerId(data, query.Message as Message, out var ownerId))
            {
                if (userId != ownerId)
                {
                    var callerSettings = _userSettingsService.GetSettings(userId);
                    var bannerText = Localization.Get("NotYourSettings", callerSettings.LanguageCode);
                    await _bot.AnswerCallbackQuery(
                        query.Id,
                        bannerText,
                        showAlert: false,
                        cancellationToken: cancellationToken
                    );
                    return;
                }
            }
        }

        if (data.StartsWith("ups_close"))
        {
            try
            {
                await _bot.DeleteMessage(chatId, messageId, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to delete upscale menu message.");
            }
            await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
            return;
        }

        if (data.StartsWith("ups_menu:main"))
        {
            await SendUpscaleMenuAsync(chatId, userId, messageId, cancellationToken, ownerUserId: userId);
            await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
            return;
        }

        if (data.StartsWith("ups_mode:"))
        {
            var modeParts = data.Split(':');
            var targetMode = modeParts.Length >= 2 && modeParts[1] == "upscale"
                ? BotWorkMode.Upscale
                : BotWorkMode.Sticker;
            _userSettingsService.UpdateSettings(userId, s => s.WorkMode = targetMode);
            await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
            await SendUpscaleMenuAsync(chatId, userId, messageId, cancellationToken, ownerUserId: userId);
            return;
        }

        if (data.StartsWith("ups_val:"))
        {
            if (data.StartsWith("ups_val:reset"))
            {
                _userSettingsService.ResetUpscaleSettings(userId);
                var updated = _userSettingsService.GetSettings(userId);
                await SendUpscaleMenuAsync(chatId, userId, messageId, cancellationToken, ownerUserId: userId);
                await _bot.AnswerCallbackQuery(query.Id, Localization.Get("UpscaleResetAlert", updated.LanguageCode), cancellationToken: cancellationToken);
                return;
            }

            var upsParts = data.Split(':');
            if (upsParts.Length >= 3)
            {
                var cat = upsParts[1];
                var val = upsParts[2];
                _userSettingsService.UpdateSettings(userId, s =>
                {
                    if (cat == "scale")
                        s.UpscaleScale = val == "1" ? UpscaleFactor.Restore1x : UpscaleFactor.Upscale2x;
                    else if (cat == "model")
                        s.UpscaleModel = val == "anime" ? UpscaleModelPreset.ArtAnime : UpscaleModelPreset.Photo;
                    else if (cat == "denoise")
                        s.UpscaleDenoise = val switch
                        {
                            "low" => UpscaleDenoiseLevel.Low,
                            "med" => UpscaleDenoiseLevel.Medium,
                            "high" => UpscaleDenoiseLevel.High,
                            _ => UpscaleDenoiseLevel.Off
                        };
                    else if (cat == "sharpen")
                        s.UpscaleSharpen = val switch
                        {
                            "subtle" => UpscaleSharpenLevel.Subtle,
                            "strong" => UpscaleSharpenLevel.Strong,
                            _ => UpscaleSharpenLevel.Off
                        };
                    else if (cat == "fmt")
                        s.UpscaleFormat = val == "webp" ? UpscaleOutputFormat.Webp : UpscaleOutputFormat.Png;
                });
            }

            await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
            await SendUpscaleMenuAsync(chatId, userId, messageId, cancellationToken, ownerUserId: userId);
            return;
        }

        if (data.StartsWith("set_menu:stickerpacks"))
        {
            await _packManager.SendPacksMenuAsync(chatId, userId, messageId, cancellationToken);
            await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
            return;
        }

        if (data == "start_addpack")
        {
            await _packManager.StartAddPackWizardAsync(chatId, userId, cancellationToken);
            await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
            return;
        }

        if (await _packManager.HandleCallbackAsync(query, cancellationToken))
        {
            return;
        }

        if (data.StartsWith("delete_whitelist:"))
        {
            if (!IsAdmin(userId))
            {
                await _bot.AnswerCallbackQuery(
                    query.Id,
                    "❌ Only the bot admin can delete users from whitelist.",
                    true,
                    cancellationToken: cancellationToken
                );

                return;
            }

            var parts = data.Split(':');

            if (parts.Length >= 2 && long.TryParse(parts[1], out var targetUid))
            {
                _userSettingsService.UpdateSettings(targetUid, s => s.IsWhitelisted = false);
                await _bot.EditMessageText(
                    chatId,
                    messageId,
                    $"✅ Removed user <code>{targetUid}</code> from whitelist.",
                    ParseMode.Html,
                    cancellationToken: cancellationToken
                );
            }

            await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
            return;
        }

        if (data.StartsWith("set_close"))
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

        if (data.StartsWith("set_menu:main"))
        {
            await SendSettingsMenuAsync(chatId, userId, messageId, cancellationToken, ownerUserId: userId);
            await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
            return;
        }

        if (data.StartsWith("set_menu:compression"))
        {
            await SendCompressionSubmenuAsync(chatId, userId, messageId, cancellationToken, ownerUserId: userId);
            await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
            return;
        }

        if (data.StartsWith("set_menu:corners"))
        {
            await SendCornersSubmenuAsync(chatId, userId, messageId, cancellationToken, ownerUserId: userId);
            await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
            return;
        }

        if (data.StartsWith("set_menu:reformat"))
        {
            await SendSettingsMenuAsync(chatId, userId, messageId, cancellationToken, ownerUserId: userId);
            await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
            return;
        }

        if (data.StartsWith("set_menu:language"))
        {
            await SendLanguageMenuAsync(chatId, userId, messageId, cancellationToken, ownerUserId: userId, isStandalone: false);
            await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
            return;
        }

        if (data.StartsWith("set_menu:removebg"))
        {
            await SendRemoveBgSubmenuAsync(chatId, userId, messageId, cancellationToken, ownerUserId: userId);
            await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
            return;
        }

        if (data.StartsWith("set_menu:effects"))
        {
            await SendEffectsSubmenuAsync(chatId, userId, messageId, cancellationToken, ownerUserId: userId);
            await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
            return;
        }

        if (data.StartsWith("set_menu:vidfmt"))
        {
            await SendVideoFormatSubmenuAsync(chatId, userId, messageId, cancellationToken, ownerUserId: userId);
            await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
            return;
        }

        if (data.StartsWith("set_menu:aspect"))
        {
            await SendAspectRatioSubmenuAsync(chatId, userId, messageId, cancellationToken, ownerUserId: userId);
            await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
            return;
        }

        if (data.StartsWith("set_menu:staticfmt"))
        {
            await SendStaticFormatSubmenuAsync(chatId, userId, messageId, cancellationToken, ownerUserId: userId);
            await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
            return;
        }

        // Handle value updates
        if (data.StartsWith("set_val:"))
        {
            if (data.StartsWith("set_val:reset"))
            {
                _userSettingsService.ResetSettings(userId);
                var updatedSettings = _userSettingsService.GetSettings(userId);
                await SendSettingsMenuAsync(chatId, userId, messageId, cancellationToken, ownerUserId: userId);

                await _bot.AnswerCallbackQuery(
                    query.Id,
                    Localization.Get("ResetSuccessAlert", updatedSettings.LanguageCode),
                    cancellationToken: cancellationToken);
                return;
            }

            var parts = data.Split(':');

            if (parts.Length < 3)
            {
                await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
                return;
            }

            var category = parts[1];
            var value = parts[2];

            _userSettingsService.UpdateSettings(userId, s =>
            {
                if (category == "cmp_cat")
                    s.CompressionCategory = value switch
                    {
                        "10" => VideoCompressionCategory.UpTo10s,
                        _ => VideoCompressionCategory.UpTo3s
                    };
                else if (category == "cmp_mod")
                    s.CompressionMode = value switch
                    {
                        "trim" => VideoCompressionMode.Trim,
                        "heavy" => VideoCompressionMode.Heavy,
                        _ => VideoCompressionMode.Adaptive
                    };
                else if (category == "cmp_spd")
                    s.Speed = value switch
                    {
                        "1.5" => VideoSpeed.Speed1_5x,
                        "2" => VideoSpeed.Speed2x,
                        _ => VideoSpeed.Speed1x
                    };
                else if (category == "cor")
                    s.Corners = value switch
                    {
                        "none" => CornerRadius.None,
                        "small" => CornerRadius.Small,
                        "medium" => CornerRadius.Medium,
                        "large" => CornerRadius.Large,
                        "circle" => CornerRadius.Circle,
                        _ => s.Corners
                    };
                else if (category == "ref")
                    s.ReformatStickers = value switch
                    {
                        "on" => true,
                        "off" => false,
                        _ => s.ReformatStickers
                    };
                else if (category == "lng" || category == "lng_cmd")
                {
                    var normalized = Localization.NormalizeCode(value);
                    if (Localization.IsAvailable(normalized))
                        s.LanguageCode = normalized;
                }
                else if (category == "bg")
                    s.RemoveGifBackground = value switch
                    {
                        "none" => GifBackground.None,
                        "black" => GifBackground.Black,
                        "white" => GifBackground.White,
                        "green" => GifBackground.Green,
                        "blue" => GifBackground.Blue,
                        _ => s.RemoveGifBackground
                    };
                else if (category == "bgtol")
                    s.ChromaTolerance = value switch
                    {
                        "med" => ChromaKeyTolerance.Medium,
                        "high" => ChromaKeyTolerance.High,
                        _ => ChromaKeyTolerance.Low
                    };
                else if (category == "vfmt")
                    s.VideoFormat = value switch
                    {
                        "gif" => VideoOutputFormat.Gif,
                        _ => VideoOutputFormat.WebmSticker
                    };
                else if (category == "ar")
                    s.AspectRatio = value switch
                    {
                        "1x1" => AspectRatioPreset.Square1x1,
                        "16x9" => AspectRatioPreset.Landscape16x9,
                        "4x3" => AspectRatioPreset.Landscape4x3,
                        "3x2" => AspectRatioPreset.Landscape3x2,
                        "9x16" => AspectRatioPreset.Portrait9x16,
                        "3x4" => AspectRatioPreset.Portrait3x4,
                        "4x5" => AspectRatioPreset.Portrait4x5,
                        _ => AspectRatioPreset.Original
                    };
                else if (category == "eff")
                    s.Effect = value switch
                    {
                        "none" => VideoEffect.None,
                        "crossfade" => VideoEffect.Crossfade,
                        "boomerang" => VideoEffect.Boomerang,
                        "reverse" => VideoEffect.Reverse,
                        "freeze" => VideoEffect.FreezeFrame,
                        _ => s.Effect
                    };
                else if (category == "stfmt")
                    s.StaticImageAsWebp = value switch
                    {
                        "webp" => true,
                        "webm" => false,
                        _ => s.StaticImageAsWebp
                    };
                else if (category == "sttrim")
                    s.StaticWebpAutoTrim = value == "on";
                else if (category == "stdel")
                    s.WebpDelivery = value switch
                    {
                        "doc" => StaticWebpDelivery.Document,
                        "both" => StaticWebpDelivery.Both,
                        _ => StaticWebpDelivery.Sticker
                    };
            });

            // Answer callback query first
            if (category == "lng" || category == "lng_cmd")
            {
                var updatedLangSettings = _userSettingsService.GetSettings(userId);
                var toastText = Localization.Format(
                    "LangChangedToast",
                    updatedLangSettings.LanguageCode,
                    Localization.GetLocaleDisplayName(updatedLangSettings.LanguageCode));
                await _bot.AnswerCallbackQuery(query.Id, toastText, cancellationToken: cancellationToken);
            }
            else
            {
                await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
            }

            // Re-render submenu to reflect newly selected option
            switch (category)
            {
                case "cmp_cat":
                case "cmp_mod":
                case "cmp_spd":
                    await SendCompressionSubmenuAsync(chatId, userId, messageId, cancellationToken, ownerUserId: userId);
                    break;
                case "cor":
                    await SendCornersSubmenuAsync(chatId, userId, messageId, cancellationToken, ownerUserId: userId);
                    break;
                case "ref":
                    await SendSettingsMenuAsync(chatId, userId, messageId, cancellationToken, ownerUserId: userId);
                    break;
                case "lng":
                    await SendLanguageMenuAsync(chatId, userId, messageId, cancellationToken, ownerUserId: userId, isStandalone: false);
                    break;
                case "lng_cmd":
                    await SendLanguageMenuAsync(chatId, userId, messageId, cancellationToken, ownerUserId: userId, isStandalone: true);
                    break;
                case "bg":
                case "bgtol":
                    await SendRemoveBgSubmenuAsync(chatId, userId, messageId, cancellationToken, ownerUserId: userId);
                    break;
                case "vfmt":
                    await SendVideoFormatSubmenuAsync(chatId, userId, messageId, cancellationToken, ownerUserId: userId);
                    break;
                case "ar":
                    await SendAspectRatioSubmenuAsync(chatId, userId, messageId, cancellationToken, ownerUserId: userId);
                    break;
                case "eff":
                    await SendEffectsSubmenuAsync(chatId, userId, messageId, cancellationToken, ownerUserId: userId);
                    break;
                case "stfmt":
                case "sttrim":
                case "stdel":
                    await SendStaticFormatSubmenuAsync(chatId, userId, messageId, cancellationToken, ownerUserId: userId);
                    break;
                default:
                    await SendSettingsMenuAsync(chatId, userId, messageId, cancellationToken, ownerUserId: userId);
                    break;
            }

            return;
        }

        await _bot.AnswerCallbackQuery(query.Id, cancellationToken: cancellationToken);
    }

    #endregion
}
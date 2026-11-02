using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Polling;
using Telegram.Bot.Types.Enums;

namespace TelegramHandlerBot.Services;

public class BotBackgroundService : BackgroundService
{
    private readonly ITelegramBotClient _bot;
    private readonly UpdateHandler _updateHandler;
    private readonly ILogger<BotBackgroundService> _logger;

    public BotBackgroundService(
        ITelegramBotClient bot,
        UpdateHandler updateHandler,
        ILogger<BotBackgroundService> logger)
    {
        _bot = bot;
        _updateHandler = updateHandler;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            CleanupTempFolder();

            var me = await _bot.GetMe(stoppingToken);
            _logger.LogInformation("Telegram Bot started successfully. Username: @{Username}, ID: {Id}", me.Username, me.Id);

            var receiverOptions = new ReceiverOptions
            {
                AllowedUpdates = new[]
                {
                    UpdateType.Message,
                    UpdateType.CallbackQuery,
                    UpdateType.MyChatMember,
                    UpdateType.ChannelPost
                },
                DropPendingUpdates = false // Process updates that were sent when bot was offline
            };

            // Start receiving updates
            _bot.StartReceiving(
                updateHandler: async (botClient, update, ct) => 
                {
                    try
                    {
                        await _updateHandler.HandleUpdateAsync(update, ct);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Error occurred handling update ID {UpdateId}", update.Id);
                    }
                },
                errorHandler: async (botClient, exception, ct) => 
                {
                    await _updateHandler.HandleErrorAsync(exception, ct);
                },
                receiverOptions: receiverOptions,
                cancellationToken: stoppingToken
            );

            // Periodic background maintenance loop
            while (!stoppingToken.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromHours(1), stoppingToken);
                CleanupTempFolder(onlyOlderThan: TimeSpan.FromHours(1));
                _updateHandler.CleanupIdleQueues();
            }
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("Telegram Bot background service is stopping.");
        }
        catch (Exception ex)
        {
            _logger.LogCritical(ex, "Failed to start Telegram Bot background service.");
        }
    }

    private void CleanupTempFolder(TimeSpan? onlyOlderThan = null)
    {
        try
        {
            var tempDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "temp");
            if (!Directory.Exists(tempDir))
            {
                return;
            }

            var files = Directory.GetFiles(tempDir);
            int deletedCount = 0;
            var now = DateTime.UtcNow;

            foreach (var file in files)
            {
                try
                {
                    if (onlyOlderThan.HasValue)
                    {
                        var creationTime = File.GetCreationTimeUtc(file);
                        var lastWriteTime = File.GetLastWriteTimeUtc(file);
                        var mostRecent = creationTime > lastWriteTime ? creationTime : lastWriteTime;

                        if (now - mostRecent < onlyOlderThan.Value)
                        {
                            continue;
                        }
                    }

                    File.Delete(file);
                    deletedCount++;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to delete temp file {FilePath}", file);
                }
            }

            if (deletedCount > 0)
            {
                _logger.LogInformation("Temp folder cleaned up: deleted {Count} old files.", deletedCount);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to cleanup temp folder.");
        }
    }
}

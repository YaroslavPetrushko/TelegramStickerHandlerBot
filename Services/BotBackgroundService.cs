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
                AllowedUpdates = new[] { UpdateType.Message, UpdateType.CallbackQuery },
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

            // Wait until cancelled
            await Task.Delay(Timeout.Infinite, stoppingToken);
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

    private void CleanupTempFolder()
    {
        try
        {
            var tempDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "temp");
            if (Directory.Exists(tempDir))
            {
                var files = Directory.GetFiles(tempDir);
                int deletedCount = 0;
                foreach (var file in files)
                {
                    try
                    {
                        File.Delete(file);
                        deletedCount++;
                    }
                    catch (Exception fileEx)
                    {
                        _logger.LogWarning(fileEx, "Failed to delete old temp file: {Path}", file);
                    }
                }
                if (deletedCount > 0)
                {
                    _logger.LogInformation("Cleaned up {Count} legacy files from temp folder: {Path}", deletedCount, tempDir);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to clean up temp folder on startup.");
        }
    }
}

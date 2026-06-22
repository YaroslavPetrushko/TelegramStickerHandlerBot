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
}

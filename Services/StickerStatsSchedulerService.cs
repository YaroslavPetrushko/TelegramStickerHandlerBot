using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;

namespace TelegramHandlerBot.Services;

public class StickerStatsSchedulerService : BackgroundService
{
    private readonly ITelegramBotClient _bot;
    private readonly UserSettingsService _userSettingsService;
    private readonly ILogger<StickerStatsSchedulerService> _logger;

    public StickerStatsSchedulerService(
        ITelegramBotClient bot,
        UserSettingsService userSettingsService,
        ILogger<StickerStatsSchedulerService> logger)
    {
        _bot = bot;
        _userSettingsService = userSettingsService;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("StickerStatsSchedulerService background worker started.");

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(2));

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await CheckAndSendDueRemindersAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred during stickerpack stats scheduler tick.");
            }

            try
            {
                await timer.WaitForNextTickAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        _logger.LogInformation("StickerStatsSchedulerService background worker stopped.");
    }

    private async Task CheckAndSendDueRemindersAsync(CancellationToken cancellationToken)
    {
        var nowUtc = DateTime.UtcNow;
        var duePacks = _userSettingsService.GetDuePacksForReminder(nowUtc);

        if (duePacks.Count == 0) return;

        _logger.LogInformation("Found {Count} sticker packs due for reminder.", duePacks.Count);

        foreach (var pack in duePacks)
        {
            if (cancellationToken.IsCancellationRequested) break;

            try
            {
                var settings = _userSettingsService.GetSettings(pack.OwnerUserId);

                var reminderText = settings.Language == BotLanguage.UA
                    ? $"⏰ *Час оновити статистику стікерпака!*\n\n" +
                      $"• Пак: *{pack.Title}*\n" +
                      $"• Посилання: `https://t.me/addstickers/{pack.ShortName}`\n\n" +
                      $"1. Натисніть кнопку нижче, щоб перейти до @Stickers\n" +
                      $"2. Надішліть команду `/packstats` та оберіть `{pack.ShortName}`\n" +
                      $"3. Перешліть отримане повідомлення зі статистикою сюди — бот автоматично оновить пост у каналі!"
                    : $"⏰ *Time to update sticker pack statistics!*\n\n" +
                      $"• Pack: *{pack.Title}*\n" +
                      $"• Link: `https://t.me/addstickers/{pack.ShortName}`\n\n" +
                      $"1. Click the button below to open @Stickers\n" +
                      $"2. Send `/packstats` and choose `{pack.ShortName}`\n" +
                      $"3. Forward the response message here — the bot will update the channel post automatically!";

                var keyboard = new InlineKeyboardMarkup(new[]
                {
                    new[]
                    {
                        InlineKeyboardButton.WithUrl(
                            settings.Language == BotLanguage.UA ? "🤖 Відкрити @Stickers" : "🤖 Open @Stickers",
                            "https://t.me/Stickers")
                    }
                });

                await _bot.SendMessage(
                    pack.OwnerUserId,
                    reminderText,
                    ParseMode.Markdown,
                    replyMarkup: keyboard,
                    cancellationToken: cancellationToken
                );

                // Advance to next reminder
                var nextReminder = StickerPackManagerService.CalculateNextReminder(
                    pack.UpdateInterval,
                    pack.CustomIntervalHours,
                    nowUtc);

                _userSettingsService.UpdatePackReminderSchedule(pack.Id, nextReminder, nowUtc);

                _logger.LogInformation("Sent reminder for pack {ShortName} to user {UserId}. Next reminder: {NextUtc}",
                    pack.ShortName, pack.OwnerUserId, nextReminder);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to send reminder for pack {ShortName} (ID: {PackId}) to user {UserId}.",
                    pack.ShortName, pack.Id, pack.OwnerUserId);

                // Postpone by 1 hour on error to avoid tight error loops
                _userSettingsService.UpdatePackReminderSchedule(pack.Id, nowUtc.AddHours(1), null);
            }
        }
    }
}

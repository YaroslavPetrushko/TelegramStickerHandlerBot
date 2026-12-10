using System.Text;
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

        // Group due packs by user to avoid notification flood
        var userGroups = duePacks.GroupBy(p => p.OwnerUserId).ToList();

        foreach (var group in userGroups)
        {
            if (cancellationToken.IsCancellationRequested) break;

            var userId = group.Key;
            var packs = group.ToList();
            var settings = _userSettingsService.GetSettings(userId);

            try
            {
                if (packs.Count == 1)
                {
                    // Single pack reminder
                    var pack = packs[0];
                    var safeTitle = StickerStatsFormatter.EscapeMarkdownLinkTitle(
                        string.IsNullOrWhiteSpace(pack.Title) ? pack.ShortName : pack.Title);

                    var reminderText = settings.Language == BotLanguage.UA
                        ? $"⏰ *Час оновити статистику стікерпака!*\n\n" +
                          $"• Пак: [{safeTitle}](https://t.me/addstickers/{pack.ShortName})\n" +
                          $"• Коротке ім'я: `{pack.ShortName}`\n\n" +
                          $"👉 *Що потрібно зробити:*\n" +
                          $"1. Натисніть кнопку нижче, щоб перейти до @Stickers\n" +
                          $"2. Надішліть команду `/packstats` та оберіть `{pack.ShortName}`\n" +
                          $"3. Перешліть отримане повідомлення зі статистикою сюди — бот автоматично оновить пост у каналі!"
                        : $"⏰ *Time to update sticker pack statistics!*\n\n" +
                          $"• Pack: [{safeTitle}](https://t.me/addstickers/{pack.ShortName})\n" +
                          $"• Short name: `{pack.ShortName}`\n\n" +
                          $"👉 *What to do:*\n" +
                          $"1. Click the button below to open @Stickers\n" +
                          $"2. Send `/packstats` and select `{pack.ShortName}`\n" +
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
                        userId,
                        reminderText,
                        ParseMode.Markdown,
                        replyMarkup: keyboard,
                        cancellationToken: cancellationToken
                    );
                }
                else
                {
                    // Consolidated multi-pack reminder
                    var sb = new StringBuilder();

                    if (settings.Language == BotLanguage.UA)
                    {
                        sb.AppendLine("⏰ *Час оновити статистику ваших стікерпаків!*");
                        sb.AppendLine();
                        sb.AppendLine("Настав запланований час для оновлення статистики наступних наборів:");
                        for (int i = 0; i < packs.Count; i++)
                        {
                            var p = packs[i];
                            var safeTitle = StickerStatsFormatter.EscapeMarkdownLinkTitle(
                                string.IsNullOrWhiteSpace(p.Title) ? p.ShortName : p.Title);
                            sb.AppendLine($"{i + 1}. [{safeTitle}](https://t.me/addstickers/{p.ShortName}) — `{p.ShortName}`");
                        }
                        sb.AppendLine();
                        sb.AppendLine("👉 *Що потрібно зробити:*");
                        sb.AppendLine("1. Натисніть кнопку нижче, щоб відкрити @Stickers.");
                        sb.AppendLine("2. Для кожного паку надішліть `/packstats` та виберіть його зі списку.");
                        sb.AppendLine("3. По черзі перешліть отримані відповіді сюди — бот автоматично розпізнає кожен пак і оновить відповідні пости у вашому каналі!");
                    }
                    else
                    {
                        sb.AppendLine("⏰ *Time to update your sticker pack statistics!*");
                        sb.AppendLine();
                        sb.AppendLine("Scheduled update time has arrived for the following sticker packs:");
                        for (int i = 0; i < packs.Count; i++)
                        {
                            var p = packs[i];
                            var safeTitle = StickerStatsFormatter.EscapeMarkdownLinkTitle(
                                string.IsNullOrWhiteSpace(p.Title) ? p.ShortName : p.Title);
                            sb.AppendLine($"{i + 1}. [{safeTitle}](https://t.me/addstickers/{p.ShortName}) — `{p.ShortName}`");
                        }
                        sb.AppendLine();
                        sb.AppendLine("👉 *What to do:*");
                        sb.AppendLine("1. Click the button below to open @Stickers.");
                        sb.AppendLine("2. For each pack, send `/packstats` and select it from the list.");
                        sb.AppendLine("3. Forward each response here — the bot will recognize each pack and update your channel posts!");
                    }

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
                        userId,
                        sb.ToString().TrimEnd(),
                        ParseMode.Markdown,
                        replyMarkup: keyboard,
                        cancellationToken: cancellationToken
                    );
                }

                // Advance schedule for all processed packs
                foreach (var pack in packs)
                {
                    var nextReminder = StickerPackManagerService.CalculateNextReminder(
                        pack.UpdateInterval,
                        pack.CustomIntervalHours,
                        nowUtc);

                    _userSettingsService.UpdatePackReminderSchedule(pack.Id, nextReminder, nowUtc);

                    _logger.LogInformation("Scheduled next reminder for pack {ShortName} (user {UserId}): {NextUtc}",
                        pack.ShortName, userId, nextReminder);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to send reminders to user {UserId} for {Count} packs.", userId, packs.Count);

                // Postpone by 1 hour on error to avoid tight error loops
                foreach (var pack in packs)
                {
                    _userSettingsService.UpdatePackReminderSchedule(pack.Id, nowUtc.AddHours(1), null);
                }
            }
        }
    }
}

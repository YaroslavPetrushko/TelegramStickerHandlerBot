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
                    var safeTitle = StickerStatsFormatter.EscapeHtml(
                        string.IsNullOrWhiteSpace(pack.Title) ? pack.ShortName : pack.Title);
                    var packLink = $"https://t.me/addstickers/{Uri.EscapeDataString(pack.ShortName)}";
                    var safeShortName = StickerStatsFormatter.EscapeHtml(pack.ShortName);

                    var reminderText = Localization.Format(
                        "ReminderSinglePack",
                        settings.LanguageCode,
                        packLink,
                        safeTitle,
                        safeShortName);

                    var keyboard = new InlineKeyboardMarkup(new[]
                    {
                        new[]
                        {
                            InlineKeyboardButton.WithUrl(
                                Localization.Get("BtnOpenStickersBot", settings.LanguageCode),
                                "https://t.me/Stickers")
                        }
                    });

                    await _bot.SendMessage(
                        userId,
                        reminderText,
                        ParseMode.Html,
                        replyMarkup: keyboard,
                        cancellationToken: cancellationToken
                    );
                }
                else
                {
                    // Consolidated multi-pack reminder
                    var sb = new StringBuilder();
                    sb.AppendLine(Localization.Get("ReminderMultiHeader", settings.LanguageCode));
                    sb.AppendLine();
                    for (int i = 0; i < packs.Count; i++)
                    {
                        var p = packs[i];
                        var safeTitle = StickerStatsFormatter.EscapeHtml(
                            string.IsNullOrWhiteSpace(p.Title) ? p.ShortName : p.Title);
                        var pLink = $"https://t.me/addstickers/{Uri.EscapeDataString(p.ShortName)}";
                        sb.AppendLine($"{i + 1}. <a href=\"{pLink}\">{safeTitle}</a> — <code>{StickerStatsFormatter.EscapeHtml(p.ShortName)}</code>");
                    }
                    sb.AppendLine();
                    sb.Append(Localization.Get("ReminderMultiFooter", settings.LanguageCode));

                    var keyboard = new InlineKeyboardMarkup(new[]
                    {
                        new[]
                        {
                            InlineKeyboardButton.WithUrl(
                                Localization.Get("BtnOpenStickersBot", settings.LanguageCode),
                                "https://t.me/Stickers")
                        }
                    });

                    await _bot.SendMessage(
                        userId,
                        sb.ToString().TrimEnd(),
                        ParseMode.Html,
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

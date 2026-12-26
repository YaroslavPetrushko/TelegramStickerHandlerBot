using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Telegram.Bot;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Types;
using Telegram.Bot.Types.Enums;
using Telegram.Bot.Types.ReplyMarkups;

namespace TelegramHandlerBot.Services;

public class AddPackSession
{
    public long UserId { get; set; }
    public long? ChannelId { get; set; }
    public string? ShortName { get; set; }
    public string? Title { get; set; }
    public DateTime? CreatedDate { get; set; }
    public int? ChannelMessageId { get; set; }
    public int Step { get; set; } = 1; // 1: pack name/sticker, 2: created date, 3: channel post ref, 4: update frequency
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class StickerPackManagerService
{
    private readonly ITelegramBotClient _bot;
    private readonly UserSettingsService _userSettingsService;
    private readonly ILogger<StickerPackManagerService> _logger;
    private readonly ConcurrentDictionary<long, AddPackSession> _sessions = new();

    public StickerPackManagerService(
        ITelegramBotClient bot,
        UserSettingsService userSettingsService,
        ILogger<StickerPackManagerService> logger)
    {
        _bot = bot;
        _userSettingsService = userSettingsService;
        _logger = logger;
    }

    public async Task HandleMyChatMemberAsync(ChatMemberUpdated myChatMember, CancellationToken cancellationToken)
    {
        try
        {
            if (myChatMember.Chat.Type != ChatType.Channel) return;

            var channelId = myChatMember.Chat.Id;
            var channelTitle = myChatMember.Chat.Title ?? "Channel";
            var fromUser = myChatMember.From;
            var newMember = myChatMember.NewChatMember;

            var safeChannelTitle = StickerStatsFormatter.EscapeHtml(channelTitle);

            if (newMember is ChatMemberAdministrator admin)
            {
                var canPost = admin.CanPostMessages;
                var canEdit = admin.CanEditMessages;

                _logger.LogInformation("Bot chat member updated in channel {ChannelTitle} ({ChannelId}): Post={CanPost}, Edit={CanEdit}",
                    channelTitle, channelId, canPost, canEdit);

                if (canPost && canEdit)
                {
                    if (fromUser != null && fromUser.Id > 0)
                    {
                        var userSettings = _userSettingsService.GetSettings(fromUser.Id);
                        var config = new UserChannelConfig
                        {
                            UserId = fromUser.Id,
                            ChannelId = channelId,
                            ChannelTitle = channelTitle,
                            IsActive = true,
                            CreatedAtUtc = DateTime.UtcNow
                        };
                        _userSettingsService.UpsertUserChannel(config);

                        var successText = userSettings.Language == BotLanguage.UA
                            ? $"🎉 Канал <b>{safeChannelTitle}</b> успішно підключено!\n\n" +
                              $"Бот має всі необхідні права адміністратора (публікація та редагування повідомлень).\n" +
                              $"Тепер ви можете додавати стікерпаки для відстеження командою /addpack або в меню /packs."
                            : $"🎉 Channel <b>{safeChannelTitle}</b> successfully linked!\n\n" +
                              $"Bot has administrator permissions (post and edit messages).\n" +
                              $"You can now configure stickerpack tracking via /addpack or /packs.";

                        await _bot.SendMessage(
                            fromUser.Id,
                            successText,
                            ParseMode.Html,
                            cancellationToken: cancellationToken
                        );
                    }
                }
                else
                {
                    _userSettingsService.DeactivateUserChannelByChannelId(channelId);

                    if (fromUser != null && fromUser.Id > 0)
                    {
                        var userSettings = _userSettingsService.GetSettings(fromUser.Id);
                        var warnText = userSettings.Language == BotLanguage.UA
                            ? $"⚠️ Бота додано до каналу <b>{safeChannelTitle}</b>, але бракує важливих прав адміністратора:\n" +
                              $"• Публікація повідомлень: {(canPost ? "✅" : "❌")}\n" +
                              $"• Редагування повідомлень: {(canEdit ? "✅" : "❌")}\n\n" +
                              $"Будь ласка, надайте ці права, щоб бот міг публікувати та оновлювати статистику."
                            : $"⚠️ Bot added to channel <b>{safeChannelTitle}</b>, but lacks required administrator permissions:\n" +
                              $"• Post messages: {(canPost ? "✅" : "❌")}\n" +
                              $"• Edit messages: {(canEdit ? "✅" : "❌")}\n\n" +
                              $"Please grant these permissions so the bot can publish and update stats.";

                        await _bot.SendMessage(
                            fromUser.Id,
                            warnText,
                            ParseMode.Html,
                            cancellationToken: cancellationToken
                        );
                    }
                }
            }
            else if (newMember is ChatMemberLeft or ChatMemberBanned or ChatMemberMember or ChatMemberRestricted)
            {
                _logger.LogInformation("Bot removed or demoted in channel {ChannelTitle} ({ChannelId}). Deactivating channel link.",
                    channelTitle, channelId);
                _userSettingsService.DeactivateUserChannelByChannelId(channelId);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error handling MyChatMember update.");
        }
    }

    public async Task StartAddPackWizardAsync(long chatId, long userId, CancellationToken cancellationToken)
    {
        var settings = _userSettingsService.GetSettings(userId);
        var userChannel = _userSettingsService.GetUserChannel(userId);

        if (userChannel == null || !userChannel.IsActive)
        {
            var noChannelText = settings.Language == BotLanguage.UA
                ? "⚠️ <b>Канал статистики ще не підключено!</b>\n\n" +
                  "Будь ласка, спочатку додайте цього бота до свого каналу як адміністратора з правами <b>Публікація</b> та <b>Редагування повідомлень</b>.\n" +
                  "Після додавання бот автоматично надішле вам підтвердження сюди."
                : "⚠️ <b>Statistics channel is not linked yet!</b>\n\n" +
                  "Please first add this bot to your channel as an administrator with <b>Post messages</b> and <b>Edit messages</b> rights.\n" +
                  "After adding, the bot will automatically notify you here.";

            await _bot.SendMessage(chatId, noChannelText, ParseMode.Html, cancellationToken: cancellationToken);
            return;
        }

        var session = new AddPackSession
        {
            UserId = userId,
            ChannelId = userChannel.ChannelId,
            Step = 1
        };
        _sessions[userId] = session;

        var promptText = settings.Language == BotLanguage.UA
            ? "📦 <b>Крок 1 з 4: Вибір стікерпака</b>\n\n" +
              "Надішліть мені будь-який стікер із вашого паку або текстове посилання вигляду <code>https://t.me/addstickers/YourPackName</code> (або просто назву паку):"
            : "📦 <b>Step 1 of 4: Select Sticker Pack</b>\n\n" +
              "Send me any sticker from your pack, or a link like <code>https://t.me/addstickers/YourPackName</code> (or just the pack name):";

        var keyboard = new InlineKeyboardMarkup(new[]
        {
            new[] { InlineKeyboardButton.WithCallbackData(settings.Language == BotLanguage.UA ? "❌ Скасувати" : "❌ Cancel", "addpack_cancel") }
        });

        await _bot.SendMessage(chatId, promptText, ParseMode.Html, replyMarkup: keyboard, cancellationToken: cancellationToken);
    }

    public async Task<bool> HandleAddPackInputAsync(Message message, CancellationToken cancellationToken)
    {
        var userId = message.From?.Id ?? 0;
        if (userId <= 0 || !_sessions.TryGetValue(userId, out var session))
        {
            return false;
        }

        // Cleanup expired session (> 15 min)
        if ((DateTime.UtcNow - session.CreatedAt).TotalMinutes > 15)
        {
            _sessions.TryRemove(userId, out _);
            return false;
        }

        var settings = _userSettingsService.GetSettings(userId);

        if (session.Step == 1)
        {
            var shortName = StickerStatsParser.ExtractShortName(message);
            if (string.IsNullOrWhiteSpace(shortName))
            {
                var errorText = settings.Language == BotLanguage.UA
                    ? "❌ Не вдалося розпізнати стікерпак. Будь ласка, надішліть стікер або дійсне посилання `t.me/addstickers/...`"
                    : "❌ Could not recognize sticker pack. Please send a sticker or a valid link `t.me/addstickers/...`";
                await _bot.SendMessage(message.Chat.Id, errorText, cancellationToken: cancellationToken);
                return true;
            }

            try
            {
                var stickerSet = await _bot.GetStickerSet(shortName, cancellationToken);
                session.ShortName = stickerSet.Name;
                session.Title = stickerSet.Title;
                session.Step = 2;

                var safeSessionTitle = StickerStatsFormatter.EscapeHtml(session.Title);
                var safeSessionShortName = StickerStatsFormatter.EscapeHtml(session.ShortName);
                var promptDate = settings.Language == BotLanguage.UA
                    ? $"✅ Знайдено стікерпак: <b>{safeSessionTitle}</b> (<code>{safeSessionShortName}</code>)\n\n" +
                      "📅 <b>Крок 2 з 4: Дата створення паку</b>\n" +
                      "Вкажіть дату створення у форматі <code>дд.мм.рррр</code> (наприклад, <code>24.06.2024</code>) або натисніть кнопку <b>Сьогодні</b>:"
                    : $"✅ Found sticker pack: <b>{safeSessionTitle}</b> (<code>{safeSessionShortName}</code>)\n\n" +
                      "📅 <b>Step 2 of 4: Pack Creation Date</b>\n" +
                      "Enter the creation date in <code>dd.MM.yyyy</code> format (e.g. <code>24.06.2024</code>) or click <b>Today</b>:";

                var keyboard = new InlineKeyboardMarkup(new[]
                {
                    new[] { InlineKeyboardButton.WithCallbackData(settings.Language == BotLanguage.UA ? "📅 Сьогодні" : "📅 Today", "addpack_date_today") },
                    new[] { InlineKeyboardButton.WithCallbackData(settings.Language == BotLanguage.UA ? "❌ Скасувати" : "❌ Cancel", "addpack_cancel") }
                });

                await _bot.SendMessage(message.Chat.Id, promptDate, ParseMode.Html, replyMarkup: keyboard, cancellationToken: cancellationToken);
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to get sticker set {ShortName}", shortName);
                var safeShortName = StickerStatsFormatter.EscapeHtml(shortName);
                var notFoundText = settings.Language == BotLanguage.UA
                    ? $"❌ Стікерпак <code>{safeShortName}</code> не знайдено в Telegram. Перевірте правильність назви або надішліть стікер напряму."
                    : $"❌ Sticker pack <code>{safeShortName}</code> was not found in Telegram. Check the name or send a sticker directly.";
                await _bot.SendMessage(message.Chat.Id, notFoundText, ParseMode.Html, cancellationToken: cancellationToken);
                return true;
            }
        }
        else if (session.Step == 2)
        {
            var text = (message.Text ?? string.Empty).Trim();
            if (DateTime.TryParseExact(text, new[] { "dd.MM.yyyy", "dd/MM/yyyy", "yyyy-MM-dd" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate))
            {
                session.CreatedDate = parsedDate;
                await AdvanceToStep3Async(message.Chat.Id, session, settings, cancellationToken);
                return true;
            }

            var invalidDateText = settings.Language == BotLanguage.UA
                ? "❌ Невірний формат дати. Введіть дату у форматі <code>дд.мм.рррр</code> (наприклад, <code>15.05.2024</code>) або скористайтеся кнопкою <b>Сьогодні</b>:"
                : "❌ Invalid date format. Enter in <code>dd.MM.yyyy</code> format (e.g. <code>15.05.2024</code>) or use <b>Today</b> button:";
            await _bot.SendMessage(message.Chat.Id, invalidDateText, ParseMode.Html, cancellationToken: cancellationToken);
            return true;
        }
        else if (session.Step == 3)
        {
            if (StickerStatsParser.TryParseChannelPostReference(message, out var messageId))
            {
                session.ChannelMessageId = messageId;
                await AdvanceToStep4Async(message.Chat.Id, session, settings, cancellationToken);
                return true;
            }

            var invalidPostText = settings.Language == BotLanguage.UA
                ? "❌ Не вдалося розпізнати повідомлення. Перешліть пост із каналу, надішліть його Message ID, або натисніть кнопку <b>🆕 Створити новий пост</b>:"
                : "❌ Could not recognize channel message. Forward post from channel, send its Message ID, or click <b>🆕 Create new post</b>:";
            await _bot.SendMessage(message.Chat.Id, invalidPostText, ParseMode.Html, cancellationToken: cancellationToken);
            return true;
        }

        return false;
    }

    public async Task<bool> HandleCallbackAsync(CallbackQuery callback, CancellationToken cancellationToken)
    {
        var data = callback.Data ?? string.Empty;
        var userId = callback.From.Id;
        var chatId = callback.Message?.Chat.Id ?? userId;
        var messageId = callback.Message?.Id ?? 0;
        var settings = _userSettingsService.GetSettings(userId);

        if (data == "noop")
        {
            await _bot.AnswerCallbackQuery(callback.Id, cancellationToken: cancellationToken);
            return true;
        }

        if (data == "addpack_cancel")
        {
            _sessions.TryRemove(userId, out _);
            await _bot.AnswerCallbackQuery(callback.Id, "Скасовано / Cancelled", cancellationToken: cancellationToken);
            var text = settings.Language == BotLanguage.UA ? "❌ Додавання стікерпака скасовано." : "❌ Adding sticker pack cancelled.";
            if (callback.Message != null)
            {
                await _bot.EditMessageText(chatId, callback.Message.Id, text, cancellationToken: cancellationToken);
            }
            return true;
        }

        if (data == "addpack_date_today")
        {
            if (_sessions.TryGetValue(userId, out var session) && session.Step == 2)
            {
                session.CreatedDate = DateTime.UtcNow.Date;
                await _bot.AnswerCallbackQuery(callback.Id, "Встановлено дату / Date set", cancellationToken: cancellationToken);
                await AdvanceToStep3Async(chatId, session, settings, cancellationToken);
                return true;
            }

            var expiredText = settings.Language == BotLanguage.UA ? "⏱ Сесія застаріла. Запустіть /addpack ще раз." : "⏱ Session expired. Run /addpack again.";
            await _bot.AnswerCallbackQuery(callback.Id, expiredText, cancellationToken: cancellationToken);
            return true;
        }

        if (data == "addpack_post_new")
        {
            if (_sessions.TryGetValue(userId, out var session) && session.Step == 3)
            {
                session.ChannelMessageId = null; // Will create new post
                await _bot.AnswerCallbackQuery(callback.Id, "Новий пост / New post", cancellationToken: cancellationToken);
                await AdvanceToStep4Async(chatId, session, settings, cancellationToken);
                return true;
            }

            var expiredText = settings.Language == BotLanguage.UA ? "⏱ Сесія застаріла. Запустіть /addpack ще раз." : "⏱ Session expired. Run /addpack again.";
            await _bot.AnswerCallbackQuery(callback.Id, expiredText, cancellationToken: cancellationToken);
            return true;
        }

        if (data.StartsWith("addpack_freq:"))
        {
            if (_sessions.TryGetValue(userId, out var session) && session.Step == 4)
            {
                var freqCode = data.Substring("addpack_freq:".Length);
                var interval = freqCode switch
                {
                    "daily" => StatsUpdateInterval.Daily,
                    "monthly" => StatsUpdateInterval.MonthlyFirstDay,
                    "custom12" => StatsUpdateInterval.CustomHours,
                    "manual" => StatsUpdateInterval.Manual,
                    _ => StatsUpdateInterval.Daily
                };
                var customHours = freqCode == "custom12" ? 12 : 24;

                var nextReminder = CalculateNextReminder(interval, customHours);

                var pack = new TrackedStickerPack
                {
                    OwnerUserId = session.UserId,
                    ShortName = session.ShortName!,
                    Title = session.Title!,
                    CreatedDate = session.CreatedDate ?? DateTime.UtcNow.Date,
                    ChannelId = session.ChannelId,
                    ChannelMessageId = session.ChannelMessageId,
                    UpdateInterval = interval,
                    CustomIntervalHours = customHours,
                    NextReminderUtc = nextReminder
                };

                var packId = _userSettingsService.UpsertStickerPack(pack);
                pack.Id = packId;
                _sessions.TryRemove(userId, out _);

                await _bot.AnswerCallbackQuery(callback.Id, "Збережено / Saved", cancellationToken: cancellationToken);

                // Publish or sync initial message in channel
                var (success, msgId, error) = await PublishOrUpdateChannelPostAsync(pack, cancellationToken);
                var safePackTitle = StickerStatsFormatter.EscapeHtml(pack.Title);
                var safeShortName = StickerStatsFormatter.EscapeHtml(pack.ShortName);
                var safeError = StickerStatsFormatter.EscapeHtml(error);

                var completionText = settings.Language == BotLanguage.UA
                    ? $"🎉 <b>Стікерпак успішно додано до відстеження!</b>\n\n" +
                      $"• Назва: <b>{safePackTitle}</b>\n" +
                      $"• Коротке ім'я: <code>{safeShortName}</code>\n" +
                      $"• Дата створення: {pack.CreatedDate:dd.MM.yyyy}\n" +
                      $"• Частота нагадувань: {FormatIntervalName(interval, customHours, BotLanguage.UA)}\n" +
                      $"• Пост у каналі: {(success ? $"✅ Синхронізовано (ID: {msgId})" : $"⚠️ Помилка: {safeError}")}\n\n" +
                      $"👉 Коли настане час оновлення, бот надішле вам нагадування. Ви також можете в будь-який момент переслати звіт від @Stickers сюди."
                    : $"🎉 <b>Sticker pack added to tracking!</b>\n\n" +
                      $"• Title: <b>{safePackTitle}</b>\n" +
                      $"• Short name: <code>{safeShortName}</code>\n" +
                      $"• Created date: {pack.CreatedDate:dd.MM.yyyy}\n" +
                      $"• Reminder interval: {FormatIntervalName(interval, customHours, BotLanguage.ENG)}\n" +
                      $"• Channel post: {(success ? $"✅ Synced (ID: {msgId})" : $"⚠️ Error: {safeError}")}\n\n" +
                      $"👉 When it's time to update, the bot will remind you. You can also forward @Stickers stats here at any time.";

                if (callback.Message != null)
                {
                    await _bot.EditMessageText(chatId, callback.Message.Id, completionText, ParseMode.Html, cancellationToken: cancellationToken);
                }
                else
                {
                    await _bot.SendMessage(chatId, completionText, ParseMode.Html, cancellationToken: cancellationToken);
                }
                return true;
            }

            var expiredText = settings.Language == BotLanguage.UA ? "⏱ Сесія застаріла. Запустіть /addpack ще раз." : "⏱ Session expired. Run /addpack again.";
            await _bot.AnswerCallbackQuery(callback.Id, expiredText, cancellationToken: cancellationToken);
            return true;
        }

        // Apply stats to specific pack from interactive selection
        if (data.StartsWith("pack_apply_stats:"))
        {
            var parts = data.Split(':');
            if (parts.Length >= 5 &&
                long.TryParse(parts[1], out var packId) &&
                long.TryParse(parts[2], out var used) &&
                long.TryParse(parts[3], out var installed) &&
                long.TryParse(parts[4], out var deleted))
            {
                var pack = _userSettingsService.GetTrackedPackById(packId);
                if (pack != null && pack.OwnerUserId == userId)
                {
                    await ApplyStatsToPackAsync(pack, used, installed, deleted, chatId, callback.Message?.Id, settings, cancellationToken);
                    await _bot.AnswerCallbackQuery(callback.Id, "Статистику застосовано / Stats applied", cancellationToken: cancellationToken);
                    return true;
                }
            }

            await _bot.AnswerCallbackQuery(callback.Id, cancellationToken: cancellationToken);
            return true;
        }

        // Pagination for packs list
        if (data.StartsWith("pack_page:"))
        {
            if (int.TryParse(data.Substring("pack_page:".Length), out var targetPage))
            {
                await SendPacksMenuAsync(chatId, userId, messageId, cancellationToken, targetPage);
            }
            await _bot.AnswerCallbackQuery(callback.Id, cancellationToken: cancellationToken);
            return true;
        }

        // View single pack action menu
        if (data.StartsWith("pack_view:"))
        {
            var parts = data.Split(':');
            if (parts.Length >= 2 && long.TryParse(parts[1], out var pId))
            {
                var pageNum = parts.Length >= 3 && int.TryParse(parts[2], out var pg) ? pg : 1;
                var pack = _userSettingsService.GetTrackedPackById(pId);
                if (pack != null && pack.OwnerUserId == userId && messageId > 0)
                {
                    await SendPackActionsMenuAsync(chatId, userId, messageId, pack, pageNum, cancellationToken);
                }
            }
            await _bot.AnswerCallbackQuery(callback.Id, cancellationToken: cancellationToken);
            return true;
        }

        // Refresh stats for a pack
        if (data.StartsWith("pack_sync:"))
        {
            var parts = data.Split(':');
            TrackedStickerPack? pack = null;
            if (parts.Length >= 2 && long.TryParse(parts[1], out var pId))
            {
                pack = _userSettingsService.GetTrackedPackById(pId);
            }
            else if (parts.Length >= 2)
            {
                pack = _userSettingsService.GetTrackedPack(userId, parts[1]);
            }

            if (pack != null && pack.OwnerUserId == userId)
            {
                var (success, msgId, error) = await PublishOrUpdateChannelPostAsync(pack, cancellationToken);
                var alert = success
                    ? (settings.Language == BotLanguage.UA ? "✅ Пост у каналі оновлено!" : "✅ Channel post updated!")
                    : (settings.Language == BotLanguage.UA ? $"❌ Помилка: {error}" : $"❌ Error: {error}");
                await _bot.AnswerCallbackQuery(callback.Id, alert, showAlert: true, cancellationToken: cancellationToken);
            }
            else
            {
                await _bot.AnswerCallbackQuery(callback.Id, cancellationToken: cancellationToken);
            }
            return true;
        }

        // Delete pack from bot DB
        if (data.StartsWith("pack_delete:"))
        {
            var parts = data.Split(':');
            TrackedStickerPack? pack = null;
            var pageNum = 1;

            if (parts.Length >= 2 && long.TryParse(parts[1], out var pId))
            {
                pack = _userSettingsService.GetTrackedPackById(pId);
                if (parts.Length >= 3 && int.TryParse(parts[2], out var pg)) pageNum = pg;
            }
            else if (parts.Length >= 2)
            {
                pack = _userSettingsService.GetTrackedPack(userId, parts[1]);
            }

            if (pack != null && pack.OwnerUserId == userId)
            {
                _userSettingsService.DeleteTrackedPack(userId, pack.ShortName);
                var alert = settings.Language == BotLanguage.UA
                    ? "🗑 Стікерпак видалено з бази бота"
                    : "🗑 Sticker pack removed from bot DB";
                await _bot.AnswerCallbackQuery(callback.Id, alert, showAlert: true, cancellationToken: cancellationToken);

                if (messageId > 0)
                {
                    await SendPacksMenuAsync(chatId, userId, messageId, cancellationToken, pageNum);
                }
            }
            else
            {
                await _bot.AnswerCallbackQuery(callback.Id, cancellationToken: cancellationToken);
            }
            return true;
        }

        if (data == "pack_menu_main")
        {
            if (messageId > 0)
            {
                await SendPacksMenuAsync(chatId, userId, messageId, cancellationToken, 1);
            }
            await _bot.AnswerCallbackQuery(callback.Id, cancellationToken: cancellationToken);
            return true;
        }

        return false;
    }

    private async Task AdvanceToStep3Async(long chatId, AddPackSession session, UserSettings settings, CancellationToken ct)
    {
        session.Step = 3;
        var promptPost = settings.Language == BotLanguage.UA
            ? "🔗 <b>Крок 3 з 4: Прив'язка повідомлення в каналі</b>\n\n" +
              "Оберіть один із варіантів:\n" +
              "1. Перешліть існуючий пост із каналу в цей чат\n" +
              "2. Надішліть посилання на пост (<code>t.me/c/...</code>) або його числовий Message ID\n" +
              "3. Або натисніть кнопку <b>🆕 Створити новий пост</b> (бот створить повідомлення автоматично):"
            : "🔗 <b>Step 3 of 4: Link Channel Message</b>\n\n" +
              "Choose one of the options:\n" +
              "1. Forward existing post from channel into this chat\n" +
              "2. Send link to post (<code>t.me/c/...</code>) or its numeric Message ID\n" +
              "3. Or click <b>🆕 Create new post</b> (bot will post message automatically):";

        var keyboard = new InlineKeyboardMarkup(new[]
        {
            new[] { InlineKeyboardButton.WithCallbackData(settings.Language == BotLanguage.UA ? "🆕 Створити новий пост" : "🆕 Create new post", "addpack_post_new") },
            new[] { InlineKeyboardButton.WithCallbackData(settings.Language == BotLanguage.UA ? "❌ Скасувати" : "❌ Cancel", "addpack_cancel") }
        });

        await _bot.SendMessage(chatId, promptPost, ParseMode.Html, replyMarkup: keyboard, cancellationToken: ct);
    }

    private async Task AdvanceToStep4Async(long chatId, AddPackSession session, UserSettings settings, CancellationToken ct)
    {
        session.Step = 4;
        var promptFreq = settings.Language == BotLanguage.UA
            ? "⏱ <b>Крок 4 з 4: Частота нагадувань про оновлення статистики</b>\n\n" +
              "Як часто бот повинен нагадувати вам про отримання свіжого звіту від @Stickers?\n" +
              "(За замовчуванням о 10:00 за київським часом / 08:00 UTC)"
            : "⏱ <b>Step 4 of 4: Statistics Reminder Frequency</b>\n\n" +
              "How often should the bot remind you to fetch a fresh report from @Stickers?\n" +
              "(Default at 08:00 UTC / 10:00 UTC+2)";

        var keyboard = new InlineKeyboardMarkup(new[]
        {
            new[]
            {
                InlineKeyboardButton.WithCallbackData(settings.Language == BotLanguage.UA ? "📅 Щомісяця (1-го числа)" : "📅 Monthly (1st day)", "addpack_freq:monthly"),
                InlineKeyboardButton.WithCallbackData(settings.Language == BotLanguage.UA ? "📆 Щодня (о 10:00)" : "📆 Daily (08:00 UTC)", "addpack_freq:daily")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(settings.Language == BotLanguage.UA ? "⏱ Кожні 12 годин" : "⏱ Every 12 hours", "addpack_freq:custom12"),
                InlineKeyboardButton.WithCallbackData(settings.Language == BotLanguage.UA ? "✋ Лише вручну" : "✋ Manual only", "addpack_freq:manual")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(settings.Language == BotLanguage.UA ? "❌ Скасувати" : "❌ Cancel", "addpack_cancel")
            }
        });

        await _bot.SendMessage(chatId, promptFreq, ParseMode.Html, replyMarkup: keyboard, cancellationToken: ct);
    }

    /// <summary>
    /// Processes incoming messages that could be statistics forwarded from @Stickers or manual reports.
    /// Intercepts messages intended for stats so they never fall back to regular media encoding.
    /// </summary>
    public async Task<bool> HandleStickersStatsMessageAsync(Message message, CancellationToken cancellationToken)
    {
        // Check if message is related to @Stickers or stats
        if (!StickerStatsParser.IsStickersRelatedMessage(message))
        {
            return false;
        }

        var userId = message.From?.Id ?? 0;
        if (userId <= 0) return false;

        var settings = _userSettingsService.GetSettings(userId);
        var parsed = StickerStatsParser.Parse(message);

        if (!parsed.Success)
        {
            var safeParseError = StickerStatsFormatter.EscapeHtml(parsed.ErrorMessage);
            var parseErrorText = settings.Language == BotLanguage.UA
                ? $"⚠️ Розпізнано звіт статистики від @Stickers, але не вдалося отримати всі дані:\n<i>{safeParseError}</i>\n\n" +
                  $"💡 <b>Порада:</b> Переконайтеся, що повідомлення містить показники використання, встановлення та вилучення.\n" +
                  $"Ви також можете оновити дані вручну командою:\n<code>/setstats &lt;коротке_ім'я_паку&gt; &lt;використано&gt; &lt;встановлено&gt; &lt;видалено&gt;</code>"
                : $"⚠️ Recognized @Stickers statistics report, but failed to extract all metrics:\n<i>{safeParseError}</i>\n\n" +
                  $"💡 <b>Tip:</b> Make sure the message contains usage, installs, and removals.\n" +
                  $"You can also update stats manually:\n<code>/setstats &lt;pack_short_name&gt; &lt;used&gt; &lt;installed&gt; &lt;deleted&gt;</code>";

            await _bot.SendMessage(message.Chat.Id, parseErrorText, ParseMode.Html, cancellationToken: cancellationToken);
            return true;
        }

        var trackedPacks = _userSettingsService.GetTrackedPacks(userId);

        if (trackedPacks.Count == 0)
        {
            var noPacksText = settings.Language == BotLanguage.UA
                ? "ℹ️ Я розпізнав статистику від @Stickers, але у вас ще немає зареєстрованих стікерпаків для відстеження.\nСкористайтеся командою /addpack для додавання."
                : "ℹ️ Recognized @Stickers stats, but you have no tracked sticker packs registered yet.\nUse /addpack to register one.";
            await _bot.SendMessage(message.Chat.Id, noPacksText, cancellationToken: cancellationToken);
            return true;
        }

        TrackedStickerPack? matchedPack = null;
        if (!string.IsNullOrEmpty(parsed.ShortName))
        {
            matchedPack = trackedPacks.FirstOrDefault(p => p.ShortName.Equals(parsed.ShortName, StringComparison.OrdinalIgnoreCase));
        }

        // If not matched by shortName, but user has exactly one pack
        if (matchedPack == null && trackedPacks.Count == 1)
        {
            matchedPack = trackedPacks[0];
        }

        if (matchedPack == null)
        {
            // User has multiple packs and short name was not detected: show interactive pack picker
            var rows = trackedPacks.Select(p => new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    $"📊 {p.Title}",
                    $"pack_apply_stats:{p.Id}:{parsed.Used}:{parsed.Installed}:{parsed.Deleted}")
            }).ToList();

            var promptText = settings.Language == BotLanguage.UA
                ? $"📊 <b>Отримано статистику стікерпака:</b>\n\n" +
                  $"• All time used: {StickerStatsFormatter.FormatNumber(parsed.Used)}\n" +
                  $"• All time installed: {StickerStatsFormatter.FormatNumber(parsed.Installed)}\n" +
                  $"• All time deleted: {StickerStatsFormatter.FormatNumber(parsed.Deleted)}\n\n" +
                  $"Оберіть зі списку нижче, до якого з ваших стікерпаків застосувати ці показники:"
                : $"📊 <b>Received sticker pack statistics:</b>\n\n" +
                  $"• All time used: {StickerStatsFormatter.FormatNumber(parsed.Used)}\n" +
                  $"• All time installed: {StickerStatsFormatter.FormatNumber(parsed.Installed)}\n" +
                  $"• All time deleted: {StickerStatsFormatter.FormatNumber(parsed.Deleted)}\n\n" +
                  $"Select which of your sticker packs to update with these metrics:";

            await _bot.SendMessage(
                message.Chat.Id,
                promptText,
                ParseMode.Html,
                replyMarkup: new InlineKeyboardMarkup(rows),
                cancellationToken: cancellationToken
            );
            return true;
        }

        await ApplyStatsToPackAsync(matchedPack, parsed.Used, parsed.Installed, parsed.Deleted, message.Chat.Id, null, settings, cancellationToken);
        return true;
    }

    private async Task ApplyStatsToPackAsync(
        TrackedStickerPack pack,
        long newUsed,
        long newInstalled,
        long newDeleted,
        long chatId,
        int? editMessageId,
        UserSettings settings,
        CancellationToken cancellationToken)
    {
        var diffUsed = newUsed - pack.AllTimeUsed;
        var diffInstalled = newInstalled - pack.AllTimeInstalled;
        var diffDeleted = newDeleted - pack.AllTimeDeleted;

        pack.AllTimeUsed = newUsed;
        pack.AllTimeInstalled = newInstalled;
        pack.AllTimeDeleted = newDeleted;
        pack.DiffUsed = diffUsed;
        pack.DiffInstalled = diffInstalled;
        pack.DiffDeleted = diffDeleted;
        pack.LastUpdatedUtc = DateTime.UtcNow;

        _userSettingsService.UpdateStickerPackStats(
            pack.Id,
            newUsed,
            newInstalled,
            newDeleted,
            diffUsed,
            diffInstalled,
            diffDeleted,
            DateTime.UtcNow);

        _userSettingsService.RecordStatsHistory(
            pack.Id,
            newUsed,
            newInstalled,
            newDeleted,
            diffUsed,
            diffInstalled,
            diffDeleted);

        // Update channel post
        var (syncSuccess, msgId, syncError) = await PublishOrUpdateChannelPostAsync(pack, cancellationToken);
        var safePackTitle = StickerStatsFormatter.EscapeHtml(pack.Title);
        var safeSyncError = StickerStatsFormatter.EscapeHtml(syncError);

        var responseText = settings.Language == BotLanguage.UA
            ? $"📊 <b>Статистику для паку «{safePackTitle}» оновлено!</b>\n\n" +
              $"• All time used: {StickerStatsFormatter.FormatNumber(pack.AllTimeUsed)} ({StickerStatsFormatter.FormatDiff(diffUsed)})\n" +
              $"• All time installed: {StickerStatsFormatter.FormatNumber(pack.AllTimeInstalled)} ({StickerStatsFormatter.FormatDiff(diffInstalled)})\n" +
              $"• All time deleted: {StickerStatsFormatter.FormatNumber(pack.AllTimeDeleted)} ({StickerStatsFormatter.FormatDiff(diffDeleted, false)})\n\n" +
              $"{(syncSuccess ? $"✅ Повідомлення в каналі оновлено (ID: {msgId})" : $"⚠️ Не вдалося оновити канал: {safeSyncError}")}"
            : $"📊 <b>Statistics updated for «{safePackTitle}»!</b>\n\n" +
              $"• All time used: {StickerStatsFormatter.FormatNumber(pack.AllTimeUsed)} ({StickerStatsFormatter.FormatDiff(diffUsed)})\n" +
              $"• All time installed: {StickerStatsFormatter.FormatNumber(pack.AllTimeInstalled)} ({StickerStatsFormatter.FormatDiff(diffInstalled)})\n" +
              $"• All time deleted: {StickerStatsFormatter.FormatNumber(pack.AllTimeDeleted)} ({StickerStatsFormatter.FormatDiff(diffDeleted, false)})\n\n" +
              $"{(syncSuccess ? $"✅ Channel post updated (ID: {msgId})" : $"⚠️ Failed to update channel: {safeSyncError}")}";

        if (editMessageId.HasValue)
        {
            try
            {
                await _bot.EditMessageText(chatId, editMessageId.Value, responseText, ParseMode.Html, cancellationToken: cancellationToken);
                return;
            }
            catch (ApiRequestException) { }
        }

        await _bot.SendMessage(chatId, responseText, ParseMode.Html, cancellationToken: cancellationToken);
    }

    public async Task<(bool Success, int? MessageId, string? Error)> PublishOrUpdateChannelPostAsync(
        TrackedStickerPack pack,
        CancellationToken cancellationToken)
    {
        if (!pack.ChannelId.HasValue)
        {
            return (false, null, "Канал не прив'язано до цього стікерпака.");
        }

        var channelId = pack.ChannelId.Value;
        var formattedText = StickerStatsFormatter.FormatMessage(pack);

        try
        {
            if (pack.ChannelMessageId.HasValue && pack.ChannelMessageId.Value > 0)
            {
                try
                {
                    await _bot.EditMessageText(
                        channelId,
                        pack.ChannelMessageId.Value,
                        formattedText,
                        parseMode: ParseMode.Html,
                        cancellationToken: cancellationToken
                    );
                    _logger.LogInformation("Successfully updated post {MessageId} in channel {ChannelId} for pack {ShortName}.",
                        pack.ChannelMessageId.Value, channelId, pack.ShortName);
                    return (true, pack.ChannelMessageId.Value, null);
                }
                catch (ApiRequestException apiEx) when (apiEx.Message.Contains("message is not modified", StringComparison.OrdinalIgnoreCase))
                {
                    _logger.LogInformation("Message {MessageId} in channel {ChannelId} was already up to date.",
                        pack.ChannelMessageId.Value, channelId);
                    return (true, pack.ChannelMessageId.Value, null);
                }
                catch (ApiRequestException apiEx) when (apiEx.Message.Contains("message to edit not found", StringComparison.OrdinalIgnoreCase) ||
                                                        apiEx.Message.Contains("message can't be edited", StringComparison.OrdinalIgnoreCase))
                {
                    _logger.LogWarning(apiEx, "Existing message {MessageId} in channel {ChannelId} could not be edited. Creating new post.",
                        pack.ChannelMessageId.Value, channelId);
                }
            }

            // Post new message
            var sent = await _bot.SendMessage(
                channelId,
                formattedText,
                parseMode: ParseMode.Html,
                cancellationToken: cancellationToken
            );

            pack.ChannelMessageId = sent.Id;
            _userSettingsService.UpdateStickerPackMessageId(pack.Id, sent.Id);

            _logger.LogInformation("Created new post {MessageId} in channel {ChannelId} for pack {ShortName}.",
                sent.Id, channelId, pack.ShortName);
            return (true, sent.Id, null);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to publish or update post in channel {ChannelId} for pack {ShortName}.", channelId, pack.ShortName);
            return (false, null, ex.Message);
        }
    }

    /// <summary>
    /// Displays the paginated sticker packs list (10 packs per page: 5 rows x 2 cols).
    /// </summary>
    public async Task SendPacksMenuAsync(
        long chatId,
        long userId,
        int? editMessageId,
        CancellationToken cancellationToken,
        int page = 1)
    {
        var settings = _userSettingsService.GetSettings(userId);
        var userChannel = _userSettingsService.GetUserChannel(userId);
        var packs = _userSettingsService.GetTrackedPacks(userId);

        var channelStatus = userChannel != null && userChannel.IsActive
            ? $"✅ <b>{StickerStatsFormatter.EscapeHtml(userChannel.ChannelTitle)}</b> (<code>{userChannel.ChannelId}</code>)"
            : (settings.Language == BotLanguage.UA ? "❌ Не підключено (додайте бота в канал)" : "❌ Not linked (add bot to channel)");

        const int pageSize = 10; // 5 rows x 2 columns
        var totalPages = Math.Max(1, (int)Math.Ceiling(packs.Count / (double)pageSize));
        page = Math.Clamp(page, 1, totalPages);

        var pagePacks = packs.Skip((page - 1) * pageSize).Take(pageSize).ToList();

        var text = settings.Language == BotLanguage.UA
            ? $"📊 <b>Керування стікерпаками та каналом статистики</b>\n\n" +
              $"• <b>Підключений канал:</b> {channelStatus}\n" +
              $"• <b>Усього паків:</b> {packs.Count} (Сторінка {page}/{totalPages})\n\n" +
              (packs.Count > 0 ? "Оберіть стікерпак нижче для дій:" : "У вас ще немає доданих стікерпаків. Натисніть кнопку нижче, щоб додати.")
            : $"📊 <b>Sticker Pack &amp; Channel Management</b>\n\n" +
              $"• <b>Linked Channel:</b> {channelStatus}\n" +
              $"• <b>Total Packs:</b> {packs.Count} (Page {page}/{totalPages})\n\n" +
              (packs.Count > 0 ? "Select a sticker pack below for actions:" : "No tracked packs yet. Click the button below to add one.");

        var rows = new List<InlineKeyboardButton[]>();

        // 2 buttons per row, up to 5 rows (10 packs per page)
        for (int i = 0; i < pagePacks.Count; i += 2)
        {
            var p1 = pagePacks[i];
            var title1 = p1.Title.Length > 20 ? p1.Title[..19] + "…" : p1.Title;

            if (i + 1 < pagePacks.Count)
            {
                var p2 = pagePacks[i + 1];
                var title2 = p2.Title.Length > 20 ? p2.Title[..19] + "…" : p2.Title;

                rows.Add(new[]
                {
                    InlineKeyboardButton.WithCallbackData($"📦 {title1}", $"pack_view:{p1.Id}:{page}"),
                    InlineKeyboardButton.WithCallbackData($"📦 {title2}", $"pack_view:{p2.Id}:{page}")
                });
            }
            else
            {
                rows.Add(new[]
                {
                    InlineKeyboardButton.WithCallbackData($"📦 {title1}", $"pack_view:{p1.Id}:{page}")
                });
            }
        }

        // Pagination bar (prev, current, next)
        if (totalPages > 1)
        {
            var navRow = new List<InlineKeyboardButton>();

            if (page > 1)
            {
                navRow.Add(InlineKeyboardButton.WithCallbackData("⬅️", $"pack_page:{page - 1}"));
            }
            else
            {
                navRow.Add(InlineKeyboardButton.WithCallbackData("·", "noop"));
            }

            navRow.Add(InlineKeyboardButton.WithCallbackData($"📄 {page} / {totalPages}", "noop"));

            if (page < totalPages)
            {
                navRow.Add(InlineKeyboardButton.WithCallbackData("➡️", $"pack_page:{page + 1}"));
            }
            else
            {
                navRow.Add(InlineKeyboardButton.WithCallbackData("·", "noop"));
            }

            rows.Add(navRow.ToArray());
        }

        // Bottom action buttons
        rows.Add(new[]
        {
            InlineKeyboardButton.WithCallbackData(settings.Language == BotLanguage.UA ? "➕ Додати стікерпак" : "➕ Add Sticker Pack", "start_addpack")
        });

        rows.Add(new[]
        {
            InlineKeyboardButton.WithCallbackData(settings.Language == BotLanguage.UA ? "❌ Закрити" : "❌ Close", $"set_close:{userId}")
        });

        var keyboard = new InlineKeyboardMarkup(rows);

        if (editMessageId.HasValue)
        {
            try
            {
                await _bot.EditMessageText(chatId, editMessageId.Value, text, ParseMode.Html, keyboard, cancellationToken: cancellationToken);
                return;
            }
            catch (ApiRequestException ex) when (ex.Message.Contains("message is not modified")) { return; }
            catch (Exception) { /* fallback to send */ }
        }

        await _bot.SendMessage(chatId, text, ParseMode.Html, replyMarkup: keyboard, cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Displays actions menu for a specific stickerpack.
    /// </summary>
    public async Task SendPackActionsMenuAsync(
        long chatId,
        long userId,
        int messageId,
        TrackedStickerPack pack,
        int page,
        CancellationToken cancellationToken)
    {
        var settings = _userSettingsService.GetSettings(userId);
        var packLink = $"https://t.me/addstickers/{Uri.EscapeDataString(pack.ShortName)}";
        var rawTitle = string.IsNullOrWhiteSpace(pack.Title) ? pack.ShortName : pack.Title;
        var safeTitle = StickerStatsFormatter.EscapeHtml(rawTitle);
        var safeShortName = StickerStatsFormatter.EscapeHtml(pack.ShortName);

        var text = settings.Language == BotLanguage.UA
            ? $"⚙️ <b>Керування стікерпаком</b>\n\n" +
              $"• Назва: <a href=\"{packLink}\">{safeTitle}</a>\n" +
              $"• Коротке ім'я: <code>{safeShortName}</code>\n" +
              $"• Дата створення: {pack.CreatedDate:dd.MM.yyyy}\n" +
              $"• All time used: {StickerStatsFormatter.FormatNumber(pack.AllTimeUsed)}\n" +
              $"• All time installed: {StickerStatsFormatter.FormatNumber(pack.AllTimeInstalled)}\n" +
              $"• All time deleted: {StickerStatsFormatter.FormatNumber(pack.AllTimeDeleted)}\n\n" +
              $"❓ <b>Яку дію ви хочете виконати з цим стікерпаком?</b> ({safeTitle})"
            : $"⚙️ <b>Sticker Pack Management</b>\n\n" +
              $"• Title: <a href=\"{packLink}\">{safeTitle}</a>\n" +
              $"• Short name: <code>{safeShortName}</code>\n" +
              $"• Created: {pack.CreatedDate:dd.MM.yyyy}\n" +
              $"• All time used: {StickerStatsFormatter.FormatNumber(pack.AllTimeUsed)}\n" +
              $"• All time installed: {StickerStatsFormatter.FormatNumber(pack.AllTimeInstalled)}\n" +
              $"• All time deleted: {StickerStatsFormatter.FormatNumber(pack.AllTimeDeleted)}\n\n" +
              $"❓ <b>What action do you want to perform with this sticker pack?</b> ({safeTitle})";

        var keyboard = new InlineKeyboardMarkup(new[]
        {
            new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    settings.Language == BotLanguage.UA ? "🔄 Оновити пост у каналі (Refresh Stats)" : "🔄 Refresh Stats",
                    $"pack_sync:{pack.Id}:{page}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    settings.Language == BotLanguage.UA ? "🗑 Видалити з бази бота (Delete from DB)" : "🗑 Delete from bot DB",
                    $"pack_delete:{pack.Id}:{page}")
            },
            new[]
            {
                InlineKeyboardButton.WithCallbackData(
                    settings.Language == BotLanguage.UA ? "🔙 Назад до списку" : "🔙 Back to list",
                    $"pack_page:{page}")
            }
        });

        try
        {
            await _bot.EditMessageText(
                chatId,
                messageId,
                text,
                ParseMode.Html,
                keyboard,
                cancellationToken: cancellationToken
            );
        }
        catch (ApiRequestException ex) when (ex.Message.Contains("message is not modified")) { }
    }

    public static DateTime? CalculateNextReminder(StatsUpdateInterval interval, int customHours = 24, DateTime? fromUtc = null)
    {
        var now = fromUtc ?? DateTime.UtcNow;

        return interval switch
        {
            StatsUpdateInterval.Daily =>
                // 08:00 UTC (10:00 UTC+2)
                now.Hour < 8
                    ? new DateTime(now.Year, now.Month, now.Day, 8, 0, 0, DateTimeKind.Utc)
                    : new DateTime(now.Year, now.Month, now.Day, 8, 0, 0, DateTimeKind.Utc).AddDays(1),

            StatsUpdateInterval.MonthlyFirstDay =>
                // 1st day of next month at 08:00 UTC
                new DateTime(now.Year, now.Month, 1, 8, 0, 0, DateTimeKind.Utc).AddMonths(1),

            StatsUpdateInterval.CustomHours =>
                now.AddHours(customHours > 0 ? customHours : 24),

            StatsUpdateInterval.Manual => null,
            _ => null
        };
    }

    private static string FormatIntervalName(StatsUpdateInterval interval, int customHours, BotLanguage lang)
    {
        return interval switch
        {
            StatsUpdateInterval.Daily => lang == BotLanguage.UA ? "Щодня (о 10:00)" : "Daily (08:00 UTC)",
            StatsUpdateInterval.MonthlyFirstDay => lang == BotLanguage.UA ? "Щомісяця (1-го числа)" : "Monthly (1st day)",
            StatsUpdateInterval.CustomHours => lang == BotLanguage.UA ? $"Кожні {customHours} год" : $"Every {customHours} hours",
            StatsUpdateInterval.Manual => lang == BotLanguage.UA ? "Лише вручну" : "Manual only",
            _ => "Unknown"
        };
    }
}

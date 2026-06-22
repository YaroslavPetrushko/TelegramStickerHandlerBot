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
    private readonly ILogger<UpdateHandler> _logger;

    public UpdateHandler(ITelegramBotClient bot, FFmpegService ffmpegService, ILogger<UpdateHandler> logger)
    {
        _bot = bot;
        _ffmpegService = ffmpegService;
        _logger = logger;
    }

    public async Task HandleUpdateAsync(Update update, CancellationToken cancellationToken)
    {
        // We only handle message updates
        if (update.Message is not { } message)
            return;

        var chatId = message.Chat.Id;
        _logger.LogInformation("Received message '{MessageType}' from chat {ChatId}", message.Type, chatId);

        // Handle /start command or instructions
        if (message.Text is { } text && text.StartsWith("/start"))
        {
            await SendInstructionsAsync(chatId, cancellationToken);
            return;
        }

        // Try to identify media in the message
        string? fileId = null;
        bool isPhoto = false;
        string extension = ".bin";

        if (message.Photo is { Length: > 0 } photoSizes)
        {
            // Get the largest photo size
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

        if (fileId == null)
        {
            // If it's a private chat and not media, send instructions
            if (message.Chat.Type == ChatType.Private)
            {
                await _bot.SendMessage(
                    chatId: chatId,
                    text: "👋 Надішліть мені фото, відео, GIF або медіафайл, і я конвертую його у відеостікер WebM!",
                    replyParameters: new ReplyParameters { MessageId = message.Id },
                    cancellationToken: cancellationToken
                );
            }
            return;
        }

        // Process the media file
        await ProcessMediaToStickerAsync(chatId, message.Id, fileId, isPhoto, extension, cancellationToken);
    }

    private async Task ProcessMediaToStickerAsync(long chatId, int messageId, string fileId, bool isPhoto, string extension, CancellationToken cancellationToken)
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

            // Get file path from Telegram
            var file = await _bot.GetFile(fileId, cancellationToken);
            if (string.IsNullOrEmpty(file.FilePath))
            {
                throw new Exception("Не вдалося отримати шлях до файлу від Telegram.");
            }

            // Create temp directories in the workspace
            var tempDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "temp");
            Directory.CreateDirectory(tempDir);

            tempInputPath = Path.Combine(tempDir, $"{Guid.NewGuid()}{extension}");
            tempOutputPath = Path.Combine(tempDir, $"{Guid.NewGuid()}.webm");

            // Download file from Telegram
            _logger.LogInformation("Downloading file {FileId} to {TempInputPath}", fileId, tempInputPath);
            using (var inputFs = new FileStream(tempInputPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await _bot.DownloadFile(file.FilePath, inputFs, cancellationToken);
            }

            // Convert to WebM using FFmpeg
            _logger.LogInformation("Encoding file {TempInputPath} to sticker format at {TempOutputPath}", tempInputPath, tempOutputPath);
            await _ffmpegService.ConvertToWebmStickerAsync(tempInputPath, tempOutputPath, isPhoto, cancellationToken);

            // Send WebM as sticker
            _logger.LogInformation("Sending WebM sticker to chat {ChatId}", chatId);
            
            using (var outputFs = new FileStream(tempOutputPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                await _bot.SendSticker(
                    chatId: chatId,
                    sticker: InputFile.FromStream(outputFs, "sticker.webm"),
                    replyParameters: new ReplyParameters { MessageId = messageId },
                    cancellationToken: cancellationToken
                );
            }

            // Delete progress message on success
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
            // Cleanup temp files
            TryDeleteFile(tempInputPath);
            TryDeleteFile(tempOutputPath);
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

    private async Task SendInstructionsAsync(long chatId, CancellationToken cancellationToken)
    {
        string instructions = 
            "🎬 *Telegram Media Encoder Bot*\n\n" +
            "Я можу допомогти вам створювати відеостікери (`.webm`) з фото, відео або GIF!\n\n" +
            "👉 *Як користуватись:*\n" +
            "1. Надішліть мені будь-яке фото, відео або GIF анімацію.\n" +
            "2. Я завантажу її, оптимізую розмір (до 512px) і тривалість (до 3 сек).\n" +
            "3. Поверну результат як готовий відеостікер!\n\n" +
            "⚙️ *Технічні вимоги до стікерів (виконуються автоматично):*\n" +
            "• Формат: WebM (VP9 codec)\n" +
            "• Без аудіо\n" +
            "• Максимум 3 секунди тривалості\n" +
            "• Максимум 30 FPS\n" +
            "• Розмір до 256 KB";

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

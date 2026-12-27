namespace TelegramHandlerBot.Services;

public class BotSettings
{
    public string Token { get; set; } = string.Empty;
    public string BotUsername { get; set; } = string.Empty;
    public string AdminId { get; set; } = string.Empty;
    public int OfflineMessageLimitMinutes { get; set; } = 5;
    public int MaxConcurrentEncodes { get; set; } = 2;
    public int MaxUserQueueLimit { get; set; } = 2;
    public int ProcessTimeoutSeconds { get; set; } = 60;
    public string FFmpegPath { get; set; } = string.Empty;
    public string FFprobePath { get; set; } = string.Empty;
    public bool AutoUpdateFFmpeg { get; set; } = true;
    public int FFmpegUpdateCheckHours { get; set; } = 24;
    public string ToolsDirectory { get; set; } = string.Empty;
    public string StringsDirectory { get; set; } = string.Empty;
    public bool? DevProcessingSummary { get; set; }
    public string UpscalerPath { get; set; } = string.Empty;
    public string UpscalerDirectory { get; set; } = string.Empty;
    public bool AutoDownloadUpscaler { get; set; } = true;
    public int MaxConcurrentUpscales { get; set; } = 1;
    public int MaxUpscaleInputDimension { get; set; } = 2048;
    public int UpscaleTileSize { get; set; } = 256;
    public int UpscaleTimeoutSeconds { get; set; } = 180;
}

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Telegram.Bot;
using TelegramHandlerBot.Services;

var builder = Host.CreateApplicationBuilder(args);

// Bind and configure BotSettings
builder.Services.Configure<BotSettings>(builder.Configuration.GetSection("Telegram"));

// Register TelegramBotClient
builder.Services.AddSingleton<ITelegramBotClient>(sp =>
{
    var settings = sp.GetRequiredService<IOptions<BotSettings>>().Value;
    if (string.IsNullOrEmpty(settings.Token) || settings.Token == "SomeToken" || settings.Token == "YOUR_ACTUAL_BOT_TOKEN_HERE")
    {
        throw new InvalidOperationException("Telegram Bot Token is not configured. Please set the token in appsettings.json.");
    }
    return new TelegramBotClient(settings.Token);
});

// Register FFmpeg, Settings, and Update handling services
builder.Services.AddSingleton<FFmpegBootstrapper>();
builder.Services.AddSingleton<UpscalerBootstrapper>();
builder.Services.AddSingleton<FFmpegService>();
builder.Services.AddSingleton<ImageUpscalerService>();
builder.Services.AddSingleton<UserSettingsService>();
builder.Services.AddSingleton<StickerPackManagerService>();
builder.Services.AddSingleton<UpdateHandler>();

// Register the hosted background services
builder.Services.AddHostedService<BotBackgroundService>();
builder.Services.AddHostedService<StickerStatsSchedulerService>();

var host = builder.Build();
var startupLogger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
var botSettings = host.Services.GetRequiredService<IOptions<BotSettings>>().Value;
if (!string.IsNullOrWhiteSpace(botSettings.StringsDirectory))
{
    Localization.Reload(botSettings.StringsDirectory);
}

var loadedCodes = string.Join(", ", Localization.AvailableLocales.Select(l => l.Code));
startupLogger.LogInformation(
    "Loaded {Count} locale(s) ({Locales}) from {Directory}.",
    Localization.AvailableLocales.Count,
    loadedCodes,
    Localization.SourceDirectory ?? "<none>");

foreach (var loadError in Localization.LoadErrors)
{
    startupLogger.LogWarning("Localization load issue: {Error}", loadError);
}

await host.Services.GetRequiredService<FFmpegBootstrapper>().EnsureAvailableAsync();
await host.Services.GetRequiredService<UpscalerBootstrapper>().EnsureAvailableAsync();
await host.RunAsync();
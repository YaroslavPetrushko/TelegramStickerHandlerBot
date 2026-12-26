using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace TelegramHandlerBot.Services;

public sealed record UpscalerManifest(string Tag, DateTime InstalledAtUtc);

public class UpscalerBootstrapper
{
    public const string ReleaseTag = "v0.2.5.0";
    public const string DownloadUrl = "https://github.com/xinntao/Real-ESRGAN/releases/download/v0.2.5.0/realesrgan-ncnn-vulkan-20220424-windows.zip";
    private const string ManifestFileName = "upscaler-manifest.json";

    private static readonly string[] RequiredModels =
    [
        "realesrgan-x4plus.bin",
        "realesrgan-x4plus.param",
        "realesrgan-x4plus-anime.bin",
        "realesrgan-x4plus-anime.param"
    ];

    private static readonly JsonSerializerOptions ManifestJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly ILogger<UpscalerBootstrapper> _logger;
    private readonly BotSettings _settings;
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;

    public UpscalerBootstrapper(
        ILogger<UpscalerBootstrapper> logger,
        IOptions<BotSettings> botSettings,
        HttpClient? httpClient = null)
    {
        _logger = logger;
        _settings = botSettings.Value;
        _ownsHttpClient = httpClient is null;
        _httpClient = httpClient ?? new HttpClient();
    }

    public static string GetExecutableName() =>
        OperatingSystem.IsWindows() ? "realesrgan-ncnn-vulkan.exe" : "realesrgan-ncnn-vulkan";

    public static string ResolveSharedToolsDirectory(BotSettings? settings = null)
    {
        if (!string.IsNullOrWhiteSpace(settings?.UpscalerDirectory))
            return Path.GetFullPath(settings.UpscalerDirectory);

        if (FFmpegBootstrapper.FindRepoRoot() is { } repoRoot)
            return Path.Combine(repoRoot, "tools", "realesrgan", FFmpegBootstrapper.GetPlatformFolder());

        return Path.Combine(AppContext.BaseDirectory, "tools", "realesrgan", FFmpegBootstrapper.GetPlatformFolder());
    }

    public static bool IsInstalledAt(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return false;

        var exePath = Path.Combine(directory, GetExecutableName());
        if (!File.Exists(exePath))
            return false;

        var modelsDir = Path.Combine(directory, "models");
        if (!Directory.Exists(modelsDir))
            return false;

        return RequiredModels.All(m => File.Exists(Path.Combine(modelsDir, m)));
    }

    public async Task EnsureAvailableAsync(CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(_settings.UpscalerPath) && File.Exists(_settings.UpscalerPath))
        {
            _logger.LogInformation("Using explicitly configured AI upscaler binary: {UpscalerPath}", _settings.UpscalerPath);
            return;
        }

        if (!_settings.AutoDownloadUpscaler)
        {
            _logger.LogInformation("AutoDownloadUpscaler is disabled. Skipping Real-ESRGAN bootstrap.");
            return;
        }

        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
        {
            _logger.LogInformation(
                "Automatic Real-ESRGAN download is configured for win-x64 only (detected {Platform}). Using FFmpeg fallback unless UpscalerPath is configured.",
                FFmpegBootstrapper.GetPlatformFolder());
            return;
        }

        var targetDir = ResolveSharedToolsDirectory(_settings);
        if (IsInstalledAt(targetDir))
        {
            _logger.LogDebug("Shared Real-ESRGAN upscaler is already installed at {TargetDir}.", targetDir);
            return;
        }

        string? stagingRoot = null;
        try
        {
            Directory.CreateDirectory(targetDir);
            _logger.LogInformation("Downloading Real-ESRGAN {Tag} (Vulkan portable) into {TargetDir}...", ReleaseTag, targetDir);

            stagingRoot = Path.Combine(Path.GetTempPath(), $"tgbot-realesrgan-{Guid.NewGuid():N}");
            var stagingOutDir = Path.Combine(stagingRoot, "out");
            Directory.CreateDirectory(stagingOutDir);
            var zipPath = Path.Combine(stagingRoot, "realesrgan.zip");

            using (var dlCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                dlCts.CancelAfter(TimeSpan.FromMinutes(5));
                using var dlReq = new HttpRequestMessage(HttpMethod.Get, DownloadUrl);
                dlReq.Headers.UserAgent.ParseAdd("TelegramHandlerBot/1.0");
                using var dlResp = await _httpClient.SendAsync(dlReq, HttpCompletionOption.ResponseHeadersRead, dlCts.Token);
                dlResp.EnsureSuccessStatusCode();

                await using var remoteStream = await dlResp.Content.ReadAsStreamAsync(dlCts.Token);
                await using var localFs = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None);
                await remoteStream.CopyToAsync(localFs, dlCts.Token);
            }

            var fullStagingOut = Path.GetFullPath(stagingOutDir) + Path.DirectorySeparatorChar;
            using (var archive = ZipFile.OpenRead(zipPath))
            {
                foreach (var entry in archive.Entries)
                {
                    var normalized = entry.FullName.Replace('\\', '/').TrimStart('/');
                    if (string.IsNullOrEmpty(normalized) || normalized.EndsWith('/'))
                        continue;

                    string? relativeDest = null;
                    var modelsIdx = normalized.IndexOf("models/", StringComparison.OrdinalIgnoreCase);
                    if (modelsIdx >= 0)
                    {
                        var modelFile = Path.GetFileName(normalized[(modelsIdx + "models/".Length)..]);
                        if (!string.IsNullOrEmpty(modelFile))
                            relativeDest = Path.Combine("models", modelFile);
                    }
                    else
                    {
                        var fileName = Path.GetFileName(normalized);
                        if (fileName.Equals("realesrgan-ncnn-vulkan.exe", StringComparison.OrdinalIgnoreCase) ||
                            fileName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                        {
                            relativeDest = fileName;
                        }
                    }

                    if (relativeDest is null)
                        continue;

                    var destPath = Path.GetFullPath(Path.Combine(stagingOutDir, relativeDest));
                    if (!destPath.StartsWith(fullStagingOut, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException($"Unsafe archive entry path detected: {entry.FullName}");

                    Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
                    entry.ExtractToFile(destPath, overwrite: true);
                }
            }

            if (!IsInstalledAt(stagingOutDir))
                throw new InvalidOperationException("Extracted Real-ESRGAN archive is missing required executable or model files.");

            var targetModelsDir = Path.Combine(targetDir, "models");
            Directory.CreateDirectory(targetModelsDir);

            foreach (var file in Directory.EnumerateFiles(stagingOutDir))
            {
                File.Move(file, Path.Combine(targetDir, Path.GetFileName(file)), overwrite: true);
            }

            foreach (var modelFile in Directory.EnumerateFiles(Path.Combine(stagingOutDir, "models")))
            {
                File.Move(modelFile, Path.Combine(targetModelsDir, Path.GetFileName(modelFile)), overwrite: true);
            }

            var manifest = new UpscalerManifest(ReleaseTag, DateTime.UtcNow);
            await File.WriteAllTextAsync(
                Path.Combine(targetDir, ManifestFileName),
                JsonSerializer.Serialize(manifest, ManifestJsonOptions),
                cancellationToken);

            _logger.LogInformation("Real-ESRGAN {Tag} installed successfully into {TargetDir}.", ReleaseTag, targetDir);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex,
                "Failed to download/install Real-ESRGAN into {TargetDir}. Upscale Mode will fall back to FFmpeg Lanczos + denoise/CAS.",
                targetDir);
        }
        finally
        {
            if (stagingRoot is not null && Directory.Exists(stagingRoot))
            {
                try { Directory.Delete(stagingRoot, recursive: true); } catch { /* best effort */ }
            }
        }
    }

    ~UpscalerBootstrapper()
    {
        if (_ownsHttpClient)
            _httpClient.Dispose();
    }
}

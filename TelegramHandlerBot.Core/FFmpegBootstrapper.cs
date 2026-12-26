using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace TelegramHandlerBot.Services;

public sealed record FFmpegManifest(
    string Tag,
    string Variant,
    DateTime InstalledAtUtc,
    DateTime LastCheckedUtc);

public class FFmpegBootstrapper
{
    private const string LatestReleaseApiUrl = "https://api.github.com/repos/GyanD/codexffmpeg/releases/latest";
    private const string PreferredVariantSuffix = "full_build-shared.zip";
    private const string PreferredVariantName = "full_build-shared";
    private const string ManifestFileName = "ffmpeg-manifest.json";

    private static readonly JsonSerializerOptions ManifestJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    private readonly ILogger<FFmpegBootstrapper> _logger;
    private readonly BotSettings _settings;
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;

    public FFmpegBootstrapper(
        ILogger<FFmpegBootstrapper> logger,
        IOptions<BotSettings> botSettings,
        HttpClient? httpClient = null)
    {
        _logger = logger;
        _settings = botSettings.Value;
        _ownsHttpClient = httpClient is null;
        _httpClient = httpClient ?? new HttpClient();
    }

    public static string GetPlatformFolder()
    {
        if (OperatingSystem.IsWindows())
            return RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "win-arm64" : "win-x64";
        if (OperatingSystem.IsLinux())
            return RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "linux-arm64" : "linux-x64";
        if (OperatingSystem.IsMacOS())
            return RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "osx-arm64" : "osx-x64";

        return "unknown";
    }

    public static string? FindRepoRoot(string? startDirectory = null)
    {
        var current = new DirectoryInfo(startDirectory ?? AppContext.BaseDirectory);
        for (int depth = 0; depth < 6 && current is not null; depth++)
        {
            if (File.Exists(Path.Combine(current.FullName, "TelegramHandlerBot.sln")) ||
                Directory.Exists(Path.Combine(current.FullName, "tools", "ffmpeg")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        return null;
    }

    public static string ResolveSharedToolsDirectory(BotSettings? settings = null)
    {
        if (!string.IsNullOrWhiteSpace(settings?.ToolsDirectory))
            return Path.GetFullPath(settings.ToolsDirectory);

        if (FindRepoRoot() is { } repoRoot)
            return Path.Combine(repoRoot, "tools", "ffmpeg", GetPlatformFolder());

        return Path.Combine(AppContext.BaseDirectory, "tools", "ffmpeg", GetPlatformFolder());
    }

    public async Task EnsureAvailableAsync(CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(_settings.FFmpegPath) &&
            !string.IsNullOrWhiteSpace(_settings.FFprobePath) &&
            File.Exists(_settings.FFmpegPath) &&
            File.Exists(_settings.FFprobePath))
        {
            _logger.LogInformation("Using explicitly configured FFmpeg/FFprobe binaries. Skipping auto-bootstrap.");
            return;
        }

        if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
        {
            _logger.LogInformation(
                "Automatic FFmpeg download is currently configured for win-x64 only (detected {Platform}). Expecting system ffmpeg/ffprobe in PATH.",
                GetPlatformFolder());
            return;
        }

        var targetDir = ResolveSharedToolsDirectory(_settings);
        Directory.CreateDirectory(targetDir);

        var ffmpegExe = Path.Combine(targetDir, "ffmpeg.exe");
        var ffprobeExe = Path.Combine(targetDir, "ffprobe.exe");
        var ffplayExe = Path.Combine(targetDir, "ffplay.exe");
        var manifestPath = Path.Combine(targetDir, ManifestFileName);

        bool binariesExist = File.Exists(ffmpegExe) && File.Exists(ffprobeExe);
        var manifest = TryReadManifest(manifestPath);
        bool hasBloatOrUnmanifested = manifest is null ||
                                      !string.Equals(manifest.Variant, PreferredVariantName, StringComparison.OrdinalIgnoreCase) ||
                                      File.Exists(ffplayExe);
        var checkInterval = TimeSpan.FromHours(Math.Max(1, _settings.FFmpegUpdateCheckHours));
        bool checkDue = _settings.AutoUpdateFFmpeg &&
                        (manifest is null || (DateTime.UtcNow - manifest.LastCheckedUtc) >= checkInterval);

        if (binariesExist && !hasBloatOrUnmanifested && !checkDue)
        {
            _logger.LogDebug("Shared FFmpeg {Tag} ({Variant}) is up to date at {TargetDir}.",
                manifest!.Tag, manifest.Variant, targetDir);
            return;
        }

        if (!binariesExist || _settings.AutoUpdateFFmpeg || hasBloatOrUnmanifested)
        {
            string? stagingRoot = null;
            try
            {
                using var apiCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                apiCts.CancelAfter(TimeSpan.FromSeconds(15));

                using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApiUrl);
                request.Headers.UserAgent.ParseAdd("TelegramHandlerBot/1.0");

                using var response = await _httpClient.SendAsync(request, apiCts.Token);
                response.EnsureSuccessStatusCode();

                using var jsonStream = await response.Content.ReadAsStreamAsync(apiCts.Token);
                using var doc = await JsonDocument.ParseAsync(jsonStream, cancellationToken: apiCts.Token);

                var root = doc.RootElement;
                var tagName = root.GetProperty("tag_name").GetString();
                if (string.IsNullOrWhiteSpace(tagName))
                    throw new InvalidOperationException("GitHub release metadata did not contain a valid tag_name.");

                if (binariesExist && !hasBloatOrUnmanifested &&
                    string.Equals(manifest?.Tag, tagName, StringComparison.OrdinalIgnoreCase))
                {
                    var refreshed = manifest! with { LastCheckedUtc = DateTime.UtcNow };
                    await WriteManifestAsync(manifestPath, refreshed, cancellationToken);
                    _logger.LogInformation("Shared FFmpeg {Tag} ({Variant}) is already the latest release.", tagName, PreferredVariantName);
                    return;
                }

                string? downloadUrl = null;
                string? assetName = null;
                foreach (var asset in root.GetProperty("assets").EnumerateArray())
                {
                    var name = asset.GetProperty("name").GetString();
                    if (name is not null && name.EndsWith(PreferredVariantSuffix, StringComparison.OrdinalIgnoreCase))
                    {
                        downloadUrl = asset.GetProperty("browser_download_url").GetString();
                        assetName = name;
                        break;
                    }
                }

                if (string.IsNullOrWhiteSpace(downloadUrl))
                    throw new InvalidOperationException($"Could not find asset ending with '{PreferredVariantSuffix}' in release {tagName}.");

                _logger.LogInformation("Downloading FFmpeg {Tag} ({AssetName}) into shared tools folder {TargetDir}...",
                    tagName, assetName, targetDir);

                stagingRoot = Path.Combine(Path.GetTempPath(), $"tgbot-ffmpeg-{Guid.NewGuid():N}");
                var stagingBinDir = Path.Combine(stagingRoot, "bin");
                Directory.CreateDirectory(stagingBinDir);
                var zipPath = Path.Combine(stagingRoot, "ffmpeg.zip");

                using (var dlCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    dlCts.CancelAfter(TimeSpan.FromMinutes(5));
                    using var dlReq = new HttpRequestMessage(HttpMethod.Get, downloadUrl);
                    dlReq.Headers.UserAgent.ParseAdd("TelegramHandlerBot/1.0");
                    using var dlResp = await _httpClient.SendAsync(dlReq, HttpCompletionOption.ResponseHeadersRead, dlCts.Token);
                    dlResp.EnsureSuccessStatusCode();

                    await using var remoteStream = await dlResp.Content.ReadAsStreamAsync(dlCts.Token);
                    await using var localFs = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None);
                    await remoteStream.CopyToAsync(localFs, dlCts.Token);
                }

                using (var archive = ZipFile.OpenRead(zipPath))
                {
                    foreach (var entry in archive.Entries)
                    {
                        var normalized = entry.FullName.Replace('\\', '/');
                        if (!normalized.Contains("/bin/", StringComparison.OrdinalIgnoreCase))
                            continue;

                        var fileName = Path.GetFileName(normalized);
                        if (string.IsNullOrEmpty(fileName))
                            continue;

                        bool keep = fileName.Equals("ffmpeg.exe", StringComparison.OrdinalIgnoreCase) ||
                                    fileName.Equals("ffprobe.exe", StringComparison.OrdinalIgnoreCase) ||
                                    fileName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
                        if (!keep)
                            continue;

                        entry.ExtractToFile(Path.Combine(stagingBinDir, fileName), overwrite: true);
                    }
                }

                var stagedFfmpeg = Path.Combine(stagingBinDir, "ffmpeg.exe");
                var stagedFfprobe = Path.Combine(stagingBinDir, "ffprobe.exe");
                if (!File.Exists(stagedFfmpeg) || !File.Exists(stagedFfprobe))
                    throw new InvalidOperationException("Extracted archive did not contain ffmpeg.exe and ffprobe.exe.");

                await VerifyBinaryAsync(stagedFfmpeg, cancellationToken);

                foreach (var oldFile in Directory.EnumerateFiles(targetDir)
                             .Where(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                                         f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)))
                {
                    File.Delete(oldFile);
                }

                foreach (var newFile in Directory.EnumerateFiles(stagingBinDir))
                {
                    var dest = Path.Combine(targetDir, Path.GetFileName(newFile));
                    File.Move(newFile, dest, overwrite: true);
                }

                var now = DateTime.UtcNow;
                var newManifest = new FFmpegManifest(tagName, PreferredVariantName, now, now);
                await WriteManifestAsync(manifestPath, newManifest, cancellationToken);

                _logger.LogInformation("FFmpeg {Tag} ({Variant}) installed successfully into {TargetDir}.",
                    tagName, PreferredVariantName, targetDir);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (binariesExist)
                    _logger.LogWarning(ex, "Failed to check/update shared FFmpeg binaries; continuing with existing installation at {TargetDir}.", targetDir);
                else
                    _logger.LogError(ex, "Failed to download shared FFmpeg binaries into {TargetDir}. Falling back to system PATH if available.", targetDir);
            }
            finally
            {
                if (stagingRoot is not null && Directory.Exists(stagingRoot))
                {
                    try { Directory.Delete(stagingRoot, recursive: true); } catch { /* best effort */ }
                }
            }
        }
    }

    private static async Task VerifyBinaryAsync(string exePath, CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("-version");

        using var process = new Process { StartInfo = psi };
        if (!process.Start())
            throw new InvalidOperationException($"Failed to launch '{exePath} -version'.");

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(10));
        await process.WaitForExitAsync(cts.Token);

        if (process.ExitCode != 0)
            throw new InvalidOperationException($"FFmpeg verification exited with code {process.ExitCode}.");
    }

    private static FFmpegManifest? TryReadManifest(string path)
    {
        if (!File.Exists(path))
            return null;

        try
        {
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<FFmpegManifest>(json, ManifestJsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private static async Task WriteManifestAsync(string path, FFmpegManifest manifest, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(manifest, ManifestJsonOptions);
        await File.WriteAllTextAsync(path, json, cancellationToken);
    }

    ~FFmpegBootstrapper()
    {
        if (_ownsHttpClient)
            _httpClient.Dispose();
    }
}

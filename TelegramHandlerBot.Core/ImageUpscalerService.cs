using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace TelegramHandlerBot.Services;

public sealed class UpscaleInputTooLargeException(int width, int height, int maxDimension)
    : InvalidOperationException($"Image resolution {width}x{height} exceeds maximum allowed side of {maxDimension}px.")
{
    public int Width { get; } = width;
    public int Height { get; } = height;
    public int MaxDimension { get; } = maxDimension;
}

public sealed record UpscaleResult(
    string OutputPath,
    string EngineName,
    int InputWidth,
    int InputHeight,
    int OutputWidth,
    int OutputHeight,
    long OutputBytes,
    string OutputExtension);

public class ImageUpscalerService
{
    private const long MaxTelegramDocumentBytes = 48L * 1024 * 1024;
    private readonly FFmpegService _ffmpegService;
    private readonly BotSettings _settings;
    private readonly ILogger<ImageUpscalerService> _logger;

    public ImageUpscalerService(
        FFmpegService ffmpegService,
        IOptions<BotSettings> botSettings,
        ILogger<ImageUpscalerService> logger)
    {
        _ffmpegService = ffmpegService;
        _settings = botSettings.Value;
        _logger = logger;
    }

    public bool IsAiEngineAvailable => ResolveEnginePaths() is not null;

    private (string ExePath, string ModelsDir)? ResolveEnginePaths()
    {
        if (!string.IsNullOrWhiteSpace(_settings.UpscalerPath))
        {
            if (File.Exists(_settings.UpscalerPath))
            {
                var dir = Path.GetDirectoryName(Path.GetFullPath(_settings.UpscalerPath));
                if (!string.IsNullOrEmpty(dir))
                {
                    var modelsDir = Path.Combine(dir, "models");
                    if (Directory.Exists(modelsDir))
                        return (_settings.UpscalerPath, modelsDir);
                }
            }

            // Explicit path configured but missing/incomplete -> do not silently hijack with another binary
            return null;
        }

        var exeName = UpscalerBootstrapper.GetExecutableName();
        var candidates = new[]
        {
            UpscalerBootstrapper.ResolveSharedToolsDirectory(_settings),
            Path.Combine(AppContext.BaseDirectory, "tools", "realesrgan", FFmpegBootstrapper.GetPlatformFolder())
        };

        foreach (var dir in candidates)
        {
            if (UpscalerBootstrapper.IsInstalledAt(dir))
                return (Path.Combine(dir, exeName), Path.Combine(dir, "models"));
        }

        return null;
    }

    public async Task<UpscaleResult> UpscaleImageAsync(
        string inputPath,
        string outputBasePathWithoutExt,
        UpscaleFactor scale,
        UpscaleModelPreset model,
        UpscaleDenoiseLevel denoise,
        UpscaleSharpenLevel sharpen,
        UpscaleOutputFormat outputFormat,
        CancellationToken cancellationToken)
    {
        var probe = await _ffmpegService.ProbeImageInfoAsync(inputPath, cancellationToken)
            ?? throw new InvalidOperationException("Failed to read image dimensions using ffprobe.");

        int maxDim = _settings.MaxUpscaleInputDimension > 0 ? _settings.MaxUpscaleInputDimension : 2048;
        if (Math.Max(probe.Width, probe.Height) > maxDim)
            throw new UpscaleInputTooLargeException(probe.Width, probe.Height, maxDim);

        int scaleNum = scale == UpscaleFactor.Upscale2x ? 2 : 1;
        int targetW = probe.Width * scaleNum;
        int targetH = probe.Height * scaleNum;

        var workDir = Path.GetDirectoryName(Path.GetFullPath(outputBasePathWithoutExt))!;
        Directory.CreateDirectory(workDir);
        var token = Guid.NewGuid().ToString("N");
        var prePng = Path.Combine(workDir, $"{token}_pre.png");
        var aiPng = Path.Combine(workDir, $"{token}_ai.png");

        bool usedAi = false;

        try
        {
            // Stage 1: Pre-processing (alpha-safe denoise/deblock -> lossless PNG)
            string? denoiseChain = denoise switch
            {
                UpscaleDenoiseLevel.Low => "hqdn3d=1.5:1.5:3:3",
                UpscaleDenoiseLevel.Medium => "deblock=filter=weak:block=4,hqdn3d=3.0:3.0:6:6",
                UpscaleDenoiseLevel.High => "deblock=filter=strong:block=4,hqdn3d=5.5:5.5:9:9",
                _ => null
            };

            // hqdn3d strips alpha when applied directly to RGBA, so split/merge the alpha plane explicitly.
            string preFilter;
            if (denoiseChain is not null && probe.HasAlpha)
            {
                preFilter = $"format=rgba,split[c][a];[c]format=yuv444p,{denoiseChain},format=rgba[c2];[a]alphaextract[a2];[c2][a2]alphamerge";
            }
            else if (denoiseChain is not null)
            {
                preFilter = $"format=yuv444p,{denoiseChain},format=rgb24";
            }
            else
            {
                preFilter = probe.HasAlpha ? "format=rgba" : "format=rgb24";
            }

            await RunProcessAsync(
                _ffmpegService.FFmpegPath,
                ["-y", "-v", "error", "-i", inputPath, "-vf", preFilter, "-c:v", "png", "-compression_level", "1", "-frames:v", "1", prePng],
                workingDirectory: null,
                timeoutSeconds: Math.Max(30, _settings.ProcessTimeoutSeconds),
                cancellationToken);

            // Stage 2: Optional Real-ESRGAN (Vulkan) AI inference
            if (ResolveEnginePaths() is { } engine)
            {
                var modelName = model == UpscaleModelPreset.ArtAnime
                    ? "realesrgan-x4plus-anime"
                    : "realesrgan-x4plus";
                int tileSize = Math.Clamp(_settings.UpscaleTileSize > 0 ? _settings.UpscaleTileSize : 256, 32, 1024);
                int aiTimeout = _settings.UpscaleTimeoutSeconds > 0 ? _settings.UpscaleTimeoutSeconds : 180;

                try
                {
                    _logger.LogInformation(
                        "Running Real-ESRGAN ({Model}, tile={Tile}) on {W}x{H} image -> target {TW}x{TH}...",
                        modelName, tileSize, probe.Width, probe.Height, targetW, targetH);

                    await RunProcessAsync(
                        engine.ExePath,
                        ["-i", prePng, "-o", aiPng, "-n", modelName, "-s", "4", "-t", tileSize.ToString(CultureInfo.InvariantCulture), "-m", engine.ModelsDir, "-f", "png"],
                        workingDirectory: Path.GetDirectoryName(engine.ExePath),
                        timeoutSeconds: aiTimeout,
                        cancellationToken);

                    if (File.Exists(aiPng) && new FileInfo(aiPng).Length > 0)
                    {
                        usedAi = true;
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex,
                        "Real-ESRGAN execution failed; falling back to FFmpeg Lanczos + denoise/CAS pipeline.");
                    usedAi = false;
                }
            }

            // Stage 3: Post-processing (exact target scale + CAS sharpen + alpha preservation) and encoding
            string sharpenPart = sharpen switch
            {
                UpscaleSharpenLevel.Subtle => ",cas=strength=0.3",
                UpscaleSharpenLevel.Strong => ",cas=strength=0.65",
                _ => string.Empty
            };

            string finalExt = outputFormat == UpscaleOutputFormat.Webp ? ".webp" : ".png";
            string finalPath = outputBasePathWithoutExt + finalExt;

            await EncodeFinalAsync(prePng, aiPng, usedAi, probe.HasAlpha, targetW, targetH, sharpenPart, outputFormat, finalPath, cancellationToken);

            // Telegram Bot API enforces a 50 MB document upload limit: fall back to high-quality WebP if PNG exceeds 48 MB.
            if (outputFormat == UpscaleOutputFormat.Png && File.Exists(finalPath) && new FileInfo(finalPath).Length > MaxTelegramDocumentBytes)
            {
                _logger.LogWarning("Upscaled PNG exceeded 48 MB limit; re-encoding to high-quality WebP.");
                var webpPath = outputBasePathWithoutExt + ".webp";
                await EncodeFinalAsync(prePng, aiPng, usedAi, probe.HasAlpha, targetW, targetH, sharpenPart, UpscaleOutputFormat.Webp, webpPath, cancellationToken);
                TryDelete(finalPath);
                finalPath = webpPath;
                finalExt = ".webp";
            }

            if (!File.Exists(finalPath))
                throw new InvalidOperationException("Upscaler failed to produce an output file.");

            var finalBytes = new FileInfo(finalPath).Length;
            var engineName = usedAi ? "Real-ESRGAN (Vulkan)" : "FFmpeg (Lanczos Fallback)";

            return new UpscaleResult(
                finalPath,
                engineName,
                probe.Width,
                probe.Height,
                targetW,
                targetH,
                finalBytes,
                finalExt);
        }
        finally
        {
            TryDelete(prePng);
            TryDelete(aiPng);
        }
    }

    private Task EncodeFinalAsync(
        string prePng,
        string aiPng,
        bool usedAi,
        bool hasAlpha,
        int targetW,
        int targetH,
        string sharpenPart,
        UpscaleOutputFormat outputFormat,
        string outputPath,
        CancellationToken cancellationToken)
    {
        var args = new List<string> { "-y", "-v", "error" };

        if (usedAi && hasAlpha)
        {
            args.AddRange(["-i", aiPng, "-i", prePng]);
            args.AddRange([
                "-filter_complex",
                $"[0:v]scale={targetW}:{targetH}:flags=lanczos{sharpenPart},format=rgba[c];[1:v]format=rgba,alphaextract,scale={targetW}:{targetH}:flags=lanczos[a];[c][a]alphamerge"
            ]);
        }
        else if (hasAlpha)
        {
            args.AddRange(["-i", prePng]);
            args.AddRange([
                "-vf",
                $"format=rgba,premultiply=inplace=1,scale={targetW}:{targetH}:flags=lanczos,unpremultiply=inplace=1{sharpenPart}"
            ]);
        }
        else
        {
            args.AddRange(["-i", usedAi ? aiPng : prePng]);
            args.AddRange([
                "-vf",
                $"scale={targetW}:{targetH}:flags=lanczos{sharpenPart},format=rgb24"
            ]);
        }

        if (outputFormat == UpscaleOutputFormat.Webp)
        {
            args.AddRange(["-c:v", "libwebp", "-quality", "95", "-compression_level", "5", "-pix_fmt", "bgra", "-frames:v", "1", outputPath]);
        }
        else
        {
            args.AddRange(["-c:v", "png", "-compression_level", "6", "-pix_fmt", hasAlpha ? "rgba" : "rgb24", "-frames:v", "1", outputPath]);
        }

        return RunProcessAsync(
            _ffmpegService.FFmpegPath,
            args,
            workingDirectory: null,
            timeoutSeconds: Math.Max(30, _settings.ProcessTimeoutSeconds),
            cancellationToken);
    }

    private async Task RunProcessAsync(
        string exePath,
        IReadOnlyList<string> arguments,
        string? workingDirectory,
        int timeoutSeconds,
        CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        if (!string.IsNullOrEmpty(workingDirectory))
            psi.WorkingDirectory = workingDirectory;

        foreach (var arg in arguments)
            psi.ArgumentList.Add(arg);

        using var process = new Process { StartInfo = psi };
        var stderr = new StringBuilder();
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
                stderr.AppendLine(e.Data);
        };

        if (!process.Start())
            throw new InvalidOperationException($"Failed to start process '{exePath}'.");

        process.BeginErrorReadLine();
        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);

        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        try
        {
            await process.WaitForExitAsync(linkedCts.Token);
            process.WaitForExit();
            _ = await stdoutTask;
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            TryKillTree(process);
            throw new TimeoutException($"Process '{Path.GetFileName(exePath)}' timed out after {timeoutSeconds}s.");
        }
        catch (OperationCanceledException)
        {
            TryKillTree(process);
            throw;
        }

        if (process.ExitCode != 0)
            throw new InvalidOperationException($"Process '{Path.GetFileName(exePath)}' exited with code {process.ExitCode}: {stderr}");
    }

    private static void TryKillTree(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch
        {
            // best effort
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // best effort
        }
    }
}

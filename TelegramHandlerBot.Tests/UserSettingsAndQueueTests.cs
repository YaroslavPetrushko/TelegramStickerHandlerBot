using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;
using TelegramHandlerBot.Services;

namespace TelegramHandlerBot.Tests;

public sealed class UserSettingsAndQueueTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _dbPath;

    public UserSettingsAndQueueTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"tgbot-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _dbPath = Path.Combine(_tempDir, "usersettings.db");
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            try { Directory.Delete(_tempDir, recursive: true); } catch { /* best effort */ }
        }
    }

    [Fact]
    public void UserSettingsService_PersistsAllFields_IsolatesClone_AndResetsDefaults()
    {
        var svc = new UserSettingsService(NullLogger<UserSettingsService>.Instance, _dbPath);

        // Guard against userId <= 0
        svc.UpdateSettings(0, s => s.IsWhitelisted = true);
        Assert.Empty(svc.GetWhitelistedUsers());

        // Clone isolation
        var snapshot = svc.GetSettings(42);
        snapshot.Corners = CornerRadius.Circle;
        Assert.Equal(CornerRadius.None, svc.GetSettings(42).Corners);

        // Full field update & persistence across fresh service instance
        svc.UpdateSettings(42, s =>
        {
            s.Language = BotLanguage.ENG;
            s.CompressionCategory = VideoCompressionCategory.UpTo10s;
            s.CompressionMode = VideoCompressionMode.Heavy;
            s.Speed = VideoSpeed.Speed2x;
            s.Corners = CornerRadius.Large;
            s.Effect = VideoEffect.Boomerang;
            s.StaticImageAsWebp = true;
            s.StaticWebpAutoTrim = true;
            s.WebpDelivery = StaticWebpDelivery.Both;
            s.RemoveGifBackground = GifBackground.Green;
            s.ChromaTolerance = ChromaKeyTolerance.High;
            s.VideoFormat = VideoOutputFormat.Gif;
            s.AspectRatio = AspectRatioPreset.Portrait9x16;
            s.WorkMode = BotWorkMode.Upscale;
            s.UpscaleScale = UpscaleFactor.Restore1x;
            s.UpscaleModel = UpscaleModelPreset.ArtAnime;
            s.UpscaleDenoise = UpscaleDenoiseLevel.High;
            s.UpscaleSharpen = UpscaleSharpenLevel.Strong;
            s.UpscaleFormat = UpscaleOutputFormat.Webp;
            s.IsWhitelisted = true;
        });

        var reloadedSvc = new UserSettingsService(NullLogger<UserSettingsService>.Instance, _dbPath);
        var loaded = reloadedSvc.GetSettings(42);
        Assert.Equal(BotLanguage.ENG, loaded.Language);
        Assert.Equal(VideoCompressionCategory.UpTo10s, loaded.CompressionCategory);
        Assert.Equal(VideoCompressionMode.Heavy, loaded.CompressionMode);
        Assert.Equal(VideoSpeed.Speed2x, loaded.Speed);
        Assert.Equal(CornerRadius.Large, loaded.Corners);
        Assert.Equal(VideoEffect.Boomerang, loaded.Effect);
        Assert.True(loaded.StaticImageAsWebp);
        Assert.True(loaded.StaticWebpAutoTrim);
        Assert.Equal(StaticWebpDelivery.Both, loaded.WebpDelivery);
        Assert.Equal(GifBackground.Green, loaded.RemoveGifBackground);
        Assert.Equal(ChromaKeyTolerance.High, loaded.ChromaTolerance);
        Assert.Equal(VideoOutputFormat.Gif, loaded.VideoFormat);
        Assert.Equal(AspectRatioPreset.Portrait9x16, loaded.AspectRatio);
        Assert.Equal(BotWorkMode.Upscale, loaded.WorkMode);
        Assert.Equal(UpscaleFactor.Restore1x, loaded.UpscaleScale);
        Assert.Equal(UpscaleModelPreset.ArtAnime, loaded.UpscaleModel);
        Assert.Equal(UpscaleDenoiseLevel.High, loaded.UpscaleDenoise);
        Assert.Equal(UpscaleSharpenLevel.Strong, loaded.UpscaleSharpen);
        Assert.Equal(UpscaleOutputFormat.Webp, loaded.UpscaleFormat);
        Assert.True(loaded.IsWhitelisted);

        // ResetUpscaleSettings only resets upscale parameters (keeps WorkMode & Sticker settings)
        reloadedSvc.ResetUpscaleSettings(42);
        var afterUpscaleReset = reloadedSvc.GetSettings(42);
        Assert.Equal(BotWorkMode.Upscale, afterUpscaleReset.WorkMode);
        Assert.Equal(AspectRatioPreset.Portrait9x16, afterUpscaleReset.AspectRatio);
        Assert.Equal(UpscaleFactor.Upscale2x, afterUpscaleReset.UpscaleScale);
        Assert.Equal(UpscaleModelPreset.Photo, afterUpscaleReset.UpscaleModel);
        Assert.Equal(UpscaleDenoiseLevel.Off, afterUpscaleReset.UpscaleDenoise);
        Assert.Equal(UpscaleSharpenLevel.Off, afterUpscaleReset.UpscaleSharpen);
        Assert.Equal(UpscaleOutputFormat.Png, afterUpscaleReset.UpscaleFormat);

        // Legacy VideoFormat = 1 (removed AnimatedWebp) should safely fall back to WebmSticker
        // and invalid AspectRatio/WorkMode/Upscale values should safely fall back to defaults
        using (var conn = new SqliteConnection($"Data Source={_dbPath}"))
        {
            conn.Open();
            using var cmd = new SqliteCommand(
                "UPDATE UserSettings SET VideoFormat = 1, AspectRatio = 999, WorkMode = 99, UpscaleScale = 99, UpscaleModel = 99, UpscaleDenoise = 99, UpscaleSharpen = 99, UpscaleFormat = 99 WHERE UserId = 42;",
                conn);
            Assert.Equal(1, cmd.ExecuteNonQuery());
        }

        var legacyFallbackSvc = new UserSettingsService(NullLogger<UserSettingsService>.Instance, _dbPath);
        var fallbackSettings = legacyFallbackSvc.GetSettings(42);
        Assert.Equal(VideoOutputFormat.WebmSticker, fallbackSettings.VideoFormat);
        Assert.Equal(AspectRatioPreset.Original, fallbackSettings.AspectRatio);
        Assert.Equal(BotWorkMode.Sticker, fallbackSettings.WorkMode);
        Assert.Equal(UpscaleFactor.Upscale2x, fallbackSettings.UpscaleScale);
        Assert.Equal(UpscaleModelPreset.Photo, fallbackSettings.UpscaleModel);
        Assert.Equal(UpscaleDenoiseLevel.Off, fallbackSettings.UpscaleDenoise);
        Assert.Equal(UpscaleSharpenLevel.Off, fallbackSettings.UpscaleSharpen);
        Assert.Equal(UpscaleOutputFormat.Png, fallbackSettings.UpscaleFormat);

        // Reset preserves language & whitelist
        reloadedSvc.ResetSettings(42, preserveLanguage: true);
        var afterReset = reloadedSvc.GetSettings(42);
        Assert.Equal(BotLanguage.ENG, afterReset.Language);
        Assert.Equal("en", afterReset.LanguageCode);
        Assert.True(afterReset.IsWhitelisted);
        Assert.Equal(VideoCompressionCategory.UpTo3s, afterReset.CompressionCategory);
        Assert.Equal(VideoCompressionMode.Adaptive, afterReset.CompressionMode);
        Assert.Equal(VideoSpeed.Speed1x, afterReset.Speed);
        Assert.Equal(CornerRadius.None, afterReset.Corners);
        Assert.Equal(VideoEffect.None, afterReset.Effect);
        Assert.False(afterReset.StaticImageAsWebp);
        Assert.False(afterReset.StaticWebpAutoTrim);
        Assert.Equal(StaticWebpDelivery.Sticker, afterReset.WebpDelivery);
        Assert.Equal(GifBackground.None, afterReset.RemoveGifBackground);
        Assert.Equal(ChromaKeyTolerance.Low, afterReset.ChromaTolerance);
        Assert.Equal(VideoOutputFormat.WebmSticker, afterReset.VideoFormat);
        Assert.Equal(AspectRatioPreset.Original, afterReset.AspectRatio);
        Assert.Equal(BotWorkMode.Sticker, afterReset.WorkMode);
        Assert.True(reloadedSvc.GetGlobalStats().ContainsKey("ImagesUpscaled"));

        // Custom ISO LanguageCode (e.g., "fr") persists across reloads & reset
        reloadedSvc.UpdateSettings(42, s => s.LanguageCode = "fr");
        var customLangSvc = new UserSettingsService(NullLogger<UserSettingsService>.Instance, _dbPath);
        Assert.Equal("fr", customLangSvc.GetSettings(42).LanguageCode);
        Assert.Equal(BotLanguage.ENG, customLangSvc.GetSettings(42).Language);
        customLangSvc.ResetSettings(42, preserveLanguage: true);
        Assert.Equal("fr", customLangSvc.GetSettings(42).LanguageCode);
    }

    [Fact]
    public void UserSettingsService_MigratesLegacyIntegerLanguage_ToLanguageCode()
    {
        var _ = new UserSettingsService(NullLogger<UserSettingsService>.Instance, _dbPath);
        using (var conn = new SqliteConnection($"Data Source={_dbPath}"))
        {
            conn.Open();
            using var cmd = new SqliteCommand(
                """
                INSERT INTO UserSettings (UserId, Corners, Language, ReformatStickers, RemoveGifBackground, LanguageCode)
                VALUES (201, 0, 0, 1, 0, ''), (202, 0, 1, 1, 0, '');
                """,
                conn);
            Assert.Equal(2, cmd.ExecuteNonQuery());
        }

        var migratedSvc = new UserSettingsService(NullLogger<UserSettingsService>.Instance, _dbPath);
        Assert.Equal("uk", migratedSvc.GetSettings(201).LanguageCode);
        Assert.Equal("en", migratedSvc.GetSettings(202).LanguageCode);
    }

    [Fact]
    public void DeleteTrackedPack_CascadesHistory_AndChannelDeactivates()
    {
        var svc = new UserSettingsService(NullLogger<UserSettingsService>.Instance, _dbPath);

        svc.UpsertUserChannel(new UserChannelConfig
        {
            UserId = 100,
            ChannelId = -100999888,
            ChannelTitle = "Stats Channel",
            IsActive = true
        });
        Assert.True(svc.GetUserChannel(100)?.IsActive);

        svc.DeactivateUserChannelByChannelId(-100999888);
        Assert.False(svc.GetUserChannel(100)?.IsActive);

        var packId = svc.UpsertStickerPack(new TrackedStickerPack
        {
            OwnerUserId = 100,
            ShortName = "cascade_pack",
            Title = "Cascade Pack",
            ChannelId = -100999888
        });

        svc.RecordStatsHistory(packId, 100, 10, 1, 100, 10, 1);
        Assert.True(svc.DeleteTrackedPack(100, "cascade_pack"));
        Assert.Null(svc.GetTrackedPack(100, "cascade_pack"));

        using var conn = new SqliteConnection($"Data Source={_dbPath}");
        conn.Open();
        using var cmd = new SqliteCommand("SELECT COUNT(*) FROM StickerPackStatsHistory WHERE PackId = $id;", conn);
        cmd.Parameters.AddWithValue("$id", packId);
        var remaining = Convert.ToInt64(cmd.ExecuteScalar());
        Assert.Equal(0, remaining);
    }

    [Fact]
    public async Task UserMediaQueue_EnforcesFifoLimitWhitelistAndCancel()
    {
        var processed = new List<int>();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var queue = new UserMediaQueue(async (item, ct) =>
        {
            if (item.MessageId == 1)
                await gate.Task.WaitAsync(ct);

            lock (processed)
            {
                processed.Add(item.MessageId);
                if (processed.Count == 2)
                    allDone.TrySetResult();
            }
        });

        static QueueItem MakeItem(int id) => new()
        {
            ChatId = 1,
            UserId = 1,
            MessageId = id,
            FileId = $"f{id}",
            Extension = ".png",
            Settings = new UserSettings()
        };

        Assert.True(queue.TryEnqueue(MakeItem(1), isWhitelisted: false, maxQueueLimit: 2, out var full1));
        Assert.False(full1);

        Assert.True(queue.TryEnqueue(MakeItem(2), isWhitelisted: false, maxQueueLimit: 2, out var full2));
        Assert.False(full2);

        Assert.True(queue.TryEnqueue(MakeItem(3), isWhitelisted: false, maxQueueLimit: 2, out var full3));
        Assert.True(full3);

        // Whitelisted user bypasses limit
        Assert.True(queue.TryEnqueue(MakeItem(4), isWhitelisted: true, maxQueueLimit: 2, out var full4));
        Assert.False(full4);

        // Cancel clears pending and cancels active job
        Assert.True(queue.CancelActiveAndPending());
        gate.TrySetResult();
        await Task.Delay(50);

        // Now verify normal FIFO execution on a fresh queue
        var fifo = new List<int>();
        var fifoGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fifoDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fifoQueue = new UserMediaQueue(async (item, ct) =>
        {
            await fifoGate.Task.WaitAsync(ct);
            lock (fifo)
            {
                fifo.Add(item.MessageId);
                if (fifo.Count == 2)
                    fifoDone.TrySetResult();
            }
        });

        fifoQueue.TryEnqueue(MakeItem(10), isWhitelisted: true, maxQueueLimit: 2, out _);
        fifoQueue.TryEnqueue(MakeItem(20), isWhitelisted: true, maxQueueLimit: 2, out _);
        fifoGate.SetResult();
        await fifoDone.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal([10, 20], fifo);
    }

    [Fact]
    public void UserChannels_MigratesLegacySingleChannelSchema_AndSupportsMultipleChannels()
    {
        var legacyDbPath = Path.Combine(_tempDir, "legacy_channels.db");
        using (var conn = new SqliteConnection($"Data Source={legacyDbPath}"))
        {
            conn.Open();
            using var cmd = new SqliteCommand(@"
                CREATE TABLE UserChannels (
                    UserId INTEGER PRIMARY KEY,
                    ChannelId INTEGER NOT NULL,
                    ChannelTitle TEXT NOT NULL,
                    UpdateInterval INTEGER NOT NULL DEFAULT 1,
                    CustomIntervalHours INTEGER NOT NULL DEFAULT 24,
                    IsActive INTEGER NOT NULL DEFAULT 1,
                    CreatedAtUtc TEXT NOT NULL,
                    LastGlobalSyncUtc TEXT
                );
                INSERT INTO UserChannels (UserId, ChannelId, ChannelTitle, UpdateInterval, CustomIntervalHours, IsActive, CreatedAtUtc, LastGlobalSyncUtc)
                VALUES (77, -100111, 'Primary Stats', 1, 24, 1, '2026-01-01T08:00:00Z', NULL);", conn);
            cmd.ExecuteNonQuery();
        }

        var svc = new UserSettingsService(NullLogger<UserSettingsService>.Instance, legacyDbPath);
        svc.UpsertUserChannel(new UserChannelConfig
        {
            UserId = 77,
            ChannelId = -100222,
            ChannelTitle = "Second Stats",
            IsActive = true,
            CreatedAtUtc = new DateTime(2026, 2, 1, 8, 0, 0, DateTimeKind.Utc)
        });

        var allChannels = svc.GetUserChannels(77);
        Assert.Equal(2, allChannels.Count);
        Assert.Equal("Primary Stats", svc.GetUserChannel(77, -100111)?.ChannelTitle);
        Assert.Equal("Second Stats", svc.GetUserChannel(77, -100222)?.ChannelTitle);

        svc.DeactivateUserChannelByChannelId(-100111);
        var activeOnly = svc.GetUserChannels(77, activeOnly: true);
        Assert.Single(activeOnly);
        Assert.Equal(-100222, activeOnly[0].ChannelId);

        Assert.True(svc.RemoveUserChannel(77, -100111));
        Assert.Single(svc.GetUserChannels(77));
    }

    [Fact]
    public void TrackedPack_EditFields_AndHistoryOrdering()
    {
        var svc = new UserSettingsService(NullLogger<UserSettingsService>.Instance, _dbPath);
        var packId = svc.UpsertStickerPack(new TrackedStickerPack
        {
            OwnerUserId = 55,
            ShortName = "edit_pack",
            Title = "Edit Pack",
            CreatedDate = new DateTime(2026, 1, 10),
            ChannelId = -100111,
            ChannelMessageId = 10
        });

        var newDate = new DateTime(2025, 11, 25);
        svc.UpdatePackCreatedDate(packId, newDate);
        svc.UpdatePackChannelBinding(packId, -100222, 42);
        svc.UpdatePackScheduleSettings(packId, StatsUpdateInterval.CustomHours, 12, new DateTime(2026, 12, 27, 8, 0, 0, DateTimeKind.Utc));

        var updated = svc.GetTrackedPackById(packId)!;
        Assert.Equal(newDate, updated.CreatedDate.Date);
        Assert.Equal(-100222, updated.ChannelId);
        Assert.Equal(42, updated.ChannelMessageId);
        Assert.Equal(StatsUpdateInterval.CustomHours, updated.UpdateInterval);
        Assert.Equal(12, updated.CustomIntervalHours);

        var t0 = new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        svc.RecordStatsHistory(packId, 100, 10, 1, 0, 0, 0, t0);
        svc.RecordStatsHistory(packId, 250, 20, 2, 150, 10, 1, t0.AddDays(5));
        svc.RecordStatsHistory(packId, 400, 35, 2, 150, 15, 0, t0.AddDays(10));

        var latestTwo = svc.GetPackStatsHistory(packId, limit: 2);
        Assert.Equal(2, latestTwo.Count);
        Assert.Equal(250, latestTwo[0].Used);
        Assert.Equal(400, latestTwo[1].Used);
    }
}

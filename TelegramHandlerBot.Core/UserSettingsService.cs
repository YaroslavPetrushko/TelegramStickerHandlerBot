using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace TelegramHandlerBot.Services;

public class UserSettingsService
{
    private readonly string _dbPath;
    private readonly string _connectionString;
    private readonly ILogger<UserSettingsService> _logger;
    private readonly Dictionary<long, UserSettings> _settings = new();
    private readonly Lock _settingsLock = new();
    private readonly Lock _statsLock = new();
    private readonly Lock _packsLock = new();

    public UserSettingsService(ILogger<UserSettingsService> logger) : this(logger, null)
    {
    }

    public UserSettingsService(ILogger<UserSettingsService> logger, string? customDbPath)
    {
        _logger = logger;
        _dbPath = !string.IsNullOrWhiteSpace(customDbPath)
            ? customDbPath
            : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "usersettings.db");
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _dbPath,
            ForeignKeys = true
        }.ToString();
        
        InitializeDatabase();
        MigrateJsonSettingsIfNeeded();
    }

    private void InitializeDatabase()
    {
        try
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using (var pragmaCmd = new SqliteCommand("PRAGMA journal_mode = WAL; PRAGMA busy_timeout = 5000;", connection))
            {
                pragmaCmd.ExecuteNonQuery();
            }

            var createTableSql = @"
                CREATE TABLE IF NOT EXISTS UserSettings (
                    UserId INTEGER PRIMARY KEY,
                    Corners INTEGER NOT NULL,
                    Language INTEGER NOT NULL,
                    ReformatStickers INTEGER NOT NULL,
                    RemoveGifBackground INTEGER NOT NULL,
                    IsWhitelisted INTEGER NOT NULL DEFAULT 0,
                    CompressionCategory INTEGER NOT NULL DEFAULT 3,
                    CompressionMode INTEGER NOT NULL DEFAULT 0,
                    VideoSpeed INTEGER NOT NULL DEFAULT 1,
                    Effect INTEGER NOT NULL DEFAULT 0,
                    StaticImageAsWebp INTEGER NOT NULL DEFAULT 0,
                    StaticWebpAutoTrim INTEGER NOT NULL DEFAULT 0,
                    WebpDelivery INTEGER NOT NULL DEFAULT 0,
                    ChromaTolerance INTEGER NOT NULL DEFAULT 0,
                    VideoFormat INTEGER NOT NULL DEFAULT 0,
                    AspectRatio INTEGER NOT NULL DEFAULT 0,
                    WorkMode INTEGER NOT NULL DEFAULT 0,
                    UpscaleScale INTEGER NOT NULL DEFAULT 2,
                    UpscaleModel INTEGER NOT NULL DEFAULT 0,
                    UpscaleDenoise INTEGER NOT NULL DEFAULT 0,
                    UpscaleSharpen INTEGER NOT NULL DEFAULT 0,
                    UpscaleFormat INTEGER NOT NULL DEFAULT 0,
                    LanguageCode TEXT NOT NULL DEFAULT ''
                );";

            using (var command = new SqliteCommand(createTableSql, connection))
            {
                command.ExecuteNonQuery();
            }

            // Schema migration: Alter table to add new columns if upgrading from an older version
            try
            {
                using var alterCommand =
                    new SqliteCommand("ALTER TABLE UserSettings ADD COLUMN IsWhitelisted INTEGER NOT NULL DEFAULT 0;",
                        connection);
                alterCommand.ExecuteNonQuery();
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 1)
            {
                // Ignore
            }

            try
            {
                using var alterCommand =
                    new SqliteCommand(
                        "ALTER TABLE UserSettings ADD COLUMN CompressionCategory INTEGER NOT NULL DEFAULT 3;",
                        connection);

                alterCommand.ExecuteNonQuery();
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 1)
            {
                // Ignore
            }

            try
            {
                using var alterCommand =
                    new SqliteCommand("ALTER TABLE UserSettings ADD COLUMN CompressionMode INTEGER NOT NULL DEFAULT 0;",
                        connection);

                alterCommand.ExecuteNonQuery();
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 1)
            {
                // Ignore
            }

            try
            {
                using var alterCommand =
                    new SqliteCommand("ALTER TABLE UserSettings ADD COLUMN VideoSpeed INTEGER NOT NULL DEFAULT 1;",
                        connection);

                alterCommand.ExecuteNonQuery();
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 1)
            {
                // Ignore
            }
            
            try
            {
                using var alterCommand =
                    new SqliteCommand("ALTER TABLE UserSettings ADD COLUMN Effect INTEGER NOT NULL DEFAULT 0;",
                        connection);

                alterCommand.ExecuteNonQuery();
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 1)
            {
                // Ignore
            }

            try
            {
                using var alterCommand =
                    new SqliteCommand("ALTER TABLE UserSettings ADD COLUMN StaticImageAsWebp INTEGER NOT NULL DEFAULT 0;",
                        connection);

                alterCommand.ExecuteNonQuery();
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 1)
            {
                // Ignore
            }

            try
            {
                using var alterCommand =
                    new SqliteCommand("ALTER TABLE UserSettings ADD COLUMN StaticWebpAutoTrim INTEGER NOT NULL DEFAULT 0;",
                        connection);

                alterCommand.ExecuteNonQuery();
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 1)
            {
                // Ignore
            }

            try
            {
                using var alterCommand =
                    new SqliteCommand("ALTER TABLE UserSettings ADD COLUMN WebpDelivery INTEGER NOT NULL DEFAULT 0;",
                        connection);

                alterCommand.ExecuteNonQuery();
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 1)
            {
                // Ignore
            }

            try
            {
                using var alterCommand =
                    new SqliteCommand("ALTER TABLE UserSettings ADD COLUMN ChromaTolerance INTEGER NOT NULL DEFAULT 0;",
                        connection);

                alterCommand.ExecuteNonQuery();
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 1)
            {
                // Ignore
            }

            try
            {
                using var alterCommand =
                    new SqliteCommand("ALTER TABLE UserSettings ADD COLUMN VideoFormat INTEGER NOT NULL DEFAULT 0;",
                        connection);

                alterCommand.ExecuteNonQuery();
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 1)
            {
                // Ignore
            }

            try
            {
                using var alterCommand =
                    new SqliteCommand("ALTER TABLE UserSettings ADD COLUMN AspectRatio INTEGER NOT NULL DEFAULT 0;",
                        connection);

                alterCommand.ExecuteNonQuery();
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 1)
            {
                // Ignore
            }

            foreach (var alterSql in new[]
            {
                "ALTER TABLE UserSettings ADD COLUMN WorkMode INTEGER NOT NULL DEFAULT 0;",
                "ALTER TABLE UserSettings ADD COLUMN UpscaleScale INTEGER NOT NULL DEFAULT 2;",
                "ALTER TABLE UserSettings ADD COLUMN UpscaleModel INTEGER NOT NULL DEFAULT 0;",
                "ALTER TABLE UserSettings ADD COLUMN UpscaleDenoise INTEGER NOT NULL DEFAULT 0;",
                "ALTER TABLE UserSettings ADD COLUMN UpscaleSharpen INTEGER NOT NULL DEFAULT 0;",
                "ALTER TABLE UserSettings ADD COLUMN UpscaleFormat INTEGER NOT NULL DEFAULT 0;",
                "ALTER TABLE UserSettings ADD COLUMN LanguageCode TEXT NOT NULL DEFAULT '';"
            })
            {
                try
                {
                    using var alterCommand = new SqliteCommand(alterSql, connection);
                    alterCommand.ExecuteNonQuery();
                }
                catch (SqliteException ex) when (ex.SqliteErrorCode == 1)
                {
                    // Ignore
                }
            }

            // Backfill ISO LanguageCode from legacy BotLanguage integer column (0 = UA -> 'uk', 1 = ENG -> 'en')
            using (var backfillCmd = new SqliteCommand(
                "UPDATE UserSettings SET LanguageCode = CASE Language WHEN 1 THEN 'en' ELSE 'uk' END WHERE LanguageCode = '' OR LanguageCode IS NULL;",
                connection))
            {
                backfillCmd.ExecuteNonQuery();
            }
            
            var createStatsTableSql = @"
                CREATE TABLE IF NOT EXISTS GlobalStats (
                    StatKey TEXT PRIMARY KEY,
                    StatValue INTEGER NOT NULL
                );";
            using (var command = new SqliteCommand(createStatsTableSql, connection))
            {
                command.ExecuteNonQuery();
            }

            var createUsernameMapSql = @"
                CREATE TABLE IF NOT EXISTS UsernameMap (
                    Username TEXT PRIMARY KEY,
                    UserId INTEGER NOT NULL
                );";
            using (var command = new SqliteCommand(createUsernameMapSql, connection))
            {
                command.ExecuteNonQuery();
            }

            var createStickerPackTablesSql = @"
                CREATE TABLE IF NOT EXISTS UserChannels (
                    UserId INTEGER NOT NULL,
                    ChannelId INTEGER NOT NULL,
                    ChannelTitle TEXT NOT NULL,
                    UpdateInterval INTEGER NOT NULL DEFAULT 1,
                    CustomIntervalHours INTEGER NOT NULL DEFAULT 24,
                    IsActive INTEGER NOT NULL DEFAULT 1,
                    CreatedAtUtc TEXT NOT NULL,
                    LastGlobalSyncUtc TEXT,
                    PRIMARY KEY (UserId, ChannelId)
                );

                CREATE TABLE IF NOT EXISTS TrackedStickerPacks (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    OwnerUserId INTEGER NOT NULL,
                    ShortName TEXT NOT NULL,
                    Title TEXT NOT NULL,
                    CreatedDate TEXT NOT NULL,
                    ChannelId INTEGER,
                    ChannelMessageId INTEGER,
                    UpdateInterval INTEGER NOT NULL DEFAULT 1,
                    CustomIntervalHours INTEGER NOT NULL DEFAULT 24,
                    NextReminderUtc TEXT,
                    LastReminderSentUtc TEXT,
                    AllTimeUsed INTEGER NOT NULL DEFAULT 0,
                    AllTimeInstalled INTEGER NOT NULL DEFAULT 0,
                    AllTimeDeleted INTEGER NOT NULL DEFAULT 0,
                    DiffUsed INTEGER NOT NULL DEFAULT 0,
                    DiffInstalled INTEGER NOT NULL DEFAULT 0,
                    DiffDeleted INTEGER NOT NULL DEFAULT 0,
                    LastUpdatedUtc TEXT,
                    UNIQUE(OwnerUserId, ShortName)
                );

                CREATE TABLE IF NOT EXISTS StickerPackStatsHistory (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    PackId INTEGER NOT NULL,
                    RecordedUtc TEXT NOT NULL,
                    Used INTEGER NOT NULL,
                    Installed INTEGER NOT NULL,
                    Deleted INTEGER NOT NULL,
                    DiffUsed INTEGER NOT NULL,
                    DiffInstalled INTEGER NOT NULL,
                    DiffDeleted INTEGER NOT NULL,
                    FOREIGN KEY(PackId) REFERENCES TrackedStickerPacks(Id) ON DELETE CASCADE
                );";
            using (var command = new SqliteCommand(createStickerPackTablesSql, connection))
            {
                command.ExecuteNonQuery();
            }

            // Clean up any historical orphaned rows created before foreign_keys was enabled
            using (var cleanupOrphansCmd = new SqliteCommand(
                "DELETE FROM StickerPackStatsHistory WHERE PackId NOT IN (SELECT Id FROM TrackedStickerPacks);",
                connection))
            {
                cleanupOrphansCmd.ExecuteNonQuery();
            }

            // Migrate legacy single-channel-per-user UserChannels table to composite PRIMARY KEY (UserId, ChannelId)
            MigrateUserChannelsToMultiChannelIfNeeded(connection);

            _logger.LogInformation("SQLite database initialized successfully at {DbPath}.", _dbPath);
        }
        catch (Exception ex)
        {
            _logger.LogCritical(ex, "Failed to initialize SQLite database at {DbPath}.", _dbPath);
            throw;
        }
    }

    private void MigrateUserChannelsToMultiChannelIfNeeded(SqliteConnection connection)
    {
        string? tableSql;
        using (var ddlCmd = new SqliteCommand(
            "SELECT sql FROM sqlite_master WHERE type='table' AND name='UserChannels';",
            connection))
        {
            tableSql = ddlCmd.ExecuteScalar()?.ToString();
        }

        if (string.IsNullOrWhiteSpace(tableSql) ||
            tableSql.Contains("PRIMARY KEY (UserId, ChannelId)", StringComparison.OrdinalIgnoreCase) ||
            tableSql.Contains("PRIMARY KEY(UserId, ChannelId)", StringComparison.OrdinalIgnoreCase) ||
            tableSql.Contains("PRIMARY KEY(UserId,ChannelId)", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _logger.LogInformation("Migrating legacy UserChannels schema to multi-channel composite PRIMARY KEY (UserId, ChannelId)...");

        using var tx = connection.BeginTransaction();
        using (var rebuildCmd = new SqliteCommand(@"
            CREATE TABLE UserChannels_new (
                UserId INTEGER NOT NULL,
                ChannelId INTEGER NOT NULL,
                ChannelTitle TEXT NOT NULL,
                UpdateInterval INTEGER NOT NULL DEFAULT 1,
                CustomIntervalHours INTEGER NOT NULL DEFAULT 24,
                IsActive INTEGER NOT NULL DEFAULT 1,
                CreatedAtUtc TEXT NOT NULL,
                LastGlobalSyncUtc TEXT,
                PRIMARY KEY (UserId, ChannelId)
            );
            INSERT OR IGNORE INTO UserChannels_new (UserId, ChannelId, ChannelTitle, UpdateInterval, CustomIntervalHours, IsActive, CreatedAtUtc, LastGlobalSyncUtc)
            SELECT UserId, ChannelId, ChannelTitle, UpdateInterval, CustomIntervalHours, IsActive, CreatedAtUtc, LastGlobalSyncUtc
            FROM UserChannels;
            DROP TABLE UserChannels;
            ALTER TABLE UserChannels_new RENAME TO UserChannels;", connection, tx))
        {
            rebuildCmd.ExecuteNonQuery();
        }

        tx.Commit();
        _logger.LogInformation("UserChannels table migrated to multi-channel schema successfully.");
    }

    private void MigrateJsonSettingsIfNeeded()
    {
        var jsonFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "usersettings.json");

        if (!File.Exists(jsonFilePath)) return;


        _logger.LogInformation("Found legacy usersettings.json. Starting migration to SQLite...");

        try
        {
            var json = File.ReadAllText(jsonFilePath);
            var loaded = JsonSerializer.Deserialize<Dictionary<string, UserSettings>>(json);
            if (loaded != null && loaded.Count > 0)

                lock (_settingsLock)

                {
                    using var connection = new SqliteConnection(_connectionString);
                    connection.Open();

                    using var transaction = connection.BeginTransaction();

                    var insertSql = @"

                        INSERT OR REPLACE INTO UserSettings (UserId, Corners, Language, ReformatStickers, RemoveGifBackground, IsWhitelisted, CompressionCategory, CompressionMode, VideoSpeed, Effect, StaticImageAsWebp, StaticWebpAutoTrim, WebpDelivery, ChromaTolerance, VideoFormat, AspectRatio, WorkMode, UpscaleScale, UpscaleModel, UpscaleDenoise, UpscaleSharpen, UpscaleFormat)

                        VALUES ($userId, $corners, $language, $reformatStickers, $removeGifBackground, 0, $compCat, $compMode, $videoSpeed, $effect, $staticImageAsWebp, $staticWebpAutoTrim, $webpDelivery, $chromaTolerance, $videoFormat, $aspectRatio, $workMode, $upscaleScale, $upscaleModel, $upscaleDenoise, $upscaleSharpen, $upscaleFormat);";


                    using var command = new SqliteCommand(insertSql, connection, transaction);


                    var userIdParam = command.Parameters.Add("$userId", SqliteType.Integer);
                    var cornersParam = command.Parameters.Add("$corners", SqliteType.Integer);
                    var languageParam = command.Parameters.Add("$language", SqliteType.Integer);
                    var reformatParam = command.Parameters.Add("$reformatStickers", SqliteType.Integer);
                    var removeBgParam = command.Parameters.Add("$removeGifBackground", SqliteType.Integer);
                    var compCatParam = command.Parameters.Add("$compCat", SqliteType.Integer);
                    var compModeParam = command.Parameters.Add("$compMode", SqliteType.Integer);
                    var speedParam = command.Parameters.Add("$videoSpeed", SqliteType.Integer);
                    var effectParam = command.Parameters.Add("$effect", SqliteType.Integer);
                    var staticWebpParam = command.Parameters.Add("$staticImageAsWebp", SqliteType.Integer);
                    var staticWebpAutoTrimParam = command.Parameters.Add("$staticWebpAutoTrim", SqliteType.Integer);
                    var webpDeliveryParam = command.Parameters.Add("$webpDelivery", SqliteType.Integer);
                    var chromaToleranceParam = command.Parameters.Add("$chromaTolerance", SqliteType.Integer);
                    var videoFormatParam = command.Parameters.Add("$videoFormat", SqliteType.Integer);
                    var aspectRatioParam = command.Parameters.Add("$aspectRatio", SqliteType.Integer);
                    var workModeParam = command.Parameters.Add("$workMode", SqliteType.Integer);
                    var upscaleScaleParam = command.Parameters.Add("$upscaleScale", SqliteType.Integer);
                    var upscaleModelParam = command.Parameters.Add("$upscaleModel", SqliteType.Integer);
                    var upscaleDenoiseParam = command.Parameters.Add("$upscaleDenoise", SqliteType.Integer);
                    var upscaleSharpenParam = command.Parameters.Add("$upscaleSharpen", SqliteType.Integer);
                    var upscaleFormatParam = command.Parameters.Add("$upscaleFormat", SqliteType.Integer);


                    var migratedCount = 0;

                    foreach (var kvp in loaded)

                        if (long.TryParse(kvp.Key, out var userId))

                        {
                            var settings = kvp.Value;
                            userIdParam.Value = userId;
                            cornersParam.Value = (int)settings.Corners;
                            languageParam.Value = (int)settings.Language;
                            reformatParam.Value = settings.ReformatStickers ? 1 : 0;
                            removeBgParam.Value = (int)settings.RemoveGifBackground;
                            compCatParam.Value = (int)settings.CompressionCategory;
                            compModeParam.Value = (int)settings.CompressionMode;
                            speedParam.Value = (int)settings.Speed;
                            effectParam.Value = (int)settings.Effect;
                            staticWebpParam.Value = settings.StaticImageAsWebp ? 1 : 0;
                            staticWebpAutoTrimParam.Value = settings.StaticWebpAutoTrim ? 1 : 0;
                            webpDeliveryParam.Value = (int)settings.WebpDelivery;
                            chromaToleranceParam.Value = (int)settings.ChromaTolerance;
                            videoFormatParam.Value = (int)settings.VideoFormat;
                            aspectRatioParam.Value = (int)settings.AspectRatio;
                            workModeParam.Value = (int)settings.WorkMode;
                            upscaleScaleParam.Value = (int)settings.UpscaleScale;
                            upscaleModelParam.Value = (int)settings.UpscaleModel;
                            upscaleDenoiseParam.Value = (int)settings.UpscaleDenoise;
                            upscaleSharpenParam.Value = (int)settings.UpscaleSharpen;
                            upscaleFormatParam.Value = (int)settings.UpscaleFormat;


                            command.ExecuteNonQuery();
                            migratedCount++;

                            // Cache the settings as well
                            settings.UserId = userId;
                            _settings[userId] = settings;
                        }


                    transaction.Commit();

                    _logger.LogInformation("Successfully migrated {Count} user settings from JSON to SQLite.",
                        migratedCount);
                }


            // Rename the legacy JSON file so we don't attempt migration again
            var backupPath = jsonFilePath + ".bak";

            if (File.Exists(backupPath)) File.Delete(backupPath);

            File.Move(jsonFilePath, backupPath);
            _logger.LogInformation("Legacy usersettings.json renamed to usersettings.json.bak.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to migrate legacy settings from {JsonPath} to SQLite.", jsonFilePath);
        }
    }

    public UserSettings GetSettings(long userId)
    {
        if (userId <= 0)
        {
            return new UserSettings { UserId = userId };
        }

        lock (_settingsLock)
        {
            return GetOrCreateSettingsInternal(userId).Clone();
        }
    }

    private UserSettings GetOrCreateSettingsInternal(long userId)
    {
        if (_settings.TryGetValue(userId, out var cachedSettings)) return cachedSettings;

        // Load from Database
        var dbSettings = LoadSettingsFromDb(userId);
        if (dbSettings != null)
        {
            _settings[userId] = dbSettings;
            return dbSettings;
        }

        // Fallback: Create and save defaults
        var defaults = new UserSettings { UserId = userId };
        SaveSettingsToDb(defaults);
        _settings[userId] = defaults;
        return defaults;
    }

    public void UpdateSettings(long userId, Action<UserSettings> updateAction)
    {
        if (userId <= 0) return;

        lock (_settingsLock)
        {
            var userSettings = GetOrCreateSettingsInternal(userId);
            updateAction(userSettings);
            SaveSettingsToDb(userSettings);
        }
    }

    public void ResetSettings(long userId, bool preserveLanguage = true)
    {
        if (userId <= 0) return;

        lock (_settingsLock)
        {
            var userSettings = GetOrCreateSettingsInternal(userId);
            var preservedLangCode = userSettings.LanguageCode;
            var isWhitelisted = userSettings.IsWhitelisted;

            userSettings.CompressionCategory = VideoCompressionCategory.UpTo3s;
            userSettings.CompressionMode = VideoCompressionMode.Adaptive;
            userSettings.Speed = VideoSpeed.Speed1x;
            userSettings.Corners = CornerRadius.None;
            userSettings.ReformatStickers = true;
            userSettings.StaticImageAsWebp = false;
            userSettings.StaticWebpAutoTrim = false;
            userSettings.WebpDelivery = StaticWebpDelivery.Sticker;
            userSettings.RemoveGifBackground = GifBackground.None;
            userSettings.ChromaTolerance = ChromaKeyTolerance.Low;
            userSettings.VideoFormat = VideoOutputFormat.WebmSticker;
            userSettings.AspectRatio = AspectRatioPreset.Original;
            userSettings.Effect = VideoEffect.None;
            userSettings.WorkMode = BotWorkMode.Sticker;
            userSettings.UpscaleScale = UpscaleFactor.Upscale2x;
            userSettings.UpscaleModel = UpscaleModelPreset.Photo;
            userSettings.UpscaleDenoise = UpscaleDenoiseLevel.Off;
            userSettings.UpscaleSharpen = UpscaleSharpenLevel.Off;
            userSettings.UpscaleFormat = UpscaleOutputFormat.Png;
            userSettings.LanguageCode = preserveLanguage ? preservedLangCode : Localization.DefaultLanguageCode;
            userSettings.IsWhitelisted = isWhitelisted;

            SaveSettingsToDb(userSettings);
        }
    }

    public void ResetUpscaleSettings(long userId)
    {
        if (userId <= 0) return;

        lock (_settingsLock)
        {
            var userSettings = GetOrCreateSettingsInternal(userId);
            userSettings.UpscaleScale = UpscaleFactor.Upscale2x;
            userSettings.UpscaleModel = UpscaleModelPreset.Photo;
            userSettings.UpscaleDenoise = UpscaleDenoiseLevel.Off;
            userSettings.UpscaleSharpen = UpscaleSharpenLevel.Off;
            userSettings.UpscaleFormat = UpscaleOutputFormat.Png;

            SaveSettingsToDb(userSettings);
        }
    }

    private UserSettings? LoadSettingsFromDb(long userId)
    {
        try
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            var querySql = @"

                SELECT Corners, Language, ReformatStickers, RemoveGifBackground, IsWhitelisted, CompressionCategory, CompressionMode, VideoSpeed, Effect, StaticImageAsWebp, StaticWebpAutoTrim, WebpDelivery, ChromaTolerance, VideoFormat, AspectRatio, WorkMode, UpscaleScale, UpscaleModel, UpscaleDenoise, UpscaleSharpen, UpscaleFormat, LanguageCode

                FROM UserSettings
                WHERE UserId = $userId;";

            using var command = new SqliteCommand(querySql, connection);
            command.Parameters.AddWithValue("$userId", userId);

            using var reader = command.ExecuteReader();
            if (reader.Read())
            {
                var legacyLang = (BotLanguage)reader.GetInt32(1);
                var rawLangCode = reader.FieldCount > 21 && !reader.IsDBNull(21) ? reader.GetString(21) : null;
                var resolvedLangCode = !string.IsNullOrWhiteSpace(rawLangCode)
                    ? Localization.NormalizeCode(rawLangCode)
                    : Localization.ToLanguageCode(legacyLang);

                return new UserSettings
                {
                    UserId = userId,
                    Corners = (CornerRadius)reader.GetInt32(0),
                    LanguageCode = resolvedLangCode,
                    ReformatStickers = reader.GetInt32(2) != 0,
                    RemoveGifBackground = (GifBackground)reader.GetInt32(3),
                    IsWhitelisted = reader.GetInt32(4) != 0,

                    CompressionCategory = !reader.IsDBNull(5)
                        ? (VideoCompressionCategory)reader.GetInt32(5)
                        : VideoCompressionCategory.UpTo3s,

                    CompressionMode = !reader.IsDBNull(6)
                        ? (VideoCompressionMode)reader.GetInt32(6)
                        : VideoCompressionMode.Adaptive,

                    Speed = !reader.IsDBNull(7) ? (VideoSpeed)reader.GetInt32(7) : VideoSpeed.Speed1x,

                    Effect = reader.FieldCount > 8 && !reader.IsDBNull(8)
                        ? (VideoEffect)reader.GetInt32(8)
                        : VideoEffect.None,

                    StaticImageAsWebp = reader.FieldCount > 9 && !reader.IsDBNull(9) && reader.GetInt32(9) != 0,
                    StaticWebpAutoTrim = reader.FieldCount > 10 && !reader.IsDBNull(10) && reader.GetInt32(10) != 0,
                    WebpDelivery = reader.FieldCount > 11 && !reader.IsDBNull(11) && Enum.IsDefined(typeof(StaticWebpDelivery), reader.GetInt32(11))
                        ? (StaticWebpDelivery)reader.GetInt32(11)
                        : StaticWebpDelivery.Sticker,
                    ChromaTolerance = reader.FieldCount > 12 && !reader.IsDBNull(12) && Enum.IsDefined(typeof(ChromaKeyTolerance), reader.GetInt32(12))
                        ? (ChromaKeyTolerance)reader.GetInt32(12)
                        : ChromaKeyTolerance.Low,
                    VideoFormat = reader.FieldCount > 13 && !reader.IsDBNull(13) && Enum.IsDefined(typeof(VideoOutputFormat), reader.GetInt32(13))
                        ? (VideoOutputFormat)reader.GetInt32(13)
                        : VideoOutputFormat.WebmSticker,
                    AspectRatio = reader.FieldCount > 14 && !reader.IsDBNull(14) && Enum.IsDefined(typeof(AspectRatioPreset), reader.GetInt32(14))
                        ? (AspectRatioPreset)reader.GetInt32(14)
                        : AspectRatioPreset.Original,
                    WorkMode = reader.FieldCount > 15 && !reader.IsDBNull(15) && Enum.IsDefined(typeof(BotWorkMode), reader.GetInt32(15))
                        ? (BotWorkMode)reader.GetInt32(15)
                        : BotWorkMode.Sticker,
                    UpscaleScale = reader.FieldCount > 16 && !reader.IsDBNull(16) && Enum.IsDefined(typeof(UpscaleFactor), reader.GetInt32(16))
                        ? (UpscaleFactor)reader.GetInt32(16)
                        : UpscaleFactor.Upscale2x,
                    UpscaleModel = reader.FieldCount > 17 && !reader.IsDBNull(17) && Enum.IsDefined(typeof(UpscaleModelPreset), reader.GetInt32(17))
                        ? (UpscaleModelPreset)reader.GetInt32(17)
                        : UpscaleModelPreset.Photo,
                    UpscaleDenoise = reader.FieldCount > 18 && !reader.IsDBNull(18) && Enum.IsDefined(typeof(UpscaleDenoiseLevel), reader.GetInt32(18))
                        ? (UpscaleDenoiseLevel)reader.GetInt32(18)
                        : UpscaleDenoiseLevel.Off,
                    UpscaleSharpen = reader.FieldCount > 19 && !reader.IsDBNull(19) && Enum.IsDefined(typeof(UpscaleSharpenLevel), reader.GetInt32(19))
                        ? (UpscaleSharpenLevel)reader.GetInt32(19)
                        : UpscaleSharpenLevel.Off,
                    UpscaleFormat = reader.FieldCount > 20 && !reader.IsDBNull(20) && Enum.IsDefined(typeof(UpscaleOutputFormat), reader.GetInt32(20))
                        ? (UpscaleOutputFormat)reader.GetInt32(20)
                        : UpscaleOutputFormat.Png
                };
            }
        }

        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to load user settings for UserId {UserId} from SQLite.", userId);
        }

        return null;
    }

    private void SaveSettingsToDb(UserSettings settings)
    {
        try
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            var insertSql = @"
                INSERT OR REPLACE INTO UserSettings (UserId, Corners, Language, ReformatStickers, RemoveGifBackground, IsWhitelisted, CompressionCategory, CompressionMode, VideoSpeed, Effect, StaticImageAsWebp, StaticWebpAutoTrim, WebpDelivery, ChromaTolerance, VideoFormat, AspectRatio, WorkMode, UpscaleScale, UpscaleModel, UpscaleDenoise, UpscaleSharpen, UpscaleFormat, LanguageCode)
                VALUES ($userId, $corners, $language, $reformatStickers, $removeGifBackground, $isWhitelisted, $compressionCategory, $compressionMode, $videoSpeed, $effect, $staticImageAsWebp, $staticWebpAutoTrim, $webpDelivery, $chromaTolerance, $videoFormat, $aspectRatio, $workMode, $upscaleScale, $upscaleModel, $upscaleDenoise, $upscaleSharpen, $upscaleFormat, $languageCode);";


            using var command = new SqliteCommand(insertSql, connection);
            command.Parameters.AddWithValue("$userId", settings.UserId);
            command.Parameters.AddWithValue("$corners", (int)settings.Corners);
            command.Parameters.AddWithValue("$language", (int)settings.Language);
            command.Parameters.AddWithValue("$languageCode", settings.LanguageCode);
            command.Parameters.AddWithValue("$reformatStickers", settings.ReformatStickers ? 1 : 0);
            command.Parameters.AddWithValue("$removeGifBackground", (int)settings.RemoveGifBackground);
            command.Parameters.AddWithValue("$isWhitelisted", settings.IsWhitelisted ? 1 : 0);
            command.Parameters.AddWithValue("$compressionCategory", (int)settings.CompressionCategory);
            command.Parameters.AddWithValue("$compressionMode", (int)settings.CompressionMode);
            command.Parameters.AddWithValue("$videoSpeed", (int)settings.Speed);
            command.Parameters.AddWithValue("$effect", (int)settings.Effect);
            command.Parameters.AddWithValue("$staticImageAsWebp", settings.StaticImageAsWebp ? 1 : 0);
            command.Parameters.AddWithValue("$staticWebpAutoTrim", settings.StaticWebpAutoTrim ? 1 : 0);
            command.Parameters.AddWithValue("$webpDelivery", (int)settings.WebpDelivery);
            command.Parameters.AddWithValue("$chromaTolerance", (int)settings.ChromaTolerance);
            command.Parameters.AddWithValue("$videoFormat", (int)settings.VideoFormat);
            command.Parameters.AddWithValue("$aspectRatio", (int)settings.AspectRatio);
            command.Parameters.AddWithValue("$workMode", (int)settings.WorkMode);
            command.Parameters.AddWithValue("$upscaleScale", (int)settings.UpscaleScale);
            command.Parameters.AddWithValue("$upscaleModel", (int)settings.UpscaleModel);
            command.Parameters.AddWithValue("$upscaleDenoise", (int)settings.UpscaleDenoise);
            command.Parameters.AddWithValue("$upscaleSharpen", (int)settings.UpscaleSharpen);
            command.Parameters.AddWithValue("$upscaleFormat", (int)settings.UpscaleFormat);

            command.ExecuteNonQuery();
            _logger.LogDebug("Saved user settings for UserId {UserId} to SQLite.", settings.UserId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save user settings for UserId {UserId} to SQLite.", settings.UserId);
        }
    }

    #region Global Stats Helpers

    public void IncrementStat(string key, long value = 1)
    {
        lock (_statsLock)
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                connection.Open();

                var sql = @"
                    INSERT INTO GlobalStats (StatKey, StatValue)
                    VALUES ($key, $value)
                    ON CONFLICT(StatKey) DO UPDATE SET StatValue = StatValue + $value;";

                using var command = new SqliteCommand(sql, connection);
                command.Parameters.AddWithValue("$key", key);
                command.Parameters.AddWithValue("$value", value);
                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to increment stat {Key} by {Value}.", key, value);
            }
        }
    }

    public Dictionary<string, long> GetGlobalStats()
    {
        var stats = new Dictionary<string, long>
        {
            { "MediaReceived", 0 },
            { "StickersCreated", 0 },
            { "StickersReformatted", 0 },
            { "ImagesUpscaled", 0 },
            { "ProcessedBytes", 0 }
        };

        lock (_statsLock)
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                connection.Open();

                var querySql = "SELECT StatKey, StatValue FROM GlobalStats;";
                using var command = new SqliteCommand(querySql, connection);
                using var reader = command.ExecuteReader();

                while (reader.Read())
                {
                    var key = reader.GetString(0);
                    var val = reader.GetInt64(1);
                    stats[key] = val;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to load global stats from SQLite.");
            }
        }

        return stats;
    }

    #endregion

    #region Username Mapping

    public void SaveUsernameMap(string username, long userId)
    {
        RecordUsername(userId, username);
    }


    public void RecordUsername(long userId, string? username)
    {
        if (string.IsNullOrWhiteSpace(username)) return;

        username = username.Trim().TrimStart('@').ToLower();
        lock (_settingsLock)
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                connection.Open();

                var sql = @"
                    INSERT INTO UsernameMap (Username, UserId)
                    VALUES ($username, $userId)
                    ON CONFLICT(Username) DO UPDATE SET UserId = $userId;";

                using var command = new SqliteCommand(sql, connection);
                command.Parameters.AddWithValue("$username", username);
                command.Parameters.AddWithValue("$userId", userId);
                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to record username {Username} for {UserId}.", username, userId);
            }
        }
    }

    public long? GetUserIdByUsername(string username)
    {
        if (string.IsNullOrWhiteSpace(username)) return null;

        username = username.Trim().TrimStart('@').ToLower();
        lock (_settingsLock)
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                connection.Open();

                var querySql = "SELECT UserId FROM UsernameMap WHERE Username = $username;";
                using var command = new SqliteCommand(querySql, connection);
                command.Parameters.AddWithValue("$username", username);

                var result = command.ExecuteScalar();

                if (result != null && long.TryParse(result.ToString(), out var uid)) return uid;
            }

            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to get UserId by username {Username}.", username);
            }
        }

        return null;
    }

    public List<(long UserId, string? Username)> GetWhitelistedUsers()
    {
        var result = new List<(long UserId, string? Username)>();
        lock (_settingsLock)
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                connection.Open();

                var querySql = @"
                    SELECT u.UserId, m.Username
                    FROM UserSettings u
                    LEFT JOIN UsernameMap m ON u.UserId = m.UserId
                    WHERE u.IsWhitelisted = 1;";
                
                using var command = new SqliteCommand(querySql, connection);
                using var reader = command.ExecuteReader();
                
                while (reader.Read())
                {
                    var uid = reader.GetInt64(0);

                    var username = reader.IsDBNull(1) ? null : reader.GetString(1);

                    result.Add((uid, username));
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to get whitelisted users.");
            }
        }

        return result;
    }

    #endregion

    #region Sticker Packs & Channels

    public void UpsertUserChannel(UserChannelConfig channel)
    {
        lock (_packsLock)
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                connection.Open();

                var sql = @"
                    INSERT INTO UserChannels (UserId, ChannelId, ChannelTitle, UpdateInterval, CustomIntervalHours, IsActive, CreatedAtUtc, LastGlobalSyncUtc)
                    VALUES ($userId, $channelId, $title, $interval, $customHours, $isActive, $createdAt, $lastSync)
                    ON CONFLICT(UserId, ChannelId) DO UPDATE SET
                        ChannelTitle = excluded.ChannelTitle,
                        UpdateInterval = excluded.UpdateInterval,
                        CustomIntervalHours = excluded.CustomIntervalHours,
                        IsActive = excluded.IsActive,
                        LastGlobalSyncUtc = excluded.LastGlobalSyncUtc;";

                using var command = new SqliteCommand(sql, connection);
                command.Parameters.AddWithValue("$userId", channel.UserId);
                command.Parameters.AddWithValue("$channelId", channel.ChannelId);
                command.Parameters.AddWithValue("$title", channel.ChannelTitle);
                command.Parameters.AddWithValue("$interval", (int)channel.UpdateInterval);
                command.Parameters.AddWithValue("$customHours", channel.CustomIntervalHours);
                command.Parameters.AddWithValue("$isActive", channel.IsActive ? 1 : 0);
                command.Parameters.AddWithValue("$createdAt", channel.CreatedAtUtc.ToString("O"));
                command.Parameters.AddWithValue("$lastSync", channel.LastGlobalSyncUtc.HasValue ? channel.LastGlobalSyncUtc.Value.ToString("O") : DBNull.Value);

                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to upsert UserChannel for user {UserId}, channel {ChannelId}.", channel.UserId, channel.ChannelId);
                throw;
            }
        }
    }

    public UserChannelConfig? GetUserChannel(long userId)
    {
        return GetUserChannels(userId, activeOnly: false).FirstOrDefault();
    }

    public UserChannelConfig? GetUserChannel(long userId, long channelId)
    {
        lock (_packsLock)
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                connection.Open();

                var sql = @"SELECT UserId, ChannelId, ChannelTitle, UpdateInterval, CustomIntervalHours, IsActive, CreatedAtUtc, LastGlobalSyncUtc
                            FROM UserChannels WHERE UserId = $userId AND ChannelId = $channelId;";
                using var command = new SqliteCommand(sql, connection);
                command.Parameters.AddWithValue("$userId", userId);
                command.Parameters.AddWithValue("$channelId", channelId);

                using var reader = command.ExecuteReader();
                if (reader.Read())
                    return ReadUserChannel(reader);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to get UserChannel for user {UserId}, channel {ChannelId}.", userId, channelId);
            }
            return null;
        }
    }

    public List<UserChannelConfig> GetUserChannels(long userId, bool activeOnly = false)
    {
        var list = new List<UserChannelConfig>();
        lock (_packsLock)
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                connection.Open();

                var sql = activeOnly
                    ? @"SELECT UserId, ChannelId, ChannelTitle, UpdateInterval, CustomIntervalHours, IsActive, CreatedAtUtc, LastGlobalSyncUtc
                        FROM UserChannels WHERE UserId = $userId AND IsActive = 1 ORDER BY CreatedAtUtc ASC;"
                    : @"SELECT UserId, ChannelId, ChannelTitle, UpdateInterval, CustomIntervalHours, IsActive, CreatedAtUtc, LastGlobalSyncUtc
                        FROM UserChannels WHERE UserId = $userId ORDER BY IsActive DESC, CreatedAtUtc ASC;";
                using var command = new SqliteCommand(sql, connection);
                command.Parameters.AddWithValue("$userId", userId);

                using var reader = command.ExecuteReader();
                while (reader.Read())
                    list.Add(ReadUserChannel(reader));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to get UserChannels for user {UserId}.", userId);
            }
        }
        return list;
    }

    public bool RemoveUserChannel(long userId, long channelId)
    {
        lock (_packsLock)
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                connection.Open();

                var sql = "DELETE FROM UserChannels WHERE UserId = $userId AND ChannelId = $channelId;";
                using var command = new SqliteCommand(sql, connection);
                command.Parameters.AddWithValue("$userId", userId);
                command.Parameters.AddWithValue("$channelId", channelId);
                return command.ExecuteNonQuery() > 0;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to remove UserChannel {ChannelId} for user {UserId}.", channelId, userId);
                return false;
            }
        }
    }

    private static UserChannelConfig ReadUserChannel(SqliteDataReader reader) => new()
    {
        UserId = reader.GetInt64(0),
        ChannelId = reader.GetInt64(1),
        ChannelTitle = reader.GetString(2),
        UpdateInterval = (StatsUpdateInterval)reader.GetInt32(3),
        CustomIntervalHours = reader.GetInt32(4),
        IsActive = reader.GetInt32(5) == 1,
        CreatedAtUtc = DateTime.TryParse(reader.GetString(6), null, System.Globalization.DateTimeStyles.RoundtripKind, out var cDate) ? cDate : DateTime.UtcNow,
        LastGlobalSyncUtc = !reader.IsDBNull(7) && DateTime.TryParse(reader.GetString(7), null, System.Globalization.DateTimeStyles.RoundtripKind, out var sDate) ? sDate : null
    };

    public void DeactivateUserChannelByChannelId(long channelId)
    {
        lock (_packsLock)
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                connection.Open();

                var sql = "UPDATE UserChannels SET IsActive = 0 WHERE ChannelId = $channelId;";
                using var command = new SqliteCommand(sql, connection);
                command.Parameters.AddWithValue("$channelId", channelId);
                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to deactivate UserChannel for channel {ChannelId}.", channelId);
            }
        }
    }

    public long UpsertStickerPack(TrackedStickerPack pack)
    {
        lock (_packsLock)
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                connection.Open();

                var sql = @"
                    INSERT INTO TrackedStickerPacks (
                        OwnerUserId, ShortName, Title, CreatedDate, ChannelId, ChannelMessageId,
                        UpdateInterval, CustomIntervalHours, NextReminderUtc, LastReminderSentUtc,
                        AllTimeUsed, AllTimeInstalled, AllTimeDeleted,
                        DiffUsed, DiffInstalled, DiffDeleted, LastUpdatedUtc
                    )
                    VALUES (
                        $ownerUserId, $shortName, $title, $createdDate, $channelId, $channelMessageId,
                        $interval, $customHours, $nextReminder, $lastReminder,
                        $used, $installed, $deleted,
                        $diffUsed, $diffInstalled, $diffDeleted, $lastUpdated
                    )
                    ON CONFLICT(OwnerUserId, ShortName) DO UPDATE SET
                        Title = excluded.Title,
                        CreatedDate = excluded.CreatedDate,
                        ChannelId = excluded.ChannelId,
                        ChannelMessageId = COALESCE(excluded.ChannelMessageId, TrackedStickerPacks.ChannelMessageId),
                        UpdateInterval = excluded.UpdateInterval,
                        CustomIntervalHours = excluded.CustomIntervalHours,
                        NextReminderUtc = excluded.NextReminderUtc,
                        AllTimeUsed = excluded.AllTimeUsed,
                        AllTimeInstalled = excluded.AllTimeInstalled,
                        AllTimeDeleted = excluded.AllTimeDeleted,
                        DiffUsed = excluded.DiffUsed,
                        DiffInstalled = excluded.DiffInstalled,
                        DiffDeleted = excluded.DiffDeleted,
                        LastUpdatedUtc = excluded.LastUpdatedUtc
                    RETURNING Id;";

                using var command = new SqliteCommand(sql, connection);
                command.Parameters.AddWithValue("$ownerUserId", pack.OwnerUserId);
                command.Parameters.AddWithValue("$shortName", pack.ShortName);
                command.Parameters.AddWithValue("$title", pack.Title);
                command.Parameters.AddWithValue("$createdDate", pack.CreatedDate.ToString("O"));
                command.Parameters.AddWithValue("$channelId", pack.ChannelId.HasValue ? pack.ChannelId.Value : DBNull.Value);
                command.Parameters.AddWithValue("$channelMessageId", pack.ChannelMessageId.HasValue ? pack.ChannelMessageId.Value : DBNull.Value);
                command.Parameters.AddWithValue("$interval", (int)pack.UpdateInterval);
                command.Parameters.AddWithValue("$customHours", pack.CustomIntervalHours);
                command.Parameters.AddWithValue("$nextReminder", pack.NextReminderUtc.HasValue ? pack.NextReminderUtc.Value.ToString("O") : DBNull.Value);
                command.Parameters.AddWithValue("$lastReminder", pack.LastReminderSentUtc.HasValue ? pack.LastReminderSentUtc.Value.ToString("O") : DBNull.Value);
                command.Parameters.AddWithValue("$used", pack.AllTimeUsed);
                command.Parameters.AddWithValue("$installed", pack.AllTimeInstalled);
                command.Parameters.AddWithValue("$deleted", pack.AllTimeDeleted);
                command.Parameters.AddWithValue("$diffUsed", pack.DiffUsed);
                command.Parameters.AddWithValue("$diffInstalled", pack.DiffInstalled);
                command.Parameters.AddWithValue("$diffDeleted", pack.DiffDeleted);
                command.Parameters.AddWithValue("$lastUpdated", pack.LastUpdatedUtc.HasValue ? pack.LastUpdatedUtc.Value.ToString("O") : DBNull.Value);

                var result = command.ExecuteScalar();
                if (result != null && long.TryParse(result.ToString(), out var newId))
                {
                    pack.Id = newId;
                    return newId;
                }
                return pack.Id;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to upsert TrackedStickerPack {ShortName} for user {UserId}.", pack.ShortName, pack.OwnerUserId);
                throw;
            }
        }
    }

    public List<TrackedStickerPack> GetTrackedPacks(long userId)
    {
        var list = new List<TrackedStickerPack>();
        lock (_packsLock)
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                connection.Open();

                var sql = "SELECT * FROM TrackedStickerPacks WHERE OwnerUserId = $userId ORDER BY Id ASC;";
                using var command = new SqliteCommand(sql, connection);
                command.Parameters.AddWithValue("$userId", userId);

                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    list.Add(ReadTrackedPack(reader));
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to get tracked sticker packs for user {UserId}.", userId);
            }
        }
        return list;
    }

    public TrackedStickerPack? GetTrackedPack(long userId, string shortName)
    {
        lock (_packsLock)
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                connection.Open();

                var sql = "SELECT * FROM TrackedStickerPacks WHERE OwnerUserId = $userId AND LOWER(ShortName) = LOWER($shortName);";
                using var command = new SqliteCommand(sql, connection);
                command.Parameters.AddWithValue("$userId", userId);
                command.Parameters.AddWithValue("$shortName", shortName.Trim());

                using var reader = command.ExecuteReader();
                if (reader.Read())
                {
                    return ReadTrackedPack(reader);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to get tracked pack {ShortName} for user {UserId}.", shortName, userId);
            }
            return null;
        }
    }

    public TrackedStickerPack? GetTrackedPackById(long id)
    {
        lock (_packsLock)
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                connection.Open();

                var sql = "SELECT * FROM TrackedStickerPacks WHERE Id = $id;";
                using var command = new SqliteCommand(sql, connection);
                command.Parameters.AddWithValue("$id", id);

                using var reader = command.ExecuteReader();
                if (reader.Read())
                {
                    return ReadTrackedPack(reader);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to get tracked pack by Id {Id}.", id);
            }
            return null;
        }
    }

    public bool DeleteTrackedPack(long userId, string shortName)
    {
        lock (_packsLock)
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                connection.Open();

                var sql = "DELETE FROM TrackedStickerPacks WHERE OwnerUserId = $userId AND LOWER(ShortName) = LOWER($shortName);";
                using var command = new SqliteCommand(sql, connection);
                command.Parameters.AddWithValue("$userId", userId);
                command.Parameters.AddWithValue("$shortName", shortName.Trim());

                var rows = command.ExecuteNonQuery();
                return rows > 0;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to delete tracked pack {ShortName} for user {UserId}.", shortName, userId);
                return false;
            }
        }
    }

    public void UpdateStickerPackMessageId(long packId, int messageId)
    {
        lock (_packsLock)
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                connection.Open();

                var sql = "UPDATE TrackedStickerPacks SET ChannelMessageId = $messageId WHERE Id = $packId;";
                using var command = new SqliteCommand(sql, connection);
                command.Parameters.AddWithValue("$messageId", messageId);
                command.Parameters.AddWithValue("$packId", packId);
                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to update ChannelMessageId for pack {PackId}.", packId);
            }
        }
    }

    public void UpdateStickerPackStats(
        long packId,
        long used,
        long installed,
        long deleted,
        long diffUsed,
        long diffInstalled,
        long diffDeleted,
        DateTime updatedUtc)
    {
        lock (_packsLock)
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                connection.Open();

                var sql = @"
                    UPDATE TrackedStickerPacks
                    SET AllTimeUsed = $used,
                        AllTimeInstalled = $installed,
                        AllTimeDeleted = $deleted,
                        DiffUsed = $diffUsed,
                        DiffInstalled = $diffInstalled,
                        DiffDeleted = $diffDeleted,
                        LastUpdatedUtc = $updatedUtc
                    WHERE Id = $packId;";

                using var command = new SqliteCommand(sql, connection);
                command.Parameters.AddWithValue("$used", used);
                command.Parameters.AddWithValue("$installed", installed);
                command.Parameters.AddWithValue("$deleted", deleted);
                command.Parameters.AddWithValue("$diffUsed", diffUsed);
                command.Parameters.AddWithValue("$diffInstalled", diffInstalled);
                command.Parameters.AddWithValue("$diffDeleted", diffDeleted);
                command.Parameters.AddWithValue("$updatedUtc", updatedUtc.ToString("O"));
                command.Parameters.AddWithValue("$packId", packId);

                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to update stats for pack {PackId}.", packId);
            }
        }
    }

    public void RecordStatsHistory(
        long packId,
        long used,
        long installed,
        long deleted,
        long diffUsed,
        long diffInstalled,
        long diffDeleted,
        DateTime? recordedUtc = null)
    {
        lock (_packsLock)
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                connection.Open();

                var sql = @"
                    INSERT INTO StickerPackStatsHistory (PackId, RecordedUtc, Used, Installed, Deleted, DiffUsed, DiffInstalled, DiffDeleted)
                    VALUES ($packId, $recordedUtc, $used, $installed, $deleted, $diffUsed, $diffInstalled, $diffDeleted);";

                using var command = new SqliteCommand(sql, connection);
                command.Parameters.AddWithValue("$packId", packId);
                command.Parameters.AddWithValue("$recordedUtc", (recordedUtc ?? DateTime.UtcNow).ToString("O"));
                command.Parameters.AddWithValue("$used", used);
                command.Parameters.AddWithValue("$installed", installed);
                command.Parameters.AddWithValue("$deleted", deleted);
                command.Parameters.AddWithValue("$diffUsed", diffUsed);
                command.Parameters.AddWithValue("$diffInstalled", diffInstalled);
                command.Parameters.AddWithValue("$diffDeleted", diffDeleted);

                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to record stats history for pack {PackId}.", packId);
            }
        }
    }

    public List<TrackedStickerPack> GetDuePacksForReminder(DateTime utcNow)
    {
        var list = new List<TrackedStickerPack>();
        lock (_packsLock)
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                connection.Open();

                var sql = @"
                    SELECT * FROM TrackedStickerPacks
                    WHERE UpdateInterval != 0
                      AND NextReminderUtc IS NOT NULL
                      AND NextReminderUtc <= $nowUtc;";

                using var command = new SqliteCommand(sql, connection);
                command.Parameters.AddWithValue("$nowUtc", utcNow.ToString("O"));

                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    list.Add(ReadTrackedPack(reader));
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to query due packs for reminder.");
            }
        }
        return list;
    }

    public void UpdatePackReminderSchedule(long packId, DateTime? nextReminderUtc, DateTime? lastReminderSentUtc = null)
    {
        lock (_packsLock)
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                connection.Open();

                var sql = @"
                    UPDATE TrackedStickerPacks
                    SET NextReminderUtc = $nextReminder,
                        LastReminderSentUtc = COALESCE($lastReminder, LastReminderSentUtc)
                    WHERE Id = $packId;";

                using var command = new SqliteCommand(sql, connection);
                command.Parameters.AddWithValue("$nextReminder", nextReminderUtc.HasValue ? nextReminderUtc.Value.ToString("O") : DBNull.Value);
                command.Parameters.AddWithValue("$lastReminder", lastReminderSentUtc.HasValue ? lastReminderSentUtc.Value.ToString("O") : DBNull.Value);
                command.Parameters.AddWithValue("$packId", packId);

                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to update reminder schedule for pack {PackId}.", packId);
            }
        }
    }

    public void UpdatePackCreatedDate(long packId, DateTime createdDate)
    {
        lock (_packsLock)
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                connection.Open();

                var sql = "UPDATE TrackedStickerPacks SET CreatedDate = $createdDate WHERE Id = $packId;";
                using var command = new SqliteCommand(sql, connection);
                command.Parameters.AddWithValue("$createdDate", createdDate.ToString("O"));
                command.Parameters.AddWithValue("$packId", packId);
                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to update CreatedDate for pack {PackId}.", packId);
            }
        }
    }

    public void UpdatePackChannelBinding(long packId, long? channelId, int? channelMessageId)
    {
        lock (_packsLock)
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                connection.Open();

                var sql = "UPDATE TrackedStickerPacks SET ChannelId = $channelId, ChannelMessageId = $messageId WHERE Id = $packId;";
                using var command = new SqliteCommand(sql, connection);
                command.Parameters.AddWithValue("$channelId", channelId.HasValue ? channelId.Value : DBNull.Value);
                command.Parameters.AddWithValue("$messageId", channelMessageId.HasValue ? channelMessageId.Value : DBNull.Value);
                command.Parameters.AddWithValue("$packId", packId);
                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to update channel binding for pack {PackId}.", packId);
            }
        }
    }

    public List<StickerPackStatsHistory> GetPackStatsHistory(long packId, int limit = 60)
    {
        var list = new List<StickerPackStatsHistory>();
        lock (_packsLock)
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                connection.Open();

                var sql = @"
                    SELECT Id, PackId, RecordedUtc, Used, Installed, Deleted, DiffUsed, DiffInstalled, DiffDeleted
                    FROM (
                        SELECT Id, PackId, RecordedUtc, Used, Installed, Deleted, DiffUsed, DiffInstalled, DiffDeleted
                        FROM StickerPackStatsHistory
                        WHERE PackId = $packId
                        ORDER BY RecordedUtc DESC
                        LIMIT $limit
                    )
                    ORDER BY RecordedUtc ASC;";
                using var command = new SqliteCommand(sql, connection);
                command.Parameters.AddWithValue("$packId", packId);
                command.Parameters.AddWithValue("$limit", Math.Max(1, limit));

                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    list.Add(new StickerPackStatsHistory
                    {
                        Id = reader.GetInt64(0),
                        PackId = reader.GetInt64(1),
                        RecordedUtc = DateTime.TryParse(reader.GetString(2), null, System.Globalization.DateTimeStyles.RoundtripKind, out var rDate) ? rDate : DateTime.UtcNow,
                        Used = reader.GetInt64(3),
                        Installed = reader.GetInt64(4),
                        Deleted = reader.GetInt64(5),
                        DiffUsed = reader.GetInt64(6),
                        DiffInstalled = reader.GetInt64(7),
                        DiffDeleted = reader.GetInt64(8)
                    });
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to load stats history for pack {PackId}.", packId);
            }
        }
        return list;
    }

    public void UpdatePackScheduleSettings(long packId, StatsUpdateInterval interval, int customHours, DateTime? nextReminderUtc)
    {
        lock (_packsLock)
        {
            try
            {
                using var connection = new SqliteConnection(_connectionString);
                connection.Open();

                var sql = @"
                    UPDATE TrackedStickerPacks
                    SET UpdateInterval = $interval,
                        CustomIntervalHours = $customHours,
                        NextReminderUtc = $nextReminder
                    WHERE Id = $packId;";

                using var command = new SqliteCommand(sql, connection);
                command.Parameters.AddWithValue("$interval", (int)interval);
                command.Parameters.AddWithValue("$customHours", customHours);
                command.Parameters.AddWithValue("$nextReminder", nextReminderUtc.HasValue ? nextReminderUtc.Value.ToString("O") : DBNull.Value);
                command.Parameters.AddWithValue("$packId", packId);

                command.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to update schedule settings for pack {PackId}.", packId);
            }
        }
    }

    private static TrackedStickerPack ReadTrackedPack(SqliteDataReader reader)
    {
        return new TrackedStickerPack
        {
            Id = reader.GetInt64(reader.GetOrdinal("Id")),
            OwnerUserId = reader.GetInt64(reader.GetOrdinal("OwnerUserId")),
            ShortName = reader.GetString(reader.GetOrdinal("ShortName")),
            Title = reader.GetString(reader.GetOrdinal("Title")),
            CreatedDate = DateTime.TryParse(reader.GetString(reader.GetOrdinal("CreatedDate")), null, System.Globalization.DateTimeStyles.RoundtripKind, out var cDate) ? cDate : DateTime.UtcNow,
            ChannelId = reader.IsDBNull(reader.GetOrdinal("ChannelId")) ? null : reader.GetInt64(reader.GetOrdinal("ChannelId")),
            ChannelMessageId = reader.IsDBNull(reader.GetOrdinal("ChannelMessageId")) ? null : reader.GetInt32(reader.GetOrdinal("ChannelMessageId")),
            UpdateInterval = (StatsUpdateInterval)reader.GetInt32(reader.GetOrdinal("UpdateInterval")),
            CustomIntervalHours = reader.GetInt32(reader.GetOrdinal("CustomIntervalHours")),
            NextReminderUtc = !reader.IsDBNull(reader.GetOrdinal("NextReminderUtc")) && DateTime.TryParse(reader.GetString(reader.GetOrdinal("NextReminderUtc")), null, System.Globalization.DateTimeStyles.RoundtripKind, out var nDate) ? nDate : null,
            LastReminderSentUtc = !reader.IsDBNull(reader.GetOrdinal("LastReminderSentUtc")) && DateTime.TryParse(reader.GetString(reader.GetOrdinal("LastReminderSentUtc")), null, System.Globalization.DateTimeStyles.RoundtripKind, out var lDate) ? lDate : null,
            AllTimeUsed = reader.GetInt64(reader.GetOrdinal("AllTimeUsed")),
            AllTimeInstalled = reader.GetInt64(reader.GetOrdinal("AllTimeInstalled")),
            AllTimeDeleted = reader.GetInt64(reader.GetOrdinal("AllTimeDeleted")),
            DiffUsed = reader.GetInt64(reader.GetOrdinal("DiffUsed")),
            DiffInstalled = reader.GetInt64(reader.GetOrdinal("DiffInstalled")),
            DiffDeleted = reader.GetInt64(reader.GetOrdinal("DiffDeleted")),
            LastUpdatedUtc = !reader.IsDBNull(reader.GetOrdinal("LastUpdatedUtc")) && DateTime.TryParse(reader.GetString(reader.GetOrdinal("LastUpdatedUtc")), null, System.Globalization.DateTimeStyles.RoundtripKind, out var uDate) ? uDate : null
        };
    }

    #endregion
}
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
    private readonly object _lock = new();

    public UserSettingsService(ILogger<UserSettingsService> logger)
    {
        _logger = logger;
        _dbPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "usersettings.db");
        _connectionString = $"Data Source={_dbPath}";
        
        InitializeDatabase();
        MigrateJsonSettingsIfNeeded();
    }

    private void InitializeDatabase()
    {
        try
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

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
                    Effect INTEGER NOT NULL DEFAULT 0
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

            _logger.LogInformation("SQLite database initialized successfully at {DbPath}.", _dbPath);
        }
        catch (Exception ex)
        {
            _logger.LogCritical(ex, "Failed to initialize SQLite database at {DbPath}.", _dbPath);
            throw;
        }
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

                lock (_lock)

                {
                    using var connection = new SqliteConnection(_connectionString);
                    connection.Open();

                    using var transaction = connection.BeginTransaction();

                    var insertSql = @"

                        INSERT OR REPLACE INTO UserSettings (UserId, Corners, Language, ReformatStickers, RemoveGifBackground, IsWhitelisted, CompressionCategory, CompressionMode, VideoSpeed, Effect)

                        VALUES ($userId, $corners, $language, $reformatStickers, $removeGifBackground, 0, $compCat, $compMode, $videoSpeed, $effect);";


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
        lock (_lock)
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
    }

    public void UpdateSettings(long userId, Action<UserSettings> updateAction)
    {
        lock (_lock)
        {
            var userSettings = GetSettings(userId);
            updateAction(userSettings);
            SaveSettingsToDb(userSettings);
        }
    }

    public void ResetSettings(long userId, bool preserveLanguage = true)
    {
        lock (_lock)
        {
            var userSettings = GetSettings(userId);
            var preservedLang = userSettings.Language;
            var isWhitelisted = userSettings.IsWhitelisted;

            userSettings.CompressionCategory = VideoCompressionCategory.UpTo3s;
            userSettings.CompressionMode = VideoCompressionMode.Adaptive;
            userSettings.Speed = VideoSpeed.Speed1x;
            userSettings.Corners = CornerRadius.None;
            userSettings.ReformatStickers = true;
            userSettings.RemoveGifBackground = GifBackground.None;

            userSettings.Effect = VideoEffect.None;

            if (!preserveLanguage) userSettings.Language = BotLanguage.UA;

            userSettings.IsWhitelisted = isWhitelisted;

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

                SELECT Corners, Language, ReformatStickers, RemoveGifBackground, IsWhitelisted, CompressionCategory, CompressionMode, VideoSpeed, Effect

                FROM UserSettings
                WHERE UserId = $userId;";

            using var command = new SqliteCommand(querySql, connection);
            command.Parameters.AddWithValue("$userId", userId);

            using var reader = command.ExecuteReader();
            if (reader.Read())
                return new UserSettings
                {
                    UserId = userId,
                    Corners = (CornerRadius)reader.GetInt32(0),
                    Language = (BotLanguage)reader.GetInt32(1),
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
                        : VideoEffect.None
                };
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
                INSERT OR REPLACE INTO UserSettings (UserId, Corners, Language, ReformatStickers, RemoveGifBackground, IsWhitelisted, CompressionCategory, CompressionMode, VideoSpeed, Effect)
                VALUES ($userId, $corners, $language, $reformatStickers, $removeGifBackground, $isWhitelisted, $compressionCategory, $compressionMode, $videoSpeed, $effect);";


            using var command = new SqliteCommand(insertSql, connection);
            command.Parameters.AddWithValue("$userId", settings.UserId);
            command.Parameters.AddWithValue("$corners", (int)settings.Corners);
            command.Parameters.AddWithValue("$language", (int)settings.Language);
            command.Parameters.AddWithValue("$reformatStickers", settings.ReformatStickers ? 1 : 0);
            command.Parameters.AddWithValue("$removeGifBackground", (int)settings.RemoveGifBackground);
            command.Parameters.AddWithValue("$isWhitelisted", settings.IsWhitelisted ? 1 : 0);
            command.Parameters.AddWithValue("$compressionCategory", (int)settings.CompressionCategory);
            command.Parameters.AddWithValue("$compressionMode", (int)settings.CompressionMode);
            command.Parameters.AddWithValue("$videoSpeed", (int)settings.Speed);
            command.Parameters.AddWithValue("$effect", (int)settings.Effect);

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
        lock (_lock)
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
            { "ProcessedBytes", 0 }
        };

        lock (_lock)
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
        lock (_lock)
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
        lock (_lock)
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
        lock (_lock)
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
}
using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SharpSevenZip;
using Starward.Core;
using Starward.Core.HoYoPlay;
using Starward.Features.GameLauncher;
using Starward.Features.GameSelector;
using Starward.GameInstall;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.Database.CloudBackup;

/// <summary>
/// Orchestrates encrypted/plain SQLite database cloud backups, retention pruning, listing, and safe restore
/// across WebDAV, S3-compatible object storage, and local/synced folders (OneDrive, Dropbox, NAS).
/// Supports enabling multiple destinations simultaneously.
/// </summary>
internal sealed class CloudBackupService : IDisposable
{
    private const int MaxRestoreArchiveEntries = 32;
    private const long MaxRestoreDatabaseBytes = 2L * 1024 * 1024 * 1024;
    private static readonly byte[] SqliteMagicHeader = Encoding.ASCII.GetBytes("SQLite format 3\0");
    private static readonly HashSet<string> ScreenshotExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".jxl", ".avif", ".bmp", ".jxr", ".heic",
    };

    private sealed record ScreenshotSyncSource(string LocalRoot, string RemotePrefix);

    private readonly ILogger<CloudBackupService> _logger;
    private readonly HttpClient _httpClient;
    private readonly SemaphoreSlim _backupLock = new(1, 1);
    private readonly CancellationTokenSource _disposeCts = new();
    private int _startupCheckScheduled;

    internal static string ProfileDirectory
    {
        get
        {
            string folder = AppConfig.UserDataFolder ?? throw new InvalidOperationException(Lang.CloudBackup_NoDataFolder);
            string path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)).ToUpperInvariant();
            string id = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(path)));
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Starward", "CloudBackup", id);
        }
    }

    private static string ConfigFilePath =>
        Path.Combine(ProfileDirectory, "cloud_backup_config.json");

    public CloudBackupService(ILogger<CloudBackupService> logger)
    {
        _logger = logger;
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.None,
            ConnectTimeout = TimeSpan.FromSeconds(15),
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(45),
        };
        _httpClient = new HttpClient(handler, disposeHandler: true)
        {
            Timeout = TimeSpan.FromMinutes(5),
            DefaultRequestVersion = HttpVersion.Version11,
            DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
        };
    }

    public void Dispose()
    {
        try { _disposeCts.Cancel(); } catch { }
        _disposeCts.Dispose();
        _httpClient.Dispose();
        _backupLock.Dispose();
    }

    public static string GetProviderDisplayName(CloudBackupProviderType providerType) => providerType switch
    {
        CloudBackupProviderType.LocalFolder => Lang.CloudBackup_SyncedFolder,
        CloudBackupProviderType.WebDav => "WebDAV",
        CloudBackupProviderType.S3 => "S3",
        _ => Lang.CloudBackup_Disabled,
    };

    public CloudBackupSettings LoadSettings()
    {
        try
        {
            string path = ConfigFilePath;
            if (File.Exists(path))
            {
                var settings = JsonSerializer.Deserialize(File.ReadAllText(path), CloudBackupJsonContext.Default.CloudBackupSettings) ?? new CloudBackupSettings();
                settings.Normalize();
                return settings;
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to load cloud backup settings.");
        }
        return new CloudBackupSettings();
    }

    public CloudBackupSecrets LoadSecrets() => CloudBackupSecretStore.Load();

    public CloudBackupSecrets LoadSecretsStrict() => CloudBackupSecretStore.LoadStrict();

    public bool TryLoadSecrets(out CloudBackupSecrets secrets, out string? errorMessage) =>
        CloudBackupSecretStore.TryLoad(out secrets, out errorMessage);

    public void SaveSettings(CloudBackupSettings settings, CloudBackupSecrets? secrets = null)
    {
        if (!_backupLock.Wait(0)) throw new InvalidOperationException(Lang.CloudBackup_BusySave);
        try { SaveSettingsCore(settings, secrets); }
        finally { _backupLock.Release(); }
    }

    private static void SaveSettingsCore(CloudBackupSettings settings, CloudBackupSecrets? secrets = null)
    {
        settings.Normalize();
        if (secrets is not null)
        {
            settings.ArchiveEncryptionEnabled = !string.IsNullOrEmpty(secrets.ArchivePassword);
            CloudBackupSecretStore.Save(secrets);
        }
        string path = ConfigFilePath;
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }
        string tempPath = path + ".tmp";
        File.WriteAllText(tempPath, JsonSerializer.Serialize(settings, CloudBackupJsonContext.Default.CloudBackupSettings));
        File.Move(tempPath, path, overwrite: true);
    }

    public void ClearAllCredentialsAndConfig()
    {
        if (!_backupLock.Wait(0)) throw new InvalidOperationException(Lang.CloudBackup_Busy);
        try { ClearProfile(); }
        finally { _backupLock.Release(); }
    }

    private static void ClearProfile()
    {
        CloudBackupSecretStore.Delete();
        try
        {
            if (File.Exists(ConfigFilePath))
            {
                File.Delete(ConfigFilePath);
            }
        }
        catch { }
    }

    public bool IsConfigured(out CloudBackupSettings settings)
    {
        settings = LoadSettings();
        return settings.HasAnyEnabledProvider;
    }

    public async Task TestConnectionAsync(
        CloudBackupSettings settings,
        CloudBackupSecrets secrets,
        CloudBackupProviderType? targetProvider = null,
        CancellationToken cancellationToken = default)
    {
        var providerType = ResolveTargetProvider(settings, targetProvider);
        var provider = CreateProvider(providerType, settings, secrets);
        await provider.TestConnectionAsync(cancellationToken).ConfigureAwait(false);
    }

    public static TimeSpan? GetScheduleInterval(CloudBackupSchedule schedule) => schedule switch
    {
        CloudBackupSchedule.Daily => TimeSpan.FromDays(1),
        CloudBackupSchedule.EveryThreeDays => TimeSpan.FromDays(3),
        CloudBackupSchedule.Weekly => TimeSpan.FromDays(7),
        _ => null,
    };

    public static TimeSpan? GetScheduleInterval(CloudBackupSettings settings) => settings.AutoBackupSchedule switch
    {
        CloudBackupSchedule.Daily => TimeSpan.FromDays(1),
        CloudBackupSchedule.EveryThreeDays => TimeSpan.FromDays(3),
        CloudBackupSchedule.Weekly => TimeSpan.FromDays(7),
        CloudBackupSchedule.CustomDays => TimeSpan.FromDays(Math.Clamp(settings.CustomScheduleDays, 1, 365)),
        _ => null,
    };

    public static IReadOnlyList<CloudBackupProviderType> GetDueScheduledProviders(CloudBackupSettings settings, DateTimeOffset nowUtc)
    {
        var enabled = settings.GetEnabledProviders();
        if (enabled.Count == 0)
        {
            return Array.Empty<CloudBackupProviderType>();
        }
        TimeSpan? interval = GetScheduleInterval(settings);
        if (interval is null)
        {
            return Array.Empty<CloudBackupProviderType>();
        }
        var due = new List<CloudBackupProviderType>(enabled.Count);
        foreach (var providerType in enabled)
        {
            if (settings.GetProviderLastBackupTimeUtc(providerType) is not { } lastUtc
                || (nowUtc - lastUtc) >= interval.Value)
            {
                due.Add(providerType);
            }
        }
        return due;
    }

    public static bool IsScheduledBackupDue(CloudBackupSettings settings, DateTimeOffset nowUtc) =>
        GetDueScheduledProviders(settings, nowUtc).Count > 0;

    /// <summary>
    /// Schedules a silent background check shortly after Starward starts, followed by a lightweight
    /// periodic check every 6 hours so long-running / tray-resident instances still run scheduled backups.
    /// Failures are logged only and never surface UI dialogs.
    /// </summary>
    public void ScheduleStartupAutoBackupCheck(TimeSpan? delay = null)
    {
        if (Interlocked.Exchange(ref _startupCheckScheduled, 1) != 0)
        {
            return;
        }
        TimeSpan effectiveDelay = delay ?? TimeSpan.FromSeconds(10);
        CancellationToken ct = _disposeCts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                if (effectiveDelay > TimeSpan.Zero)
                {
                    await Task.Delay(effectiveDelay, ct).ConfigureAwait(false);
                }
                await RunScheduledBackupIfDueAsync(ct).ConfigureAwait(false);

                using var timer = new PeriodicTimer(TimeSpan.FromHours(6));
                while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
                {
                    await RunScheduledBackupIfDueAsync(ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Scheduled startup cloud backup check failed.");
            }
        });
    }

    public async Task<bool> RunScheduledBackupIfDueAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var settings = LoadSettings();
            if (!IsScheduledBackupDue(settings, DateTimeOffset.UtcNow))
            {
                return false;
            }
            if (string.IsNullOrWhiteSpace(AppConfig.UserDataFolder)
                || !Directory.Exists(AppConfig.UserDataFolder)
                || !File.Exists(Path.Combine(AppConfig.UserDataFolder, "StarwardDatabase.db")))
            {
                _logger.LogInformation("Skipped scheduled cloud backup because StarwardDatabase.db is not ready.");
                return false;
            }
            if (!await _backupLock.WaitAsync(0, cancellationToken).ConfigureAwait(false))
            {
                _logger.LogInformation("Skipped scheduled cloud backup because another cloud backup is already running.");
                return false;
            }
            try
            {
                settings = LoadSettings();
                var dueProviders = GetDueScheduledProviders(settings, DateTimeOffset.UtcNow);
                if (dueProviders.Count == 0)
                {
                    return false;
                }
                _logger.LogInformation(
                    "Starting scheduled cloud backup (schedule: {Schedule}, customDays: {CustomDays}, dueProviders: {Providers}, last backup UTC: {LastBackupTimeUtc}).",
                    settings.AutoBackupSchedule,
                    settings.CustomScheduleDays,
                    string.Join(",", dueProviders),
                    settings.LastBackupTimeUtc);
                string fileName = await BackupNowCoreAsync(cancellationToken, dueProviders).ConfigureAwait(false);
                _logger.LogInformation("Scheduled cloud backup completed: {FileName}.", fileName);
                return true;
            }
            finally
            {
                _backupLock.Release();
            }
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Scheduled cloud backup failed.");
            return false;
        }
    }

    public async Task<string> BackupNowAsync(CancellationToken cancellationToken = default)
    {
        await _backupLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await BackupNowCoreAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _backupLock.Release();
        }
    }

    private async Task<string> BackupNowCoreAsync(
        CancellationToken cancellationToken,
        IReadOnlyList<CloudBackupProviderType>? targetProvidersOverride = null)
    {
        var settings = LoadSettings();
        var enabledProviders = targetProvidersOverride ?? settings.GetEnabledProviders();
        if (enabledProviders.Count == 0)
        {
            throw new InvalidOperationException(Lang.CloudBackup_SelectDestination);
        }
        var secrets = LoadSecretsStrict();
        EnsureArchiveEncryptionSatisfied(settings, secrets);

        DateTime now = DateTime.Now;
        string fileName = $"StarwardDatabase_{now:yyyyMMdd_HHmmss}.7z";
        string tempDir = Path.Combine(Path.GetTempPath(), "Starward", "CloudBackup", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            string dbPath = Path.Combine(tempDir, Path.ChangeExtension(fileName, ".db"));
            string archivePath = Path.Combine(tempDir, fileName);

            await Task.Run(() =>
            {
                DatabaseService.BackupDatabase(dbPath);
                CompressDatabaseFile(dbPath, archivePath, secrets.ArchivePassword);
            }, cancellationToken).ConfigureAwait(false);

            await UploadArchiveToEnabledProvidersAsync(
                archivePath,
                fileName,
                settings,
                secrets,
                enabledProviders,
                cancellationToken).ConfigureAwait(false);
            return fileName;
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    /// <summary>
    /// Called after a local backup completes when AutoBackupOnLocalBackup is enabled.
    /// If an archive encryption password is configured, creates an encrypted archive for cloud upload.
    /// </summary>
    public async Task<string?> AutoSyncAfterLocalBackupAsync(string localArchivePath, CancellationToken cancellationToken = default)
    {
        await _backupLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var settings = LoadSettings();
            var enabledProviders = settings.GetEnabledProviders();
            if (enabledProviders.Count == 0 || !settings.AutoBackupOnLocalBackup)
            {
                return null;
            }
            var secrets = LoadSecretsStrict();
            EnsureArchiveEncryptionSatisfied(settings, secrets);
            if (settings.ArchiveEncryptionEnabled || !string.IsNullOrEmpty(secrets.ArchivePassword))
            {
                return await BackupNowCoreAsync(cancellationToken).ConfigureAwait(false);
            }

            string fileName = Path.GetFileName(localArchivePath);
            await UploadArchiveToEnabledProvidersAsync(
                localArchivePath,
                fileName,
                settings,
                secrets,
                enabledProviders,
                cancellationToken).ConfigureAwait(false);
            return fileName;
        }
        finally
        {
            _backupLock.Release();
        }
    }

    private async Task UploadArchiveToEnabledProvidersAsync(
        string archivePath,
        string fileName,
        CloudBackupSettings settings,
        CloudBackupSecrets secrets,
        IReadOnlyList<CloudBackupProviderType> enabledProviders,
        CancellationToken cancellationToken)
    {
        List<ScreenshotSyncSource>? screenshotSources = settings.SyncScreenshots
            ? await ResolveScreenshotSourcesAsync(settings, cancellationToken).ConfigureAwait(false)
            : null;

        int succeededCount = 0;
        int maxUploadedScreenshots = 0;
        bool anyScreenshotSynced = false;
        var failures = new List<string>();

        foreach (var providerType in enabledProviders)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string providerName = GetProviderDisplayName(providerType);
            try
            {
                var provider = CreateProvider(providerType, settings, secrets);
                await provider.UploadAsync(archivePath, fileName, cancellationToken).ConfigureAwait(false);
                await PruneOldBackupsAsync(provider, settings.RetentionCount, cancellationToken).ConfigureAwait(false);
                bool channelComplete = true;
                if (screenshotSources is not null)
                {
                    var syncResult = await TrySyncScreenshotsAsync(provider, providerType, settings, screenshotSources, cancellationToken).ConfigureAwait(false);
                    if (syncResult is null || syncResult.FailedCount > 0)
                    {
                        channelComplete = false;
                        failures.Add(string.Format(Lang.CloudBackup_ScreenshotsIncomplete, providerName));
                    }
                    else
                    {
                        anyScreenshotSynced = true;
                        maxUploadedScreenshots = Math.Max(maxUploadedScreenshots, syncResult.UploadedCount);
                    }
                }
                if (channelComplete)
                {
                    settings.SetProviderLastBackupTimeUtc(providerType, DateTimeOffset.UtcNow);
                    succeededCount++;
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Cloud backup failed for channel {Provider}.", providerType);
                failures.Add(string.Format(Lang.CloudBackup_TestFailedDetail, providerName, ex.Message));
            }
        }

        if (succeededCount > 0)
        {
            if (failures.Count == 0)
            {
                settings.LastBackupTimeUtc = DateTimeOffset.UtcNow;
            }
            settings.LastBackupFileName = fileName;
            if (anyScreenshotSynced)
            {
                settings.LastScreenshotSyncTimeUtc = DateTimeOffset.UtcNow;
                settings.LastScreenshotUploadedCount = maxUploadedScreenshots;
            }
            SaveSettingsCore(settings);
        }

        if (failures.Count > 0)
        {
            string prefix = succeededCount > 0 ? Lang.CloudBackup_PartialFailure : Lang.CloudBackup_AllFailed;
            throw new InvalidOperationException(prefix + string.Join(Environment.NewLine, failures));
        }
    }

    public static string? ResolveScreenshotRootFolder()
    {
        if (!string.IsNullOrWhiteSpace(AppConfig.ScreenshotFolder) && Directory.Exists(AppConfig.ScreenshotFolder))
        {
            return Path.GetFullPath(AppConfig.ScreenshotFolder);
        }
        if (!string.IsNullOrWhiteSpace(AppConfig.UserDataFolder))
        {
            string defaultDir = Path.Combine(AppConfig.UserDataFolder, "Screenshots");
            if (Directory.Exists(defaultDir))
            {
                return Path.GetFullPath(defaultDir);
            }
        }
        return null;
    }

    private async Task<List<ScreenshotSyncSource>> ResolveScreenshotSourcesAsync(
        CloudBackupSettings settings,
        CancellationToken cancellationToken)
    {
        var sources = new List<ScreenshotSyncSource>();
        var seenFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddSource(string? folder, string remotePrefix)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            {
                return;
            }
            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
            if (seenFolders.Add(full))
            {
                sources.Add(new ScreenshotSyncSource(full, remotePrefix));
            }
        }

        // 1. Default Starward screenshot / backup folder (files already grouped by game subfolder)
        if (settings.SyncDefaultScreenshots)
        {
            AddSource(ResolveScreenshotRootFolder(), string.Empty);
        }

        // 2. Per-game in-game screenshot folders + external gallery folders
        var gameFolderNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (settings.SyncGameScreenshots || settings.SyncExternalScreenshots)
        {
            try
            {
                var gameLauncherService = AppConfig.GetService<GameLauncherService>();
                var hoYoPlayService = AppConfig.GetService<HoYoPlayService>();
                var entries = GameEntryService.GetAllEntries();
                foreach (var entry in entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (string.IsNullOrWhiteSpace(entry.GameId) || string.IsNullOrWhiteSpace(entry.GameBiz))
                    {
                        continue;
                    }
                    var gameId = new GameId(entry.GameId, entry.GameBiz);
                    string? folderName = null;
                    string? relativePath = gameId.GameBiz.Game switch
                    {
                        GameBiz.hk4e => "ScreenShot",
                        GameBiz.hkrpg => @"StarRail_Data\ScreenShots",
                        GameBiz.bh3 => "ScreenShot",
                        GameBiz.nap => "ScreenShot",
                        _ => null,
                    };

                    try
                    {
                        string? exeName = await gameLauncherService.GetGameExeNameAsync(gameId, cancellationToken).ConfigureAwait(false);
                        if (!string.IsNullOrWhiteSpace(exeName))
                        {
                            folderName = Path.GetFileNameWithoutExtension(exeName);
                        }
                    }
                    catch { }

                    if (string.IsNullOrWhiteSpace(folderName) || (settings.SyncGameScreenshots && string.IsNullOrWhiteSpace(relativePath)))
                    {
                        try
                        {
                            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                            timeoutCts.CancelAfter(TimeSpan.FromSeconds(4));
                            var config = await hoYoPlayService.GetGameConfigAsync(gameId, timeoutCts.Token).ConfigureAwait(false);
                            if (config is not null)
                            {
                                folderName ??= Path.GetFileNameWithoutExtension(config.ExeFileName);
                                relativePath ??= config.GameScreenshotDir;
                            }
                        }
                        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                        {
                            throw;
                        }
                        catch { }
                    }

                    string safeFolderName = SanitizeRemoteSegment(folderName)
                        ?? SanitizeRemoteSegment(entry.GameBiz)
                        ?? SanitizeRemoteSegment(entry.GameId)
                        ?? "Game";
                    gameFolderNames[gameId.ToString()] = safeFolderName;
                    gameFolderNames[entry.GameId] = safeFolderName;

                    if (settings.SyncGameScreenshots)
                    {
                        string? installPath = GameLauncherService.GetGameInstallPath(gameId);
                        if (!string.IsNullOrWhiteSpace(installPath) && !string.IsNullOrWhiteSpace(relativePath))
                        {
                            AddSource(Path.Combine(installPath, relativePath), safeFolderName);
                        }
                    }

                    if (settings.SyncExternalScreenshots)
                    {
                        string? externalFolders = AppConfig.GetExternalScreenshotFolder(gameId);
                        if (!string.IsNullOrWhiteSpace(externalFolders))
                        {
                            foreach (string raw in externalFolders.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                            {
                                AddSource(raw, safeFolderName);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to resolve per-game screenshot folders for cloud backup.");
            }
        }

        // 3. Any remaining ExternalScreenshotFolder entries stored in Setting table
        if (settings.SyncExternalScreenshots)
        {
            try
            {
                using var dapper = DatabaseService.CreateConnection();
                var rows = dapper.Query<(string? GameId, string? Value)>(
                    "SELECT GameId, Value FROM Setting WHERE Key = 'ExternalScreenshotFolder' AND Value IS NOT NULL AND Value != '';");
                foreach (var (gameIdKey, value) in rows)
                {
                    if (string.IsNullOrWhiteSpace(value))
                    {
                        continue;
                    }
                    foreach (string raw in value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        if (!Directory.Exists(raw))
                        {
                            continue;
                        }
                        string prefix = (!string.IsNullOrWhiteSpace(gameIdKey) && gameFolderNames.TryGetValue(gameIdKey, out string? mapped))
                            ? mapped
                            : (SanitizeRemoteSegment(Path.GetFileName(Path.TrimEndingDirectorySeparator(raw)))
                                ?? SanitizeRemoteSegment(gameIdKey)
                                ?? "External");
                        AddSource(raw, prefix);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to query ExternalScreenshotFolder settings for cloud backup.");
            }
        }

        return sources;
    }

    private static string? SanitizeRemoteSegment(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        string trimmed = value.Trim();
        if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^4];
        }
        var sb = new StringBuilder(trimmed.Length);
        foreach (char c in trimmed)
        {
            if (c is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|')
            {
                sb.Append('_');
            }
            else
            {
                sb.Append(c);
            }
        }
        string sanitized = sb.ToString().Trim(' ', '.');
        return string.IsNullOrEmpty(sanitized) ? null : sanitized;
    }

    private async Task<ScreenshotSyncResult?> TrySyncScreenshotsAsync(
        ICloudBackupProvider provider,
        CloudBackupProviderType providerType,
        CloudBackupSettings settings,
        IReadOnlyList<ScreenshotSyncSource> sources,
        CancellationToken cancellationToken)
    {
        if (!settings.SyncScreenshots)
        {
            return null;
        }

        if (sources.Count == 0)
        {
            return new ScreenshotSyncResult(0, 0, 0);
        }

        try
        {
            var remoteFiles = await provider.ListRelativeFilesAsync("Screenshots", cancellationToken).ConfigureAwait(false);
            var seenRemoteRelPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int uploaded = 0;
            int skipped = 0;
            int failed = 0;

            foreach (var source in sources)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (providerType == CloudBackupProviderType.LocalFolder
                    && !string.IsNullOrWhiteSpace(settings.LocalFolderPath)
                    && PathsOverlap(source.LocalRoot, settings.LocalFolderPath))
                {
                    _logger.LogWarning("Skipped screenshot sync source {Source} because local backup folder overlaps with it.", source.LocalRoot);
                    continue;
                }

                string[] files;
                try
                {
                    files = Directory.GetFiles(source.LocalRoot, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false, AttributesToSkip = FileAttributes.ReparsePoint });
                }
                catch (Exception ex)
                {
                    failed++;
                    _logger.LogWarning(ex, "Failed to enumerate screenshot folder {Source}.", source.LocalRoot);
                    continue;
                }

                foreach (string file in files)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!ScreenshotExtensions.Contains(Path.GetExtension(file)))
                    {
                        continue;
                    }
                    var info = new FileInfo(file);
                    if (!info.Exists || info.Length == 0)
                    {
                        continue;
                    }
                    string localRelPath = Path.GetRelativePath(source.LocalRoot, file).Replace('\\', '/');
                    string relPath = string.IsNullOrEmpty(source.RemotePrefix)
                        ? localRelPath
                        : $"{source.RemotePrefix}/{localRelPath}";
                    if (!seenRemoteRelPaths.Add(relPath))
                    {
                        skipped++;
                        continue;
                    }
                    if (remoteFiles.TryGetValue(relPath, out var remoteFile)
                        && await ShouldSkipScreenshotUploadAsync(file, info, remoteFile, cancellationToken).ConfigureAwait(false))
                    {
                        skipped++;
                        continue;
                    }
                    try
                    {
                        await provider.UploadRelativeFileAsync(file, "Screenshots", relPath, cancellationToken).ConfigureAwait(false);
                        uploaded++;
                    }
                    catch (Exception ex)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        failed++;
                        _logger.LogWarning(ex, "Failed to incrementally sync screenshot {RelativePath}.", relPath);
                    }
                }
            }

            return new ScreenshotSyncResult(uploaded, skipped, failed);
        }
        catch (Exception ex)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _logger.LogWarning(ex, "Failed to run incremental screenshot cloud sync for {Provider}.", providerType);
            return null;
        }
    }

    private static async Task<bool> ShouldSkipScreenshotUploadAsync(
        string localFilePath,
        FileInfo localInfo,
        CloudRemoteFileInfo remoteFile,
        CancellationToken cancellationToken)
    {
        if (remoteFile.Size != localInfo.Length)
        {
            return false;
        }

        var localMtimeUtc = new DateTimeOffset(localInfo.LastWriteTimeUtc, TimeSpan.Zero);
        if (remoteFile.LastModifiedUtc is { } remoteMtimeUtc)
        {
            if (localMtimeUtc <= remoteMtimeUtc.AddSeconds(2))
            {
                return true;
            }
            if (!string.IsNullOrEmpty(remoteFile.ContentMd5Hex))
            {
                string localMd5Hex = await ComputeFileMd5HexAsync(localFilePath, cancellationToken).ConfigureAwait(false);
                return string.Equals(localMd5Hex, remoteFile.ContentMd5Hex, StringComparison.OrdinalIgnoreCase);
            }
            return false;
        }

        if (!string.IsNullOrEmpty(remoteFile.ContentMd5Hex))
        {
            string localMd5Hex = await ComputeFileMd5HexAsync(localFilePath, cancellationToken).ConfigureAwait(false);
            return string.Equals(localMd5Hex, remoteFile.ContentMd5Hex, StringComparison.OrdinalIgnoreCase);
        }

        return true;
    }

    private static async Task<string> ComputeFileMd5HexAsync(string filePath, CancellationToken cancellationToken)
    {
        await using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 128 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        byte[] hash = await MD5.HashDataAsync(fs, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexStringLower(hash);
    }

    private static bool PathsOverlap(string pathA, string pathB)
    {
        string a = Path.TrimEndingDirectorySeparator(Path.GetFullPath(pathA)) + Path.DirectorySeparatorChar;
        string b = Path.TrimEndingDirectorySeparator(Path.GetFullPath(pathB)) + Path.DirectorySeparatorChar;
        return a.StartsWith(b, StringComparison.OrdinalIgnoreCase)
            || b.StartsWith(a, StringComparison.OrdinalIgnoreCase);
    }

    public async Task<IReadOnlyList<CloudBackupItem>> ListRemoteBackupsAsync(
        CloudBackupSettings? overrideSettings = null,
        CloudBackupSecrets? overrideSecrets = null,
        CloudBackupProviderType? targetProvider = null,
        CancellationToken cancellationToken = default)
    {
        var settings = overrideSettings ?? LoadSettings();
        var secrets = overrideSecrets ?? LoadSecrets();
        var provider = CreateProvider(ResolveTargetProvider(settings, targetProvider), settings, secrets);
        return await provider.ListBackupsAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<string> DownloadToLocalBackupFolderAsync(
        string remoteFileName,
        CloudBackupSettings? overrideSettings = null,
        CloudBackupSecrets? overrideSecrets = null,
        CloudBackupProviderType? targetProvider = null,
        CancellationToken cancellationToken = default)
    {
        var settings = overrideSettings ?? LoadSettings();
        var secrets = overrideSecrets ?? LoadSecrets();
        var provider = CreateProvider(ResolveTargetProvider(settings, targetProvider), settings, secrets);

        if (string.IsNullOrWhiteSpace(AppConfig.UserDataFolder))
        {
            throw new InvalidOperationException(Lang.CloudBackup_DownloadNoFolder);
        }
        string localDir = Path.Combine(AppConfig.UserDataFolder, "DatabaseBackup");
        Directory.CreateDirectory(localDir);
        string safeName = Path.GetFileName(remoteFileName);
        string destPath = Path.Combine(localDir, safeName);
        string temp = Path.Combine(localDir, Guid.NewGuid().ToString("N") + ".download");
        try
        {
            await provider.DownloadAsync(safeName, temp, cancellationToken).ConfigureAwait(false);
            if (File.Exists(destPath))
                destPath = Path.Combine(localDir, $"{Path.GetFileNameWithoutExtension(safeName)}_{Guid.NewGuid():N}.7z");
            File.Move(temp, destPath);
        }
        finally { File.Delete(temp); }
        return destPath;
    }

    public async Task DeleteRemoteBackupAsync(
        string remoteFileName,
        CloudBackupSettings? overrideSettings = null,
        CloudBackupSecrets? overrideSecrets = null,
        CloudBackupProviderType? targetProvider = null,
        CancellationToken cancellationToken = default)
    {
        var settings = overrideSettings ?? LoadSettings();
        var secrets = overrideSecrets ?? LoadSecrets();
        var provider = CreateProvider(ResolveTargetProvider(settings, targetProvider), settings, secrets);
        await provider.DeleteAsync(remoteFileName, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Safely restores a remote backup archive:
    /// 1. Downloads and extracts .7z (supporting AES-256 encrypted archives) into a temp directory.
    /// 2. Validates the extracted SQLite file magic header ("SQLite format 3\0").
    /// 3. Creates a safety backup of the current live StarwardDatabase.db before touching it.
    /// 4. Uses SQLite online backup to restore through the destination connection, including WAL mode.
    /// </summary>
    public async Task RestoreFromRemoteAsync(
        string remoteFileName,
        string? archivePasswordOverride = null,
        CloudBackupSettings? overrideSettings = null,
        CloudBackupSecrets? overrideSecrets = null,
        CloudBackupProviderType? targetProvider = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(AppConfig.UserDataFolder) || !Directory.Exists(AppConfig.UserDataFolder))
        {
            throw new InvalidOperationException(Lang.CloudBackup_RestoreNoFolder);
        }

        await _backupLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var settings = overrideSettings ?? LoadSettings();
            var secrets = overrideSecrets ?? (string.IsNullOrEmpty(archivePasswordOverride) ? LoadSecretsStrict() : LoadSecrets());
            var provider = CreateProvider(ResolveTargetProvider(settings, targetProvider), settings, secrets);
            string effectivePassword = !string.IsNullOrEmpty(archivePasswordOverride) ? archivePasswordOverride : secrets.ArchivePassword;

            string tempDir = Path.Combine(Path.GetTempPath(), "Starward", "CloudRestore", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            try
            {
                string safeRemoteName = Path.GetFileName(remoteFileName);
                if (string.IsNullOrWhiteSpace(safeRemoteName) || !string.Equals(safeRemoteName, remoteFileName, StringComparison.Ordinal))
                {
                    throw new InvalidDataException(string.Format(Lang.CloudBackup_InvalidRemoteName, remoteFileName));
                }
                string archivePath = Path.Combine(tempDir, safeRemoteName);
                await provider.DownloadAsync(safeRemoteName, archivePath, cancellationToken).ConfigureAwait(false);

                string extractDir = Path.Combine(tempDir, "extracted");
                Directory.CreateDirectory(extractDir);

                string extractedDb = await Task.Run(
                    () => ExtractDatabaseSafely(archivePath, extractDir, effectivePassword),
                    cancellationToken).ConfigureAwait(false);

                if (!IsValidSqliteFile(extractedDb))
                {
                    throw new InvalidDataException(Lang.CloudBackup_InvalidDatabase);
                }

                // Safety backup of current database before overwriting
                string liveDbPath = Path.Combine(AppConfig.UserDataFolder, "StarwardDatabase.db");
                if (File.Exists(liveDbPath))
                {
                    string safetyDir = Path.Combine(AppConfig.UserDataFolder, "DatabaseBackup");
                    Directory.CreateDirectory(safetyDir);
                    string safetyBase = Path.Combine(safetyDir, $"StarwardDatabase_BeforeRestore_{DateTime.Now:yyyyMMdd_HHmmss}");
                    await Task.Run(() =>
                    {
                        string safetyDb = safetyBase + ".db";
                        try
                        {
                            DatabaseService.BackupDatabase(safetyDb);
                            CompressDatabaseFile(safetyDb, safetyBase + ".7z", effectivePassword);
                        }
                        finally
                        {
                            try { if (File.Exists(safetyDb)) File.Delete(safetyDb); } catch { }
                        }
                    }, cancellationToken).ConfigureAwait(false);
                }

                cancellationToken.ThrowIfCancellationRequested();
                await Task.Run(() =>
                {
                    using var source = new SqliteConnection(new SqliteConnectionStringBuilder
                    {
                        DataSource = extractedDb, Mode = SqliteOpenMode.ReadOnly, Pooling = false,
                    }.ToString());
                    source.Open();
                    using var destination = DatabaseService.CreateConnection();
                    if (!string.Equals(Path.GetFullPath(destination.DataSource), Path.GetFullPath(liveDbPath), StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException(Lang.CloudBackup_FolderChanged);
                    if (source.ExecuteScalar<int>("PRAGMA user_version") > destination.ExecuteScalar<int>("PRAGMA user_version"))
                        throw new InvalidDataException(Lang.CloudBackup_NewerSchema);
                    // SQLite handles the destination transaction and rolls it back on failure.
                    source.BackupDatabase(destination);
                    try { destination.Execute("PRAGMA wal_checkpoint(TRUNCATE);"); } catch { }
                }, cancellationToken).ConfigureAwait(false);
                SqliteConnection.ClearAllPools();
            }
            finally
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }
        finally
        {
            _backupLock.Release();
        }
    }

    private static void EnsureArchiveEncryptionSatisfied(CloudBackupSettings settings, CloudBackupSecrets secrets)
    {
        if (settings.ArchiveEncryptionEnabled && string.IsNullOrEmpty(secrets.ArchivePassword))
        {
            throw new InvalidOperationException(Lang.CloudBackup_MissingPassword);
        }
    }

    private static string ExtractDatabaseSafely(string archivePath, string extractDir, string? password)
    {
        string rootWithSep = Path.TrimEndingDirectorySeparator(Path.GetFullPath(extractDir)) + Path.DirectorySeparatorChar;
        using var extractor = string.IsNullOrEmpty(password)
            ? new SharpSevenZipExtractor(archivePath)
            : new SharpSevenZipExtractor(archivePath, password);

        var entries = extractor.ArchiveFileData;
        if (entries.Count == 0 || entries.Count > MaxRestoreArchiveEntries)
        {
            throw new InvalidDataException(string.Format(Lang.CloudBackup_EntryCount, entries.Count));
        }

        ulong totalDeclaredBytes = 0;
        ArchiveFileInfo? dbEntry = null;
        foreach (var entry in entries)
        {
            string rawName = entry.FileName ?? string.Empty;
            if (string.IsNullOrWhiteSpace(rawName))
            {
                continue;
            }
            if (Path.IsPathRooted(rawName) || rawName.Contains(':'))
            {
                throw new InvalidDataException(string.Format(Lang.CloudBackup_AbsolutePath, rawName));
            }
            string[] segments = rawName.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Any(s => s is "." or ".."))
            {
                throw new InvalidDataException(string.Format(Lang.CloudBackup_Traversal, rawName));
            }
            string resolved = Path.GetFullPath(Path.Combine(new[] { extractDir }.Concat(segments).ToArray()));
            if (!resolved.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(string.Format(Lang.CloudBackup_OutsideArchive, rawName));
            }
            totalDeclaredBytes += entry.Size;
            if (totalDeclaredBytes > (ulong)MaxRestoreDatabaseBytes)
            {
                throw new InvalidDataException(Lang.CloudBackup_TooLarge);
            }
            if (!entry.IsDirectory && rawName.EndsWith(".db", StringComparison.OrdinalIgnoreCase))
            {
                if (dbEntry is not null) throw new InvalidDataException(Lang.CloudBackup_MultipleDatabases);
                dbEntry = entry;
            }
        }

        if (dbEntry is not { } targetEntry)
        {
            throw new InvalidDataException(Lang.CloudBackup_NoDatabase);
        }

        string destDbPath = Path.Combine(extractDir, "restored.db");
        using (var fs = new FileStream(destDbPath, FileMode.Create, FileAccess.Write, FileShare.None, 128 * 1024))
        using (var bounded = new BoundedWriteStream(fs, MaxRestoreDatabaseBytes))
        {
            extractor.ExtractFile(targetEntry.Index, bounded);
        }
        return destDbPath;
    }

    private static CloudBackupProviderType ResolveTargetProvider(CloudBackupSettings settings, CloudBackupProviderType? targetProvider)
    {
        if (targetProvider is { } explicitProvider && explicitProvider != CloudBackupProviderType.None)
        {
            return explicitProvider;
        }
        var enabled = settings.GetEnabledProviders();
        return enabled.Count > 0 ? enabled[0] : CloudBackupProviderType.None;
    }

    private ICloudBackupProvider CreateProvider(
        CloudBackupProviderType providerType,
        CloudBackupSettings settings,
        CloudBackupSecrets secrets)
    {
        if (providerType == CloudBackupProviderType.LocalFolder && !string.IsNullOrWhiteSpace(AppConfig.UserDataFolder)
            && !string.IsNullOrWhiteSpace(settings.LocalFolderPath)
            && PathsOverlap(settings.LocalFolderPath.Trim(), Path.Combine(AppConfig.UserDataFolder, "DatabaseBackup")))
            throw new InvalidOperationException(Lang.CloudBackup_Overlap);
        return providerType switch
        {
            CloudBackupProviderType.WebDav => new WebDavBackupProvider(
                _httpClient,
                settings.WebDavEndpoint,
                settings.WebDavUsername,
                secrets.WebDavPassword,
                settings.WebDavRemotePath,
                settings.WebDavAllowInsecureHttp),
            CloudBackupProviderType.S3 => new S3BackupProvider(
                _httpClient,
                settings.S3Endpoint,
                settings.S3Region,
                settings.S3Bucket,
                settings.S3Prefix,
                settings.S3AccessKeyId,
                secrets.S3SecretAccessKey,
                settings.S3ForcePathStyle,
                settings.S3AllowInsecureHttp),
            CloudBackupProviderType.LocalFolder => new LocalFolderBackupProvider(settings.LocalFolderPath),
            _ => throw new InvalidOperationException(Lang.CloudBackup_SelectDestination),
        };
    }

    private static void CompressDatabaseFile(string dbPath, string archivePath, string? archivePassword)
    {
        var compressor = new SharpSevenZipCompressor();
        if (!string.IsNullOrEmpty(archivePassword))
        {
            compressor.EncryptHeaders = true;
            compressor.CompressFilesEncrypted(archivePath, archivePassword, dbPath);
        }
        else
        {
            compressor.CompressFiles(archivePath, dbPath);
        }
    }

    private async Task PruneOldBackupsAsync(ICloudBackupProvider provider, int retentionCount, CancellationToken cancellationToken)
    {
        if (retentionCount <= 0)
        {
            return;
        }
        try
        {
            var items = await provider.ListBackupsAsync(cancellationToken).ConfigureAwait(false);
            var owned = items
                .Select(item => (Item: item, Parsed: DateTime.TryParseExact(item.FileName,
                    "'StarwardDatabase_'yyyyMMdd_HHmmss'.7z'", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out DateTime ts), Timestamp: ts))
                .Where(x => x.Parsed)
                .OrderByDescending(x => x.Timestamp)
                .ThenByDescending(x => x.Item.FileName, StringComparer.OrdinalIgnoreCase)
                .Select(x => x.Item);
            foreach (var old in owned.Skip(retentionCount))
            {
                try
                {
                    await provider.DeleteAsync(old.FileName, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to prune old cloud backup {FileName}.", old.FileName);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to list cloud backups for retention pruning.");
        }
    }

    private static bool IsValidSqliteFile(string path)
    {
        try
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (fs.Length < SqliteMagicHeader.Length)
                {
                    return false;
                }
                byte[] header = new byte[SqliteMagicHeader.Length];
                int read = fs.Read(header, 0, header.Length);
                if (read != SqliteMagicHeader.Length || !header.AsSpan().SequenceEqual(SqliteMagicHeader))
                {
                    return false;
                }
            }

            var csb = new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
            };
            using var con = new SqliteConnection(csb.ToString());
            con.Open();
            var checkResults = con.Query<string>("PRAGMA quick_check;").ToList();
            if (checkResults.Count == 0 || !checkResults.All(r => string.Equals(r, "ok", StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }
            if (con.ExecuteScalar<int>("PRAGMA user_version") <= 0) return false;
            if (con.ExecuteScalar<int>("SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name IN ('KVT','GameAccount')") != 2)
                return false;
            con.Execute("SELECT Key, Value, Time FROM KVT LIMIT 0");
            con.Execute("SELECT SHA256, GameBiz, Uid, Name, Value, Time FROM GameAccount LIMIT 0");
            return true;
        }
        catch
        {
            return false;
        }
    }

    private sealed class BoundedWriteStream(Stream inner, long maxBytes) : Stream
    {
        private long _written;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => _written;
        public override long Position { get => _written; set => throw new NotSupportedException(); }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (_written + count > maxBytes)
            {
                throw new InvalidDataException(Lang.CloudBackup_TooLarge);
            }
            inner.Write(buffer, offset, count);
            _written += count;
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (_written + buffer.Length > maxBytes)
            {
                throw new InvalidDataException(Lang.CloudBackup_TooLarge);
            }
            inner.Write(buffer);
            _written += buffer.Length;
        }
    }
}

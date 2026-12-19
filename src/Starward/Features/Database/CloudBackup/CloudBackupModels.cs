using System;
using System.Collections.Generic;

namespace Starward.Features.Database.CloudBackup;

public enum CloudBackupProviderType
{
    None = 0,
    WebDav = 1,
    S3 = 2,
    LocalFolder = 3,
}

public enum CloudBackupSchedule
{
    Off = 0,
    Daily = 1,
    EveryThreeDays = 2,
    Weekly = 3,
    CustomDays = 4,
}

/// <summary>
/// Non-sensitive cloud backup configuration stored locally (separate from StarwardDatabase.db
/// so backup archives never carry endpoint metadata or secrets).
/// </summary>
public sealed class CloudBackupSettings
{
    /// <summary>
    /// Legacy single-provider field kept for backward compatibility.
    /// Automatically synced with EnableWebDav / EnableS3 / EnableLocalFolder via Normalize().
    /// </summary>
    public CloudBackupProviderType Provider { get; set; } = CloudBackupProviderType.None;

    // Multi-channel toggles (users can freely enable one or multiple destinations simultaneously)
    public bool EnableWebDav { get; set; }
    public bool EnableS3 { get; set; }
    public bool EnableLocalFolder { get; set; }

    public bool AutoBackupOnLocalBackup { get; set; }

    /// <summary>
    /// Periodic automatic cloud backup schedule checked silently in the background shortly after startup.
    /// Disabled by default.
    /// </summary>
    public CloudBackupSchedule AutoBackupSchedule { get; set; } = CloudBackupSchedule.Off;

    /// <summary>
    /// Custom periodic interval in days (1-365) when AutoBackupSchedule is CustomDays.
    /// </summary>
    public int CustomScheduleDays { get; set; } = 7;

    /// <summary>
    /// When enabled, incrementally syncs selected screenshot sources into an independent
    /// remote "Screenshots" subfolder (uploads only new/modified image files, never deletes remote screenshots).
    /// Disabled by default.
    /// </summary>
    public bool SyncScreenshots { get; set; }

    public bool SyncDefaultScreenshots { get; set; } = true;
    public bool SyncGameScreenshots { get; set; } = true;
    public bool SyncExternalScreenshots { get; set; } = true;

    public int RetentionCount { get; set; } = 10;

    /// <summary>
    /// Non-sensitive flag indicating that archive encryption is expected.
    /// Prevents silent fail-open plaintext uploads if the DPAPI secret store fails to decrypt.
    /// </summary>
    public bool ArchiveEncryptionEnabled { get; set; }

    /// <summary>
    /// Legacy global flag kept for backward compatibility and migrated to per-channel flags in Normalize().
    /// </summary>
    public bool AllowInsecureHttp { get; set; }

    // WebDAV
    public string WebDavEndpoint { get; set; } = string.Empty;
    public string WebDavUsername { get; set; } = string.Empty;
    public string WebDavRemotePath { get; set; } = "StarwardBackup";
    public bool WebDavAllowInsecureHttp { get; set; }

    // S3-compatible object storage
    public string S3Endpoint { get; set; } = string.Empty;
    public string S3Region { get; set; } = "auto";
    public string S3Bucket { get; set; } = string.Empty;
    public string S3Prefix { get; set; } = "StarwardBackup";
    public string S3AccessKeyId { get; set; } = string.Empty;
    public bool S3ForcePathStyle { get; set; } = true;
    public bool S3AllowInsecureHttp { get; set; }

    // Local / synced folder (OneDrive, Dropbox, NAS SMB, etc.)
    public string LocalFolderPath { get; set; } = string.Empty;

    // Status
    public DateTimeOffset? LastBackupTimeUtc { get; set; }
    public Dictionary<string, DateTimeOffset>? LastBackupTimeUtcByProvider { get; set; }
    public string? LastBackupFileName { get; set; }
    public DateTimeOffset? LastScreenshotSyncTimeUtc { get; set; }
    public int LastScreenshotUploadedCount { get; set; }

    public bool HasAnyEnabledProvider => GetEnabledProviders().Count > 0;

    public IReadOnlyList<CloudBackupProviderType> GetEnabledProviders()
    {
        var list = new List<CloudBackupProviderType>(3);
        if (EnableLocalFolder) list.Add(CloudBackupProviderType.LocalFolder);
        if (EnableWebDav) list.Add(CloudBackupProviderType.WebDav);
        if (EnableS3) list.Add(CloudBackupProviderType.S3);
        if (list.Count == 0 && Provider != CloudBackupProviderType.None)
        {
            list.Add(Provider);
        }
        return list;
    }

    public DateTimeOffset? GetProviderLastBackupTimeUtc(CloudBackupProviderType providerType)
    {
        if (LastBackupTimeUtcByProvider is not null)
        {
            return LastBackupTimeUtcByProvider.TryGetValue(providerType.ToString(), out DateTimeOffset ts)
                ? ts
                : null;
        }
        return LastBackupTimeUtc;
    }

    public void SetProviderLastBackupTimeUtc(CloudBackupProviderType providerType, DateTimeOffset timestampUtc)
    {
        LastBackupTimeUtcByProvider ??= new Dictionary<string, DateTimeOffset>(StringComparer.OrdinalIgnoreCase);
        LastBackupTimeUtcByProvider[providerType.ToString()] = timestampUtc;
    }

    public void Normalize()
    {
        if (!EnableLocalFolder && !EnableWebDav && !EnableS3 && Provider != CloudBackupProviderType.None)
        {
            switch (Provider)
            {
                case CloudBackupProviderType.LocalFolder:
                    EnableLocalFolder = true;
                    break;
                case CloudBackupProviderType.WebDav:
                    EnableWebDav = true;
                    break;
                case CloudBackupProviderType.S3:
                    EnableS3 = true;
                    break;
            }
        }

        if (AllowInsecureHttp && !WebDavAllowInsecureHttp && !S3AllowInsecureHttp)
        {
            if (EnableWebDav || !string.IsNullOrWhiteSpace(WebDavEndpoint))
            {
                WebDavAllowInsecureHttp = true;
            }
            if (EnableS3 || !string.IsNullOrWhiteSpace(S3Endpoint))
            {
                S3AllowInsecureHttp = true;
            }
            AllowInsecureHttp = false;
        }

        var enabled = GetEnabledProviders();
        Provider = enabled.Count > 0 ? enabled[0] : CloudBackupProviderType.None;
        RetentionCount = Math.Clamp(RetentionCount, 1, 100);
        CustomScheduleDays = Math.Clamp(CustomScheduleDays, 1, 365);
    }

    public CloudBackupSettings Clone()
    {
        var copy = (CloudBackupSettings)MemberwiseClone();
        if (LastBackupTimeUtcByProvider is not null)
        {
            copy.LastBackupTimeUtcByProvider = new Dictionary<string, DateTimeOffset>(LastBackupTimeUtcByProvider, StringComparer.OrdinalIgnoreCase);
        }
        return copy;
    }
}

/// <summary>
/// Sensitive credentials encrypted at rest via Windows DPAPI (CurrentUser scope) in a dedicated
/// local file outside UserDataFolder and StarwardDatabase.db.
/// </summary>
public sealed class CloudBackupSecrets
{
    public string WebDavPassword { get; set; } = string.Empty;
    public string S3SecretAccessKey { get; set; } = string.Empty;
    public string ArchivePassword { get; set; } = string.Empty;
}

public sealed record CloudBackupItem(
    string FileName,
    long Size,
    DateTimeOffset LastModifiedUtc);

public sealed record CloudRemoteFileInfo(
    long Size,
    DateTimeOffset? LastModifiedUtc = null,
    string? ContentMd5Hex = null);

public sealed record ScreenshotSyncResult(
    int UploadedCount,
    int SkippedCount,
    int FailedCount);


[System.Text.Json.Serialization.JsonSourceGenerationOptions(WriteIndented = true)]
[System.Text.Json.Serialization.JsonSerializable(typeof(CloudBackupSettings))]
[System.Text.Json.Serialization.JsonSerializable(typeof(CloudBackupSecrets))]
internal partial class CloudBackupJsonContext : System.Text.Json.Serialization.JsonSerializerContext
{
}

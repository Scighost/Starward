using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.Database.CloudBackup;

/// <summary>
/// Backs up database archives to a local or cloud-synced directory (e.g., OneDrive, Dropbox, Google Drive, NAS SMB).
/// </summary>
internal sealed class LocalFolderBackupProvider : ICloudBackupProvider
{
    private readonly string _folderPath;

    public LocalFolderBackupProvider(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            throw new ArgumentException(Lang.CloudBackup_ChooseFolder, nameof(folderPath));
        }
        _folderPath = Path.GetFullPath(folderPath.Trim());
    }

    public static string? TryDetectOneDriveFolder()
    {
        string?[] envCandidates =
        [
            Environment.GetEnvironmentVariable("OneDrive"),
            Environment.GetEnvironmentVariable("OneDriveConsumer"),
            Environment.GetEnvironmentVariable("OneDriveCommercial"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "OneDrive"),
        ];
        foreach (string? candidate in envCandidates)
        {
            if (!string.IsNullOrWhiteSpace(candidate) && Directory.Exists(candidate))
            {
                return Path.Combine(candidate, "StarwardBackup");
            }
        }
        return null;
    }

    public Task TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(_folderPath);
        string probeFile = Path.Combine(_folderPath, $".starward_probe_{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(probeFile, "ok");
        }
        finally
        {
            try { if (File.Exists(probeFile)) File.Delete(probeFile); } catch { }
        }
        return Task.CompletedTask;
    }

    public Task UploadAsync(string localFilePath, string remoteFileName, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(_folderPath);
        string destPath = ResolveSafeChildPath(remoteFileName);
        string tempPath = destPath + ".tmp";
        try
        {
            File.Copy(localFilePath, tempPath, overwrite: true);
            File.Move(tempPath, destPath, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
        }
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<CloudBackupItem>> ListBackupsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Directory.Exists(_folderPath))
        {
            return Task.FromResult<IReadOnlyList<CloudBackupItem>>(Array.Empty<CloudBackupItem>());
        }
        var items = Directory.EnumerateFiles(_folderPath, "StarwardDatabase_*.7z", SearchOption.TopDirectoryOnly)
            .Select(p => new FileInfo(p))
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .Select(f => new CloudBackupItem(f.Name, f.Length, new DateTimeOffset(f.LastWriteTimeUtc, TimeSpan.Zero)))
            .ToList();
        return Task.FromResult<IReadOnlyList<CloudBackupItem>>(items);
    }

    public Task DownloadAsync(string remoteFileName, string localDestPath, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string srcPath = ResolveSafeChildPath(remoteFileName);
        if (!File.Exists(srcPath))
        {
            throw new FileNotFoundException(Lang.CloudBackup_NotFound, srcPath);
        }
        string? parent = Path.GetDirectoryName(localDestPath);
        if (!string.IsNullOrWhiteSpace(parent))
        {
            Directory.CreateDirectory(parent);
        }
        File.Copy(srcPath, localDestPath, overwrite: true);
        return Task.CompletedTask;
    }

    public Task DeleteAsync(string remoteFileName, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string targetPath = ResolveSafeChildPath(remoteFileName);
        if (File.Exists(targetPath))
        {
            File.Delete(targetPath);
        }
        return Task.CompletedTask;
    }

    public Task<IReadOnlyDictionary<string, CloudRemoteFileInfo>> ListRelativeFilesAsync(string remoteSubfolder, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string subRoot = ResolveSafeRelativePath(remoteSubfolder);
        var result = new Dictionary<string, CloudRemoteFileInfo>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(subRoot))
        {
            return Task.FromResult<IReadOnlyDictionary<string, CloudRemoteFileInfo>>(result);
        }

        foreach (string file in Directory.EnumerateFiles(subRoot, "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (file.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            string rel = Path.GetRelativePath(subRoot, file).Replace('\\', '/');
            var fi = new FileInfo(file);
            result[rel] = new CloudRemoteFileInfo(fi.Length, new DateTimeOffset(fi.LastWriteTimeUtc, TimeSpan.Zero));
        }
        return Task.FromResult<IReadOnlyDictionary<string, CloudRemoteFileInfo>>(result);
    }

    public Task UploadRelativeFileAsync(string localFilePath, string remoteSubfolder, string relativePath, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string combinedRel = $"{remoteSubfolder.Trim('/', '\\')}/{relativePath.Trim('/', '\\')}";
        string destPath = ResolveSafeRelativePath(combinedRel);
        string? parent = Path.GetDirectoryName(destPath);
        if (!string.IsNullOrWhiteSpace(parent))
        {
            Directory.CreateDirectory(parent);
        }
        string tempPath = destPath + ".tmp";
        try
        {
            File.Copy(localFilePath, tempPath, overwrite: true);
            File.Move(tempPath, destPath, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
        }
        return Task.CompletedTask;
    }

    private string ResolveSafeChildPath(string fileName)
    {
        string safeName = Path.GetFileName(fileName);
        if (string.IsNullOrWhiteSpace(safeName) || !string.Equals(safeName, fileName, StringComparison.Ordinal))
        {
            throw new InvalidDataException(string.Format(Lang.CloudBackup_InvalidName, fileName));
        }
        string root = Path.TrimEndingDirectorySeparator(_folderPath) + Path.DirectorySeparatorChar;
        string full = Path.GetFullPath(Path.Combine(_folderPath, safeName));
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(string.Format(Lang.CloudBackup_OutsideFolder, fileName));
        }
        return full;
    }

    private string ResolveSafeRelativePath(string relativePath)
    {
        string[] segments = (relativePath ?? string.Empty)
            .Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 || segments.Any(s => s is "." or ".." || s.Contains(':')))
        {
            throw new InvalidDataException(string.Format(Lang.CloudBackup_InvalidPath, relativePath));
        }
        string root = Path.TrimEndingDirectorySeparator(_folderPath) + Path.DirectorySeparatorChar;
        string full = Path.GetFullPath(Path.Combine(new[] { _folderPath }.Concat(segments).ToArray()));
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(string.Format(Lang.CloudBackup_OutsideFolder, relativePath));
        }
        return full;
    }
}

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.Database.CloudBackup;

internal interface ICloudBackupProvider
{
    Task TestConnectionAsync(CancellationToken cancellationToken = default);

    Task UploadAsync(string localFilePath, string remoteFileName, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CloudBackupItem>> ListBackupsAsync(CancellationToken cancellationToken = default);

    Task DownloadAsync(string remoteFileName, string localDestPath, CancellationToken cancellationToken = default);

    Task DeleteAsync(string remoteFileName, CancellationToken cancellationToken = default);

    /// <summary>
    /// Lists existing files (normalized relative path with '/' -> metadata) under a remote subfolder.
    /// </summary>
    Task<IReadOnlyDictionary<string, CloudRemoteFileInfo>> ListRelativeFilesAsync(string remoteSubfolder, CancellationToken cancellationToken = default);

    /// <summary>
    /// Uploads a local file to a relative path under a remote subfolder (creating parent directories as needed).
    /// </summary>
    Task UploadRelativeFileAsync(string localFilePath, string remoteSubfolder, string relativePath, CancellationToken cancellationToken = default);
}

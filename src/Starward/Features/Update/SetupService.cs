using Microsoft.Extensions.Logging;
using Polly;
using Polly.Retry;
using Starward.Helpers;
using Starward.Setup.Core;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.Update;

internal class SetupService
{

    private readonly ILogger<SetupService> _logger;

    private readonly HttpClient _httpClient;

    private readonly ReleaseClient _releaseClient;

    private readonly ResiliencePipeline _polly;


    public SetupService(ILogger<SetupService> logger, HttpClient httpClient, ReleaseClient releaseClient)
    {
        _logger = logger;
        _httpClient = httpClient;
        _releaseClient = releaseClient;
        _polly = new ResiliencePipelineBuilder().AddRetry(new RetryStrategyOptions
        {
            MaxRetryAttempts = 5,
            BackoffType = DelayBackoffType.Linear
        }).Build();
    }


    public long SetupTotalBytes { get; private set; }

    private long _setupDownloadBytes;
    public long SetupDownloadBytes => Interlocked.Read(ref _setupDownloadBytes);


    private sealed record UpdateFileItem(string Id, long Size, string Hash, string? Suffix);



    private async Task<ReleaseInfoDetail> GetReleaseInfoDetailAsync(CancellationToken cancellationToken = default)
    {
        return await _releaseClient.GetLatestReleaseInfoDetailAsync(AppConfig.EnablePreviewRelease, AppConfig.AppVersion, RuntimeInformation.ProcessArchitecture, (InstallType)(AppConfig.IsPortable ? 1 : 0), cancellationToken);
    }



    public async Task<string?> DownloadSetupAsync(ReleaseInfoDetail? detail, CancellationToken cancellationToken = default, bool setupTotalIncluded = false)
    {
        detail ??= await GetReleaseInfoDetailAsync(cancellationToken);

        if (detail?.Setup is null)
        {
            return null;
        }

        string setupPath = Path.Combine(AppConfig.CacheFolder, detail.Setup.FileName);
        string url = detail.Setup.Url;
        long size = detail.Setup.Size;
        string hash = detail.Setup.Hash;

        bool setupValid = File.Exists(setupPath) && await FileHashHelper.CheckSHA256Async(setupPath, size, hash, cancellationToken);

        if (setupValid)
        {
            if (setupTotalIncluded)
            {
                Interlocked.Add(ref _setupDownloadBytes, size);
            }
            else
            {
                SetupTotalBytes = 0;
                Interlocked.Exchange(ref _setupDownloadBytes, 0);
            }
            return setupPath;
        }

        if (!setupTotalIncluded)
        {
            SetupTotalBytes = size;
            Interlocked.Exchange(ref _setupDownloadBytes, 0);
        }

        if (File.Exists(setupPath))
        {
            File.Delete(setupPath);
        }

        await _polly.ExecuteAsync(async token => await DownloadFileAsync(setupPath, url, size, hash, token), cancellationToken);
        return setupPath;
    }



    public async Task UpdateAsync(ReleaseInfoDetail detail, CancellationToken cancellationToken = default)
    {
        if (detail.Setup is null)
        {
            throw new NotSupportedException("Update is not supported.");
        }

        SetupTotalBytes = 0;
        Interlocked.Exchange(ref _setupDownloadBytes, 0);

        ReleaseInfoDiff? diff = null;
        if (detail.Diffs is not null)
        {
            detail.Diffs.TryGetValue(AppConfig.AppVersion, out diff);
        }

        if (diff is null || string.IsNullOrWhiteSpace(diff.ManifestUrl))
        {
            _logger.LogInformation("No diff manifest found for version {version}, skip update file pre-download.", AppConfig.AppVersion);
            await StartUpdaterWithoutPreDownloadAsync(detail, cancellationToken);
            return;
        }

        ReleaseManifest manifest = await _releaseClient.GetReleaseManifestAsync(diff.ManifestUrl, cancellationToken);

        if (manifest.InstallType is not InstallType.Setup)
        {
            throw new InvalidDataException($"Unexpected install type in update manifest: {manifest.InstallType}.");
        }
        if (manifest.Architecture != RuntimeInformation.ProcessArchitecture)
        {
            throw new InvalidDataException($"Unexpected architecture in update manifest: {manifest.Architecture}.");
        }
        if (manifest.DiffVersion is null)
        {
            _logger.LogWarning("The update manifest for version {version} is not a diff manifest, skip update file pre-download.", AppConfig.AppVersion);
            await StartUpdaterWithoutPreDownloadAsync(detail, cancellationToken);
            return;
        }
        if (manifest.Files is null)
        {
            throw new InvalidDataException("The update manifest contains no files.");
        }
        if (string.IsNullOrWhiteSpace(manifest.UrlPrefix))
        {
            throw new InvalidDataException("The update manifest contains no url prefix.");
        }

        List<UpdateFileItem> items = BuildUpdateFileItems(manifest);
        long updateTotalBytes = items.Sum(x => x.Size);

        string updateFolder = Path.Combine(AppConfig.CacheFolder, "update");
        Directory.CreateDirectory(updateFolder);

        string updaterCacheFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Starward", "update");
        if (!string.Equals(updateFolder, updaterCacheFolder, StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogWarning("Update cache folder ({folder}) differs from the updater cache folder ({updaterFolder}), the updater may download the files again.", updateFolder, updaterCacheFolder);
        }

        string setupPath = Path.Combine(AppConfig.CacheFolder, detail.Setup.FileName);
        bool setupValid = File.Exists(setupPath) && await FileHashHelper.CheckSHA256Async(setupPath, detail.Setup.Size, detail.Setup.Hash, cancellationToken);

        SetupTotalBytes = updateTotalBytes + (setupValid ? 0 : detail.Setup.Size);

        await Parallel.ForEachAsync(items, cancellationToken, async (item, token) =>
        {
            string url = manifest.UrlPrefix + item.Id + (item.Suffix ?? manifest.UrlSuffix);
            string path = Path.Combine(updateFolder, item.Id);
            await _polly.ExecuteAsync(async pollyToken => await DownloadFileAsync(path, url, item.Size, item.Hash, pollyToken), token);
        });

        if (!setupValid)
        {
            setupPath = await DownloadSetupAsync(detail, cancellationToken, setupTotalIncluded: true) ?? throw new NotSupportedException("Update is not supported.");
        }

        cancellationToken.ThrowIfCancellationRequested();
        StartUpdater(detail, setupPath);
    }



    private async Task StartUpdaterWithoutPreDownloadAsync(ReleaseInfoDetail detail, CancellationToken cancellationToken)
    {
        string? setupPath = await DownloadSetupAsync(detail, cancellationToken);
        if (!File.Exists(setupPath))
        {
            throw new NotSupportedException("Update is not supported.");
        }
        cancellationToken.ThrowIfCancellationRequested();
        StartUpdater(detail, setupPath);
    }



    private static List<UpdateFileItem> BuildUpdateFileItems(ReleaseManifest manifest)
    {
        List<UpdateFileItem> list = new();
        foreach (var item in manifest.Files)
        {
            if (item.Patch is null)
            {
                list.Add(new UpdateFileItem(item.Id, item.CompressedSize, item.CompressedHash, item.UrlSuffix));
            }
            else if (item.Patch.Id is string patchId && item.Patch.PatchHash is string patchHash)
            {
                list.Add(new UpdateFileItem(patchId, item.Patch.PatchSize, patchHash, item.Patch.UrlSuffix));
            }
        }
        return list.DistinctBy(x => x.Id).ToList();
    }



    private async Task DownloadFileAsync(string path, string url, long size, string hash, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        long reportedBytes = 0;
        try
        {
            using var fs = File.Open(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);

            if (fs.Length > size)
            {
                fs.SetLength(0);
            }

            if (fs.Length == size)
            {
                fs.Position = 0;
                if (await FileHashHelper.CheckSHA256Async(fs, hash, cancellationToken))
                {
                    Interlocked.Add(ref _setupDownloadBytes, size);
                    return;
                }
                fs.SetLength(0);
            }

            long accountedLength = fs.Length;
            if (accountedLength > 0)
            {
                Interlocked.Add(ref _setupDownloadBytes, accountedLength);
                reportedBytes = accountedLength;
            }

            if (fs.Length < size)
            {
                var request = new HttpRequestMessage(HttpMethod.Get, url) { VersionPolicy = HttpVersionPolicy.RequestVersionOrHigher };
                request.Headers.Range = new RangeHeaderValue(fs.Length, null);
                using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentRange?.From is long from)
                {
                    long delta = from - accountedLength;
                    if (delta != 0)
                    {
                        Interlocked.Add(ref _setupDownloadBytes, delta);
                        reportedBytes += delta;
                        accountedLength = from;
                    }
                    fs.Position = from;
                }
                else if (response.StatusCode is HttpStatusCode.OK && reportedBytes > 0)
                {
                    Interlocked.Add(ref _setupDownloadBytes, -reportedBytes);
                    reportedBytes = 0;
                    accountedLength = 0;
                    fs.SetLength(0);
                    fs.Position = 0;
                }
                using var hs = await response.Content.ReadAsStreamAsync(cancellationToken);
                byte[] buffer = new byte[1 << 16];
                int read;
                while ((read = await hs.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    await fs.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    Interlocked.Add(ref _setupDownloadBytes, read);
                    reportedBytes += read;
                }
            }

            if (fs.Length != size)
            {
                throw new Exception($"Downloaded file size mismatch: {path}");
            }

            fs.Position = 0;
            if (!await FileHashHelper.CheckSHA256Async(fs, hash, cancellationToken))
            {
                throw new Exception($"Checksum failed: {path}");
            }
        }
        catch
        {
            Interlocked.Add(ref _setupDownloadBytes, -reportedBytes);
            throw;
        }
    }



    private static void StartUpdater(ReleaseInfoDetail detail, string setupPath)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = setupPath,
            UseShellExecute = true,
            Verb = "runas",
            Arguments = $"""
                update --InstallFolder "{AppContext.BaseDirectory.TrimEnd('\\')}" --OldVersion "{AppConfig.AppVersion}" --NewVersion "{detail.Version}" --Preview "{AppConfig.EnablePreviewRelease}" --pid {Environment.ProcessId}
                """,
        });
    }



}

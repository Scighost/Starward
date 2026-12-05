using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Starward.Core;
using Starward.Core.HoYoPlay;
using Starward.GameInstall.Model;
using Starward.GameInstall.Service;
using Starward.GameInstall.Sophon;
using System.IO.Compression;
using System.Text.Json;
using Vanara.PInvoke;

namespace Starward.GameInstall.Step;


/// <summary>
/// 将预下载资源合并到已安装游戏目录下的 staging 文件夹。
/// 已安装目录只读，所有写入操作都发生在 staging 内。
/// </summary>
internal class PreMergeStep : StepBase
{

    private const string StagingFolderName = "staging";

    private readonly ILogger<PreMergeStep> _logger;

    public PreMergeStep(GameInstallContext context, IServiceProvider serviceProvider) : base(context, serviceProvider)
    {
        _logger = serviceProvider.GetRequiredService<ILogger<PreMergeStep>>();
    }


    private string _installedVersion = "";

    private GameBranchPackage _targetBranch = null!;

    private List<SophonChunkItem> _installedItems = [];

    private List<SophonChunkItem> _targetItems = [];

    private List<SophonPatchItem>? _patchItems;

    private List<SophonChunkItem> _newFiles = [];

    private bool _supportHardLink;


    private string TargetRoot => Path.Join(_context.InstallPath, StagingFolderName);



    public override async Task PrepareAsync(CancellationToken cancellation = default)
    {
        if (string.IsNullOrWhiteSpace(_context.InstallPath) || !Directory.Exists(_context.InstallPath))
        {
            throw new DirectoryNotFoundException($"Installed game directory does not exist: {_context.InstallPath}");
        }
        string installPath = Path.TrimEndingDirectorySeparator(_context.InstallPath);
        if (Path.GetPathRoot(installPath) == installPath)
        {
            throw new InvalidOperationException("The installed game directory cannot be the root of a drive.");
        }
        GameConfigIni? installedConfig = await GameConfigService.GetGameConfigIniAsync(installPath, cancellation).ConfigureAwait(false);
        if (installedConfig is null)
        {
            throw new InvalidOperationException($"The installed directory is not a game installation: {installPath}");
        }
        if (!string.IsNullOrWhiteSpace(installedConfig.GameBiz)
            && !string.Equals(installedConfig.GameBiz, _context.GameId.GameBiz, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"The installed directory belongs to another game: {installedConfig.GameBiz}");
        }
        if (_context.GameConfig.DefaultDownloadMode is not DownloadMode.DOWNLOAD_MODE_CHUNK)
        {
            _logger.LogWarning("Not support download mode DOWNLOAD_MODE_CHUNK.");
            throw new NotSupportedException($"Game ({_context.GameId.Id}, {_context.GameId.GameBiz}) not support download mode DOWNLOAD_MODE_CHUNK.");
        }

        _installedVersion = installedConfig.GameVersion?.ToString()
                            ?? throw new InvalidOperationException("Cannot determine the installed game version.");

        if (_context.AudioLanguage is AudioLanguage.None)
        {
            _context.AudioLanguage = await _gameConfigService.GetAudioLanguageAsync(_context.GameId, installPath, cancellation).ConfigureAwait(false);
        }
        string? installedScenario = await _gameConfigService.GetCategoryScenarioAsync(_context.GameId, installPath, cancellation).ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(installedScenario))
        {
            _context.CategoryScenario = installedScenario;
        }
        else if (string.IsNullOrWhiteSpace(_context.CategoryScenario))
        {
            _context.CategoryScenario = CategoryScenario.CATEGORY_SCENARIO_FULL;
        }

        GameBranch branch = (await _hoYoPlayService.GetGameBranchAsync(_context.GameId, cancellation).ConfigureAwait(false)).EnsureNotNull(_context.GameId);
        _targetBranch = branch.PreDownload
                        ?? throw new NotSupportedException($"Pre-download resource of game ({_context.GameId.Id}, {_context.GameId.GameBiz}) is null.");

        _installedItems = await _gameResourceService.GetSophonChunkItemsAsync(_context.GameId, branch.Main, _context.InstallPath, _context.CategoryScenario, _context.AudioLanguage, _installedVersion, cancellation).ConfigureAwait(false);
        if (_installedItems.Count is 0)
        {
            throw new InvalidOperationException($"Cannot determine the files of the installed version '{_installedVersion}'.");
        }

        _targetItems = await _gameResourceService.GetSophonChunkItemsAsync(_context.GameId, _targetBranch, _context.InstallPath, _context.CategoryScenario, _context.AudioLanguage, null, cancellation).ConfigureAwait(false);
        if (_targetItems.Count is 0)
        {
            throw new InvalidOperationException($"No chunk files were found for game ({_context.GameId.Id}, {_context.GameId.GameBiz}) version '{_targetBranch.Tag}'.");
        }

        if (_context.MergeMode is GameInstallMergeMode.NewFilesOnly)
        {
            HashSet<string> installedFiles = _installedItems.Select(x => x.ChunkFile.File).ToHashSet(StringComparer.OrdinalIgnoreCase);
            _newFiles = _targetItems.Where(x => !installedFiles.Contains(x.ChunkFile.File)).ToList();
            _logger.LogInformation("Pre-merge prepared for new files only, installed files: {installedCount}, new files: {newCount}.", _installedItems.Count, _newFiles.Count);
            return;
        }

        if (_targetBranch.DiffTags.Contains(_installedVersion))
        {
            (_patchItems, _) = await _gameResourceService.GetSophonPatchItemsAsync(_context.GameId, _targetBranch, _context.InstallPath, _context.CategoryScenario, _context.AudioLanguage, _installedVersion, cancellation).ConfigureAwait(false);
            _logger.LogInformation("Pre-merge uses patch of version {version}, patch count: {count}.", _installedVersion, _patchItems.Count);
        }

        _supportHardLink = string.Equals(Path.GetPathRoot(_context.InstallPath), Path.GetPathRoot(TargetRoot), StringComparison.OrdinalIgnoreCase)
                           && IsNtfsOrRefs(TargetRoot);
        _logger.LogInformation("Pre-merge prepared, installed files: {installedCount}, target files: {targetCount}, hardlink: {hardlink}.", _installedItems.Count, _targetItems.Count, _supportHardLink);
    }



    protected override async Task ExecuteInternalAsync(CancellationToken cancellation = default)
    {
        await PrepareStagingAsync(cancellation).ConfigureAwait(false);

        if (_context.MergeMode is GameInstallMergeMode.NewFilesOnly)
        {
            await MergeNewFilesAsync(cancellation).ConfigureAwait(false);
            return;
        }

        await CloneInstalledFilesAsync(cancellation).ConfigureAwait(false);
        await CopyMarkersAsync(cancellation).ConfigureAwait(false);
        await MoveCachedResourceAsync(TargetRoot, cancellation).ConfigureAwait(false);
        CloneCacheFolder("chunk");
        CloneCacheFolder("ldiff");

        if (_patchItems is { Count: > 0 })
        {
            await ApplyPatchesAsync(cancellation).ConfigureAwait(false);
        }

        await VerifyTargetFilesAsync(cancellation).ConfigureAwait(false);
        DeleteOutdatedFiles();

        if (!Version.TryParse(_targetBranch.Tag, out Version? version))
        {
            throw new InvalidOperationException($"Invalid game version: {_targetBranch.Tag}");
        }
        _context.ConfigIni.GameVersion = version;
        _context.ConfigIni.Settings.Remove("predownload");
        await GameConfigService.SetGameConfigIniAsync(TargetRoot, _context.ConfigIni, cancellation).ConfigureAwait(false);
        _logger.LogInformation("Pre-merge finished, target version: {version}.", version);
    }



    protected override Task PostAsync(CancellationToken cancellation = default)
    {
        _context.ClearProgress();
        _context.Step = RunnerStep.Cleaning;
        _context.ProgressDisplay = ProgressDisplay.None;
        DeleteCacheFolder("chunk");
        DeleteCacheFolder("ldiff");
        return Task.CompletedTask;
    }



    private async Task PrepareStagingAsync(CancellationToken cancellation)
    {
        string staging = TargetRoot;
        if (Directory.Exists(staging))
        {
            GameConfigIni? config = await GameConfigService.GetGameConfigIniAsync(staging, cancellation).ConfigureAwait(false);
            bool otherGame = !string.IsNullOrWhiteSpace(config?.GameBiz)
                             && !string.Equals(config.GameBiz, _context.GameId.GameBiz, StringComparison.OrdinalIgnoreCase);
            string? version = config?.GameVersion?.ToString();
            bool otherVersion = !string.IsNullOrWhiteSpace(version)
                                && !string.Equals(version, _installedVersion, StringComparison.OrdinalIgnoreCase)
                                && !string.Equals(version, _targetBranch.Tag, StringComparison.OrdinalIgnoreCase);
            if (otherGame || otherVersion)
            {
                _logger.LogInformation("Clear stale staging folder, game: {gameBiz}, version: {version}.", config?.GameBiz, version);
                DeleteDirectoryForce(staging);
                HardLinkService.DeleteGameFolder(staging);
            }
        }
        Directory.CreateDirectory(staging);
    }



    private async Task CloneInstalledFilesAsync(CancellationToken cancellation)
    {
        _context.ClearProgress();
        _context.Step = RunnerStep.Patching;
        _context.ProgressDisplay = ProgressDisplay.StorageBytes;
        _context.StorageTotalBytes = _installedItems.Sum(x => x.ChunkFile.Size);

        Dictionary<string, SophonChunkItem> targetItems = new(StringComparer.OrdinalIgnoreCase);
        foreach (SophonChunkItem item in _targetItems)
        {
            targetItems.TryAdd(item.ChunkFile.File, item);
        }

        string installPath = _context.InstallPath;
        await Parallel.ForEachAsync(_installedItems, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, _context.PatchParallelism), CancellationToken = cancellation }, async (item, token) =>
        {
            string relative = item.ChunkFile.File;
            string targetFile = Path.Join(TargetRoot, relative);
            if (item.ChunkFile.Type is 0x40)
            {
                EnsureDirectory(targetFile);
                return;
            }
            if (targetItems.TryGetValue(relative, out SophonChunkItem? targetItem)
                && await HashService.CheckFileMD5Async(targetFile, targetItem.ChunkFile.Size, targetItem.ChunkFile.Md5, token).ConfigureAwait(false))
            {
                _context.AddStorageBytes(item.ChunkFile.Size);
                return;
            }

            string sourceFile = Path.Join(installPath, relative);
            if (!File.Exists(sourceFile))
            {
                _logger.LogWarning("Source file does not exist, skip: {file}", sourceFile);
                return;
            }

            CreateDirectoryForFile(targetFile);
            DeleteFileForce(targetFile);

            bool readOnly = File.GetAttributes(sourceFile).HasFlag(FileAttributes.ReadOnly);
            if (_supportHardLink && !readOnly && Kernel32.CreateHardLink(targetFile, sourceFile))
            {
                _context.AddStorageBytes(item.ChunkFile.Size);
                _context.AddHardLinkBytes(item.ChunkFile.Size);
                return;
            }

            using (FileStream fsSource = File.Open(sourceFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (FileStream fsTarget = File.Create(targetFile))
            {
                await fsSource.CopyToAsync(fsTarget, token).ConfigureAwait(false);
            }
            _context.AddStorageBytes(item.ChunkFile.Size);
        }).ConfigureAwait(false);
    }



    private async Task CopyMarkersAsync(CancellationToken cancellation)
    {
        try
        {
            string installPath = _context.InstallPath;
            CopyFileIfExists(Path.Join(installPath, "config.ini"), Path.Join(TargetRoot, "config.ini"));
            CopyRelativeFile(installPath, _context.GameConfig.AudioPackageScanDir);
            CopyRelativeFile(installPath, _context.GameConfig.LocalScenarioConfigPath);
            if (_context.AudioLanguage is not AudioLanguage.None)
            {
                await _gameConfigService.SetAudioLanguageAsync(_context.GameId, TargetRoot, _context.AudioLanguage, cancellation).ConfigureAwait(false);
            }
            await _gameConfigService.SetCategoryScenarioAsync(_context.GameId, TargetRoot, _context.CategoryScenario, cancellation).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Failed to copy audio language or category scenario to the staging folder.");
        }
    }



    private async Task MoveCachedResourceAsync(string targetRoot, CancellationToken cancellation)
    {
        GameConfig config = _context.GameConfig;

        if (!string.IsNullOrWhiteSpace(config.AudioPackageResDir) && !string.IsNullOrWhiteSpace(config.AudioPackageCacheDir))
        {
            cancellation.ThrowIfCancellationRequested();
            string cacheDir = Path.Join(targetRoot, config.AudioPackageCacheDir);
            if (Directory.Exists(cacheDir))
            {
                string resDir = Path.Join(targetRoot, config.AudioPackageResDir);
                int count = MoveAllFiles(cacheDir, resDir, cancellation);
                if (count > 0)
                {
                    _logger.LogInformation("Move {count} audio package files.", count);
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(config.LocalResDir) && !string.IsNullOrWhiteSpace(config.LocalResCacheDir) && !string.IsNullOrWhiteSpace(config.GameResCutDir))
        {
            cancellation.ThrowIfCancellationRequested();
            string resCut = Path.Join(targetRoot, config.GameResCutDir);
            if (File.Exists(resCut))
            {
                int count = 0;
                using var fs = File.OpenRead(resCut);
                var items = JsonSerializer.DeserializeAsyncEnumerable<BlacklistItem>(fs, true, cancellationToken: cancellation);
                await foreach (BlacklistItem? item in items.ConfigureAwait(false))
                {
                    if (!string.IsNullOrWhiteSpace(item?.FileName))
                    {
                        string target = Path.Join(targetRoot, item.FileName);
                        string source = Path.Join(targetRoot, item.FileName.Replace(config.LocalResDir, config.LocalResCacheDir));
                        if (File.Exists(source) && !File.Exists(target))
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                            File.Move(source, target, true);
                            count++;
                        }
                    }
                }
                if (count > 0)
                {
                    _logger.LogInformation("Move {count} cutscene cache files.", count);
                }
            }
        }
    }



    private async Task ApplyPatchesAsync(CancellationToken cancellation)
    {
        if (_patchItems is null)
        {
            return;
        }

        _context.ClearProgress();
        _context.Step = RunnerStep.Patching;
        _context.ProgressDisplay = ProgressDisplay.NetworkSpeed | ProgressDisplay.NetworkBytes | ProgressDisplay.StorageBytes;
        _context.NetworkTotalBytes = _patchItems.Sum(x => x.DiffFile.DiffLength);
        _context.StorageTotalBytes = _patchItems.Sum(x => x.PatchFile.Size);
        _logger.LogInformation("Start patching {count} files in staging, network: {networkBytes} bytes, storage: {storageBytes} bytes.", _patchItems.Count, _context.NetworkTotalBytes, _context.StorageTotalBytes);

        string targetRoot = TargetRoot;
        await _polly.ForEachAsync(_patchItems, _context.PatchParallelism, cancellation, async (item, token) =>
        {
            if (AddBytesIfFinished(item))
            {
                return;
            }
            string path_target = Path.Join(targetRoot, item.PatchFile.File);
            long networkSize = item.DiffFile.DiffLength, storageSize = item.PatchFile.Size;
            string md5 = item.PatchFile.Md5;
            if (await TryHardLinkAsync(item, path_target, networkSize, storageSize, md5, token).ConfigureAwait(false))
            {
                DeleteOriginalFile(targetRoot, item);
                return;
            }
            if (await CheckFileMD5Async(item, path_target, networkSize, storageSize, md5, true, token).ConfigureAwait(false))
            {
                HardLinkService.InsertGameFileItem(_context.GameId, path_target, storageSize, md5);
                return;
            }

            string? path_source = null;
            if (!string.IsNullOrWhiteSpace(item.DiffFile.OriginalFileName))
            {
                path_source = Path.Join(targetRoot, item.DiffFile.OriginalFileName);
                if (!await HashService.CheckFileMD5Async(path_source, item.DiffFile.OriginalFileSize, item.DiffFile.OriginalFileMd5, token).ConfigureAwait(false))
                {
                    // 原文件错误，跳过，后续由校验步骤兜底
                    if (item.PatchFile.File != item.DiffFile.OriginalFileName)
                    {
                        string path_original = Path.Combine(targetRoot, item.DiffFile.OriginalFileName);
                        if (File.Exists(path_original))
                        {
                            File.Delete(path_original);
                        }
                        HardLinkService.DeleteGameFileItem(path_original);
                    }
                    _context.AddNetworkBytes(networkSize);
                    _context.AddStorageBytes(storageSize);
                    item.NetworkSize = networkSize;
                    item.StorageSize = storageSize;
                    item.IsFinished = true;
                    return;
                }
            }

            string path_diff = Path.Join(targetRoot, "ldiff", item.DiffFile.Id);
            string? path_diff_offset = null;
            long diffDownloadedBytes = 0;
            if (!await HashService.CheckFileMD5Async(path_diff, item.DiffFile.DiffFileSize, item.DiffFile.DiffFileMd5, token).ConfigureAwait(false))
            {
                path_diff_offset = Path.Join(targetRoot, "ldiff", $"{item.DiffFile.Id}_{item.DiffFile.DiffOffset}");
                string url = item.ManifestUrl.BuildUrl(item.DiffFile.Id);
                await _polly.ExecuteAsync(async t => await _downloadService.DownloadRangeToFileAsync(path_diff_offset, url, item.DiffFile.DiffOffset, item.DiffFile.DiffLength, _context, t).ConfigureAwait(false), token).ConfigureAwait(false);
                diffDownloadedBytes = new FileInfo(path_diff_offset).Length;
            }

            CreateDirectoryForFile(path_target);
            string path_target_temp = path_target + ".tmp";
            try
            {
                using Stream fs_diff = path_diff_offset is null ? new FileSliceStream(path_diff, item.DiffFile.DiffOffset, item.DiffFile.DiffLength) : File.OpenRead(path_diff_offset);
                using var fs_target_temp = File.Create(path_target_temp);
                if (path_source is null)
                {
                    if (item.PatchMode is 0 or 1)
                    {
                        await fs_diff.CopyToAsync(fs_target_temp, token).ConfigureAwait(false);
                    }
                    else
                    {
                        await HPatch.HPatch.TryPatchAsync(null, fs_diff, fs_target_temp, token);
                    }
                }
                else
                {
                    using FileStream fs_source = File.OpenRead(path_source);
                    await HPatch.HPatch.TryPatchAsync(fs_source, fs_diff, fs_target_temp, token);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Patch file failed, path: {path}.", path_target);
                if (File.Exists(path_target_temp))
                {
                    File.Delete(path_target_temp);
                }
                _context.AddNetworkBytes(networkSize);
                _context.AddStorageBytes(storageSize);
                item.NetworkSize = networkSize;
                item.StorageSize = storageSize;
                item.IsFinished = true;
                return;
            }

            if (File.Exists(path_source))
            {
                File.Delete(path_source);
            }
            if (await HashService.CheckFileMD5Async(path_target_temp, item.PatchFile.Size, item.PatchFile.Md5, token).ConfigureAwait(false))
            {
                File.Move(path_target_temp, path_target, true);
                HardLinkService.InsertGameFileItem(_context.GameId, path_target, item.PatchFile.Size, item.PatchFile.Md5);
            }
            else
            {
                File.Delete(path_target_temp);
                _logger.LogWarning("Patch file MD5 check failed, path: {path}.", path_target);
            }
            _context.AddNetworkBytes(networkSize - diffDownloadedBytes);
            _context.AddStorageBytes(storageSize - diffDownloadedBytes);
            item.NetworkSize = networkSize;
            item.StorageSize = storageSize;
            item.IsFinished = true;
        }).ConfigureAwait(false);
    }



    private async Task VerifyTargetFilesAsync(CancellationToken cancellation)
    {
        _context.ClearProgress();
        _context.Step = RunnerStep.Verifying;
        _context.ProgressDisplay = ProgressDisplay.NetworkSpeed | ProgressDisplay.NetworkBytes | ProgressDisplay.StorageBytes;
        _context.NetworkTotalBytes = _targetItems.Sum(x => x.ChunkFile.Chunks.Sum(y => y.CompressedSize));
        _context.StorageTotalBytes = _targetItems.Sum(x => x.ChunkFile.Size);
        _logger.LogInformation("Start verifying {count} files in staging.", _targetItems.Count);

        await _polly.ForEachAsync(_targetItems, _context.DownloadParallelism, cancellation, async (item, token) =>
        {
            if (item.ChunkFile.Type is 0x40)
            {
                EnsureDirectory(Path.Join(TargetRoot, item.ChunkFile.File));
                return;
            }
            await DownloadTargetFileAsync(item, token).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }



    private async Task MergeNewFilesAsync(CancellationToken cancellation)
    {
        _context.ClearProgress();
        _context.Step = RunnerStep.Downloading;
        _context.ProgressDisplay = ProgressDisplay.NetworkSpeed | ProgressDisplay.NetworkBytes | ProgressDisplay.StorageBytes;
        _context.NetworkTotalBytes = _newFiles.Sum(x => x.ChunkFile.Chunks.Sum(y => y.CompressedSize));
        _context.StorageTotalBytes = _newFiles.Sum(x => x.ChunkFile.Size);
        _logger.LogInformation("Start downloading {count} new files to staging, network: {networkBytes} bytes.", _newFiles.Count, _context.NetworkTotalBytes);

        await _polly.ForEachAsync(_newFiles, _context.DownloadParallelism, cancellation, async (item, token) =>
        {
            if (item.ChunkFile.Type is 0x40)
            {
                EnsureDirectory(Path.Join(TargetRoot, item.ChunkFile.File));
                return;
            }
            await DownloadTargetFileAsync(item, token).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }



    private async Task DownloadTargetFileAsync(SophonChunkItem item, CancellationToken cancellation)
    {
        if (AddBytesIfFinished(item))
        {
            return;
        }
        long storageSize = item.ChunkFile.Size;
        long networkSize = item.ChunkFile.Chunks.Sum(x => x.CompressedSize);
        string fullPath = Path.Join(TargetRoot, item.ChunkFile.File);
        string md5 = item.ChunkFile.Md5;
        if (await TryHardLinkAsync(item, fullPath, networkSize, storageSize, md5, cancellation).ConfigureAwait(false))
        {
            return;
        }
        if (await CheckFileMD5Async(item, fullPath, networkSize, storageSize, md5, true, cancellation).ConfigureAwait(false))
        {
            HardLinkService.InsertGameFileItem(_context.GameId, fullPath, storageSize, md5);
            return;
        }

        CreateDirectoryForFile(fullPath);
        string path_tmp = fullPath + ".tmp";
        long networkBytes = 0, storageBytes = 0;
        try
        {
            using FileStream fs = File.Open(path_tmp, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite);
            fs.SetLength(storageSize);
            foreach (SophonChunk chunk in item.ChunkFile.Chunks)
            {
                fs.Position = chunk.Offset;
                if (await HashService.CheckStreamMD5Async(fs, chunk.UncompressedSize, chunk.UncompressedMd5, cancellation).ConfigureAwait(false))
                {
                    _context.AddNetworkBytes(chunk.CompressedSize);
                    _context.AddStorageBytes(chunk.UncompressedSize);
                    networkBytes += chunk.CompressedSize;
                    storageBytes += chunk.UncompressedSize;
                }
                else
                {
                    fs.Position = chunk.Offset;
                    string path_chunk = Path.Join(TargetRoot, "chunk", chunk.Id);
                    if (await HashService.CheckFileMD5Async(path_chunk, chunk.CompressedSize, chunk.CompressedMd5, cancellation).ConfigureAwait(false))
                    {
                        using var fs_chunk = File.OpenRead(path_chunk);
                        using var ds = new ZstandardStream(fs_chunk, CompressionMode.Decompress);
                        await ds.CopyToAsync(fs, cancellation).ConfigureAwait(false);
                        _context.AddNetworkBytes(chunk.CompressedSize);
                        _context.AddStorageBytes(chunk.UncompressedSize);
                        networkBytes += chunk.CompressedSize;
                        storageBytes += chunk.UncompressedSize;
                    }
                    else
                    {
                        string url = item.ManifestUrl.BuildUrl(chunk.Id);
                        await _downloadService.DownloadAndDecompressZstdToStreamAsync(url, fs, _context, cancellation).ConfigureAwait(false);
                        networkBytes += chunk.CompressedSize;
                        storageBytes += chunk.UncompressedSize;
                    }
                }
            }
        }
        catch
        {
            _context.AddNetworkBytes(-networkBytes);
            _context.AddStorageBytes(-storageBytes);
            throw;
        }

        if (await CheckFileMD5Async(item, path_tmp, networkSize, storageSize, md5, false, cancellation).ConfigureAwait(false))
        {
            File.Move(path_tmp, fullPath, true);
            HardLinkService.InsertGameFileItem(_context.GameId, fullPath, storageSize, md5);
        }
        else
        {
            File.Delete(path_tmp);
            _context.AddNetworkBytes(-networkBytes);
            _context.AddStorageBytes(-storageBytes);
            throw new FileMD5FailedException(fullPath, md5);
        }
    }



    private void DeleteOutdatedFiles()
    {
        _context.ClearProgress();
        _context.Step = RunnerStep.Cleaning;
        _context.ProgressDisplay = ProgressDisplay.None;

        string staging = TargetRoot;
        if (!Directory.Exists(staging))
        {
            return;
        }

        HashSet<string> targetFiles = _targetItems.Select(x => NormalizeRelative(x.ChunkFile.File)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        HashSet<string> keepFiles = new(targetFiles, StringComparer.OrdinalIgnoreCase)
        {
            NormalizeRelative("config.ini"),
        };
        if (!string.IsNullOrWhiteSpace(_context.GameConfig.AudioPackageScanDir))
        {
            keepFiles.Add(NormalizeRelative(_context.GameConfig.AudioPackageScanDir));
        }
        if (!string.IsNullOrWhiteSpace(_context.GameConfig.LocalScenarioConfigPath))
        {
            keepFiles.Add(NormalizeRelative(_context.GameConfig.LocalScenarioConfigPath));
        }

        int count = 0;
        foreach (string file in Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories))
        {
            string relative = NormalizeRelative(Path.GetRelativePath(staging, file));
            if (relative.StartsWith("chunk" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || relative.StartsWith("ldiff" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (keepFiles.Contains(relative))
            {
                continue;
            }
            try
            {
                File.SetAttributes(file, FileAttributes.Normal);
                File.Delete(file);
                count++;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to delete outdated file: {file}.", relative);
            }
        }
        if (count > 0)
        {
            _logger.LogInformation("Deleted {count} outdated files from staging.", count);
        }
    }



    private void DeleteOriginalFile(string targetRoot, SophonPatchItem item)
    {
        if (string.IsNullOrWhiteSpace(item.DiffFile.OriginalFileName) || item.PatchFile.File == item.DiffFile.OriginalFileName)
        {
            return;
        }
        string path_original = Path.Combine(targetRoot, item.DiffFile.OriginalFileName);
        if (File.Exists(path_original))
        {
            File.Delete(path_original);
        }
        HardLinkService.DeleteGameFileItem(path_original);
    }



    private void CopyFileIfExists(string source, string target)
    {
        try
        {
            if (File.Exists(source))
            {
                CreateDirectoryForFile(target);
                DeleteFileForce(target);
                File.Copy(source, target, true);
                File.SetAttributes(target, FileAttributes.Normal);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to copy file: {source} -> {target}", source, target);
        }
    }



    private void CopyRelativeFile(string sourceRoot, string? relative)
    {
        if (!string.IsNullOrWhiteSpace(relative))
        {
            CopyFileIfExists(Path.Join(sourceRoot, relative), Path.Join(TargetRoot, relative));
        }
    }



    private void CloneCacheFolder(string folder)
    {
        try
        {
            string sourceFolder = Path.Join(_context.InstallPath, folder);
            if (!Directory.Exists(sourceFolder))
            {
                return;
            }
            string targetFolder = Path.Join(TargetRoot, folder);
            foreach (string sourceFile in Directory.EnumerateFiles(sourceFolder, "*", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(sourceFolder, sourceFile);
                string targetFile = Path.Join(targetFolder, relative);
                CreateDirectoryForFile(targetFile);
                DeleteFileForce(targetFile);
                bool readOnly = File.GetAttributes(sourceFile).HasFlag(FileAttributes.ReadOnly);
                if (_supportHardLink && !readOnly && Kernel32.CreateHardLink(targetFile, sourceFile))
                {
                    continue;
                }
                try
                {
                    File.Copy(sourceFile, targetFile, true);
                    File.SetAttributes(targetFile, FileAttributes.Normal);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to copy cache file: {file}", sourceFile);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to clone cache folder: {folder}", folder);
        }
    }



    private void DeleteCacheFolder(string folder)
    {
        try
        {
            string path = Path.Join(TargetRoot, folder);
            if (Directory.Exists(path))
            {
                DeleteDirectoryForce(path);
                HardLinkService.DeleteGameFolder(path);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to delete cache folder: {folder}", folder);
        }
    }



    private bool AddBytesIfFinished(SophonFileItem item)
    {
        if (item.IsFinished)
        {
            _context.AddNetworkBytes(item.NetworkSize);
            _context.AddStorageBytes(item.StorageSize);
            if (item.IsHardlinked)
            {
                _context.AddHardLinkBytes(item.StorageSize);
            }
            return true;
        }
        return false;
    }



    private async Task<bool> TryHardLinkAsync(SophonFileItem item, string path, long networkSize, long storageSize, string md5, CancellationToken cancellation = default)
    {
        if (await HardLinkService.TryHardLinkAsync(_context.GameId, path, storageSize, md5, cancellation).ConfigureAwait(false))
        {
            _context.AddNetworkBytes(networkSize);
            _context.AddStorageBytes(storageSize);
            _context.AddHardLinkBytes(storageSize);
            item.NetworkSize = networkSize;
            item.StorageSize = storageSize;
            item.IsFinished = true;
            item.IsHardlinked = true;
            return true;
        }
        return false;
    }



    private async Task<bool> CheckFileMD5Async(SophonFileItem item, string path, long networkSize, long storageSize, string md5, bool addContextBytes, CancellationToken cancellation = default)
    {
        if (await HashService.CheckFileMD5Async(path, storageSize, md5, cancellation).ConfigureAwait(false))
        {
            if (addContextBytes)
            {
                _context.AddNetworkBytes(networkSize);
                _context.AddStorageBytes(storageSize);
            }
            item.NetworkSize = networkSize;
            item.StorageSize = storageSize;
            item.IsFinished = true;
            return true;
        }
        return false;
    }



    private static string NormalizeRelative(string relative)
    {
        return relative.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
    }



    private static void EnsureDirectory(string path)
    {
        if (File.Exists(path))
        {
            DeleteFileForce(path);
        }
        Directory.CreateDirectory(path);
    }



    private static void DeleteFileForce(string path)
    {
        if (File.Exists(path))
        {
            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
        }
    }



    private static void DeleteDirectoryForce(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }
        foreach (string file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }
        Directory.Delete(path, true);
    }



    private static bool IsNtfsOrRefs(string path)
    {
        try
        {
            return new DriveInfo(Path.GetPathRoot(path)!).DriveFormat is "NTFS" or "ReFS";
        }
        catch
        {
            return false;
        }
    }



    private static int MoveAllFiles(string sourceFolder, string targetFolder, CancellationToken cancellation)
    {
        int count = 0;
        foreach (string sourceFile in Directory.EnumerateFiles(sourceFolder, "*", SearchOption.AllDirectories))
        {
            cancellation.ThrowIfCancellationRequested();
            string relative = Path.GetRelativePath(sourceFolder, sourceFile);
            string targetFile = Path.Join(targetFolder, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(targetFile)!);
            if (!File.Exists(targetFile))
            {
                File.Move(sourceFile, targetFile, true);
                count++;
            }
        }
        return count;
    }



}

using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.AppLifecycle;
using SharpSevenZip;
using Starward.Features.Database;
using Starward.Features.Database.CloudBackup;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.System;


namespace Starward.Features.Setting;

public sealed partial class FileManageSetting : PageBase
{

    private readonly ILogger<FileManageSetting> _logger = AppConfig.GetLogger<FileManageSetting>();
    private readonly CloudBackupService _cloudBackupService = AppConfig.GetService<CloudBackupService>();


    public FileManageSetting()
    {
        this.InitializeComponent();
    }



    protected override void OnLoaded()
    {
        GetLastBackupTime();
        RefreshCloudBackupStatus();
        _ = UpdateCacheSizeAsync();
    }




    #region 数据文件夹



    /// <summary>
    /// 修改数据文件夹
    /// </summary>
    /// <returns></returns>
    [RelayCommand]
    private async Task ChangeUserDataFolderAsync()
    {
        try
        {
            var dialog = new ContentDialog
            {
                Title = Lang.SettingPage_ReselectDataFolder,
                // 当前数据文件夹的位置是：
                // 想要重新选择吗？（你需要在选择前手动迁移数据文件）
                Content = $"""
                {Lang.SettingPage_TheCurrentLocationOfTheDataFolderIs}

                {AppConfig.UserDataFolder}

                {Lang.SettingPage_WouldLikeToReselectDataFolder}
                """,
                PrimaryButtonText = Lang.Common_Yes,
                SecondaryButtonText = Lang.Common_Cancel,
                DefaultButton = ContentDialogButton.Secondary,
                XamlRoot = this.XamlRoot,
            };
            var result = await dialog.ShowAsync();
            if (result is ContentDialogResult.Primary)
            {
                AppConfig.UserDataFolder = null!;
                AppConfig.SaveConfiguration();
                AppInstance.GetCurrent().UnregisterKey();
                Process.Start(AppConfig.StarwardExecutePath);
                App.Current.Exit(true);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Change data folder");
        }
    }



    /// <summary>
    /// 打开数据文件夹
    /// </summary>
    /// <returns></returns>
    [RelayCommand]
    private async Task OpenUserDataFolderAsync()
    {
        try
        {
            if (Directory.Exists(AppConfig.UserDataFolder))
            {
                await Launcher.LaunchUriAsync(new Uri(AppConfig.UserDataFolder));
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Open user data folder");
        }
    }


    /// <summary>
    /// 删除所有设置
    /// </summary>
    /// <returns></returns>
    [RelayCommand]
    private async Task DeleteAllSettingAsync()
    {
        try
        {
            var dialog = new ContentDialog
            {
                Title = Lang.SettingPage_DeleteAllSettings,
                // 删除完成后，将自动重启软件。
                Content = Lang.SettingPage_AfterDeletingTheSoftwareWillBeRestartedAutomatically,
                PrimaryButtonText = Lang.Common_Delete,
                SecondaryButtonText = Lang.Common_Cancel,
                DefaultButton = ContentDialogButton.Secondary,
                XamlRoot = this.XamlRoot,
            };
            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Primary)
            {
                _cloudBackupService.ClearAllCredentialsAndConfig();
                AppConfig.DeleteAllSettings();
                AppInstance.GetCurrent().UnregisterKey();
                Process.Start(AppConfig.StarwardExecutePath);
                App.Current.Exit(true);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Delete all setting");
        }

    }


    #endregion




    #region 备份数据库



    public string LastDatabaseBackupTime { get; set => SetProperty(ref field, value); }


    private void GetLastBackupTime()
    {
        try
        {
            if (DatabaseService.TryGetValue("LastBackupDatabase", out string? file, out DateTime time))
            {
                file = Path.Join(AppConfig.UserDataFolder, "DatabaseBackup", file);
                if (File.Exists(file))
                {
                    LastDatabaseBackupTime = $"{Lang.SettingPage_LastBackup}  {time:yyyy-MM-dd HH:mm:ss}";
                }
                else
                {
                    _logger.LogWarning("Last backup database file not found: {file}", file);
                }
            }
        }
        catch { }
    }



    [RelayCommand]
    private async Task BackupDatabaseAsync()
    {
        try
        {
            if (Directory.Exists(AppConfig.UserDataFolder))
            {
                var folder = Path.Combine(AppConfig.UserDataFolder, "DatabaseBackup");
                Directory.CreateDirectory(folder);
                DateTime time = DateTime.Now;
                string archive = Path.Combine(folder, $"StarwardDatabase_{time:yyyyMMdd_HHmmss}.7z");
                await Task.Run(() =>
                {
                    string file = Path.ChangeExtension(archive, ".db");
                    DatabaseService.BackupDatabase(file);
                    new SharpSevenZipCompressor().CompressFiles(archive, file);
                    DatabaseService.SetValue("LastBackupDatabase", Path.GetFileName(archive), time);
                    File.Delete(file);
                });
                LastDatabaseBackupTime = $"{Lang.SettingPage_LastBackup}  {time:yyyy-MM-dd HH:mm:ss}";
                if (_cloudBackupService.IsConfigured(out var cloudSettings) && cloudSettings.AutoBackupOnLocalBackup)
                {
                    try
                    {
                        await _cloudBackupService.AutoSyncAfterLocalBackupAsync(archive);
                        RefreshCloudBackupStatus();
                    }
                    catch (Exception cloudEx)
                    {
                        _logger.LogWarning(cloudEx, "Auto cloud backup failed after local backup");
                        LastCloudBackupStatus = string.Format(Lang.CloudBackup_SyncFailed, cloudEx.Message);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Backup database");
            LastDatabaseBackupTime = ex.Message;
        }
    }


    public bool IsCloudBackupEnabled { get; set => SetProperty(ref field, value); }

    public string? LastCloudBackupStatus { get; set => SetProperty(ref field, value); }

    private void RefreshCloudBackupStatus()
    {
        var settings = _cloudBackupService.LoadSettings();
        var enabledProviders = settings.GetEnabledProviders();
        IsCloudBackupEnabled = enabledProviders.Count > 0;
        if (!IsCloudBackupEnabled)
        {
            LastCloudBackupStatus = null;
            return;
        }
        string providerName = string.Join(" + ", enabledProviders.Select(CloudBackupService.GetProviderDisplayName));
        string scheduleSuffix = settings.AutoBackupSchedule switch
        {
            CloudBackupSchedule.Daily => Lang.CloudBackup_DailySuffix,
            CloudBackupSchedule.EveryThreeDays => Lang.CloudBackup_ThreeDaysSuffix,
            CloudBackupSchedule.Weekly => Lang.CloudBackup_WeeklySuffix,
            CloudBackupSchedule.CustomDays => string.Format(Lang.CloudBackup_CustomSuffix, Math.Clamp(settings.CustomScheduleDays, 1, 365)),
            _ => string.Empty,
        };
        if (settings.LastBackupTimeUtc is { } lastUtc)
        {
            string screenshotSuffix = settings.SyncScreenshots && settings.LastScreenshotSyncTimeUtc is not null
                ? (settings.LastScreenshotUploadedCount > 0 ? string.Format(Lang.CloudBackup_UploadedScreenshots, settings.LastScreenshotUploadedCount) : Lang.CloudBackup_ScreenshotsSynced)
                : string.Empty;
            LastCloudBackupStatus = string.Format(Lang.CloudBackup_LastBackup, providerName, lastUtc.ToLocalTime(), screenshotSuffix, scheduleSuffix);
        }
        else
        {
            LastCloudBackupStatus = string.Format(Lang.CloudBackup_Configured, providerName, scheduleSuffix);
        }
    }

    [RelayCommand]
    private async Task OpenCloudBackupSettingAsync()
    {
        try
        {
            var dialog = new CloudBackupSettingDialog(_cloudBackupService)
            {
                XamlRoot = this.XamlRoot,
            };
            await dialog.ShowAsync();
            RefreshCloudBackupStatus();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Open cloud backup setting");
        }
    }

    [RelayCommand]
    private async Task CloudBackupNowAsync()
    {
        try
        {
            await _cloudBackupService.BackupNowAsync();
            RefreshCloudBackupStatus();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Cloud backup now");
            LastCloudBackupStatus = string.Format(Lang.CloudBackup_BackupFailed, ex.Message);
        }
    }



    [RelayCommand]
    private async Task OpenLastBackupDatabaseAsync()
    {
        try
        {
            if (DatabaseService.TryGetValue("LastBackupDatabase", out string? file, out DateTime time))
            {
                file = Path.Join(AppConfig.UserDataFolder, "DatabaseBackup", file);
                if (File.Exists(file))
                {
                    var item = await StorageFile.GetFileFromPathAsync(file);
                    var folder = await StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(file));
                    var options = new FolderLauncherOptions
                    {
                        ItemsToSelect = { item }
                    };
                    await Launcher.LaunchFolderAsync(folder, options);
                }
                else
                {
                    _logger.LogWarning("Last backup database file not found: {file}", file);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Open last backup database");
        }
    }







    #endregion




    #region Log



    /// <summary>
    /// 打开日志文件夹
    /// </summary>
    /// <returns></returns>
    [RelayCommand]
    private async Task OpenLogFolderAsync()
    {
        try
        {
            if (File.Exists(AppConfig.LogFile))
            {
                var item = await StorageFile.GetFileFromPathAsync(AppConfig.LogFile);
                var options = new FolderLauncherOptions();
                options.ItemsToSelect.Add(item);
                await Launcher.LaunchFolderPathAsync(Path.GetDirectoryName(AppConfig.LogFile), options);
            }
            else
            {
                await Launcher.LaunchFolderPathAsync(Path.Combine(AppConfig.CacheFolder, "log"));
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Open log folder");
        }
    }



    #endregion




    #region Cache


    public bool ClearLauncherBackground { get; set => SetProperty(ref field, value); }

    public string LogCacheSize { get; set => SetProperty(ref field, value); } = "0.00 KB";

    public string ImageCacheSize { get; set => SetProperty(ref field, value); } = "0.00 KB";

    public string WebCacheSize { get; set => SetProperty(ref field, value); } = "0.00 KB";

    public string GameCacheSize { get; set => SetProperty(ref field, value); } = "0.00 KB";

    public string LauncherBackgroundSize { get; set => SetProperty(ref field, value); } = "0.00 KB";


    /// <summary>
    /// 更新缓存大小
    /// </summary>
    /// <returns></returns>
    private async Task UpdateCacheSizeAsync()
    {
        try
        {
            var local = AppConfig.CacheFolder;
            LogCacheSize = await GetFolderSizeStringAsync(Path.Combine(local, "log"));
            ImageCacheSize = await GetFolderSizeStringAsync(Path.Combine(local, "cache"));
            WebCacheSize = await GetFolderSizeStringAsync(Path.Combine(local, "webview"));
            GameCacheSize = await GetFolderSizeStringAsync(Path.Combine(local, "game"));
            LauncherBackgroundSize = await GetFolderSizeStringAsync(Path.Combine(local, "bg"));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Update cache size");
        }
    }



    private static async Task<string> GetFolderSizeStringAsync(string folder) => await Task.Run(() =>
    {
        if (Directory.Exists(folder))
        {
            double size = Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Sum(file => new FileInfo(file).Length);
            if (size < (1 << 20))
            {
                return $"{size / (1 << 10):F2} KB";
            }
            else
            {
                return $"{size / (1 << 20):F2} MB";
            }
        }
        else
        {
            return "0.00 KB";
        }
    });



    /// <summary>
    /// 清除缓存
    /// </summary>
    /// <returns></returns>
    [RelayCommand]
    private async Task ClearCacheAsync()
    {
        try
        {
            var local = AppConfig.CacheFolder;
            await DeleteFolderAsync(Path.Combine(local, "log"));
            await DeleteFolderAsync(Path.Combine(local, "crash"));
            await DeleteFolderAsync(Path.Combine(local, "cache"));
            await DeleteFolderAsync(Path.Combine(local, "webview"));
            await DeleteFolderAsync(Path.Combine(local, "update"));
            await DeleteFolderAsync(Path.Combine(local, "game"));
            await ClearUpLauncherBackgroundFileAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Clear cache");
        }
        await UpdateCacheSizeAsync();
    }



    private async Task DeleteFolderAsync(string folder) => await Task.Run(() =>
    {
        if (Directory.Exists(folder))
        {
            try
            {
                Directory.Delete(folder, true);
                Directory.CreateDirectory(folder);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Delete folder '{folder}'", folder);
            }
        }
    });



    private async Task ClearUpLauncherBackgroundFileAsync()
    {
        if (!ClearLauncherBackground)
        {
            return;
        }
        string bg = Path.Combine(AppConfig.CacheFolder, "bg");
        if (Directory.Exists(bg))
        {
            try
            {
                string[] files = Directory.GetFiles(bg);
                foreach (var file in files)
                {

                    string name = Path.GetFileNameWithoutExtension(file);
                    if (Regex.IsMatch(name, @"^[a-fA-F0-9]{32}_\d+$"))
                    {
                        try
                        {
                            // 视频文件在播放时会被占用
                            File.Delete(file);
                        }
                        catch { }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Clear up launcher background file");
            }
        }
    }


    #endregion



}

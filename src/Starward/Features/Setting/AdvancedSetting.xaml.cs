using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Win32;
using Starward.Features.Database;
using Starward.GameInstall;
using Starward.Helpers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Vanara.PInvoke;
using Windows.System;


namespace Starward.Features.Setting;

public sealed partial class AdvancedSetting : PageBase
{

    private readonly ILogger<AdvancedSetting> _logger = AppConfig.GetLogger<AdvancedSetting>();


    public AdvancedSetting()
    {
        this.InitializeComponent();
    }



    #region 转为安装版


    public bool ShowPortableMigration => AppConfig.IsPortable && !AppConfig.IsAppInRemovableStorage;

    public string MigrationTargetFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Starward");

    public string? MigrationStatusText { get; set => SetProperty(ref field, value); }

    public string? MigrationErrorText { get; set => SetProperty(ref field, value); }

    private bool _migrateFinished;


    [RelayCommand]
    private async Task ConvertToInstalledAsync()
    {
        try
        {
            if (_migrateFinished)
            {
                await ShowMigrationCompletedDialogAsync();
                return;
            }

            MigrationErrorText = null;
            string targetFolder = MigrationTargetFolder;
            string targetDatabase = Path.Join(targetFolder, "StarwardDatabase.db");
            string targetGameFile = Path.Join(targetFolder, "GameFile.db");
            if (File.Exists(targetDatabase) || File.Exists(targetGameFile))
            {
                await new ContentDialog
                {
                    Title = Lang.AdvancedSetting_CannotMigrate,
                    Content = Lang.AdvancedSetting_TheDatabaseFileAlreadyExistsInTheTargetFolder,
                    CloseButtonText = Lang.DownloadGamePage_Close,
                    DefaultButton = ContentDialogButton.Close,
                    XamlRoot = this.XamlRoot,
                }.ShowAsync();
                return;
            }

            string? userDataFolder = AppConfig.UserDataFolder;
            if (!Directory.Exists(userDataFolder))
            {
                MigrationErrorText = Lang.AdvancedSetting_UserDataFolderNotExists;
                return;
            }
            Directory.CreateDirectory(targetFolder);
            MigrationStatusText = Lang.AdvancedSetting_MigratingDatabase;
            await Task.Run(() => BackupDatabases(userDataFolder, targetFolder), UnloadCancellationToken);
            UnloadCancellationToken.ThrowIfCancellationRequested();
            int count = 2;

            MigrationStatusText = Lang.AdvancedSetting_MigratingFiles;
            await Task.Run(() =>
            {
                List<MigrationFile> files = BuildFileList(userDataFolder, targetFolder);
                foreach (MigrationFile file in files)
                {
                    UnloadCancellationToken.ThrowIfCancellationRequested();
                    if (!File.Exists(file.Target))
                    {
                        if (Path.GetDirectoryName(file.Target) is string folder)
                        {
                            Directory.CreateDirectory(folder);
                        }
                    }
                    if (!(file.PreferHardLink && Kernel32.CreateHardLink(file.Target, file.Source)))
                    {
                        File.Copy(file.Source, file.Target);
                    }
                    count++;
                }
            }, UnloadCancellationToken);

            WriteInstalledConfiguration(targetFolder);

            MigrationStatusText = string.Format(Lang.AdvancedSetting_Migrate0FilesSuccessfully, count);
            _migrateFinished = true;
            await ShowMigrationCompletedDialogAsync();
        }
        catch (OperationCanceledException)
        {
            InAppToast.MainWindow?.Information(Lang.AdvancedSetting_MigrationCancelled);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Migrate portable to install.");
            MigrationStatusText = null;
            MigrationErrorText = Lang.AdvancedSetting_MigrateFailed + Environment.NewLine + ex.Message;
        }
    }


    private async Task ShowMigrationCompletedDialogAsync()
    {
        var dialog = new ContentDialog
        {
            Title = Lang.AdvancedSetting_MigrateFinished,
            Content = Lang.AdvancedSetting_PleaseDownloadTheInstallationPackageFromTheProjectHomepageAndRunIt,
            PrimaryButtonText = Lang.AdvancedSetting_OpenHomepage,
            CloseButtonText = Lang.AdvancedSetting_Latter,
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = this.XamlRoot,
        };
        if (await dialog.ShowAsync() is ContentDialogResult.Primary)
        {
            await Launcher.LaunchUriAsync(new Uri("https://starward.scighost.com"));
        }
    }


    private static void BackupDatabases(string userDataFolder, string targetFolder)
    {
        if (File.Exists(Path.Combine(userDataFolder, "StarwardDatabase.db")))
        {
            DatabaseService.BackupDatabase(Path.Combine(targetFolder, "StarwardDatabase.db"));
        }
        if (File.Exists(Path.Combine(userDataFolder, "GameFile.db")))
        {
            GameFileDatabase.BackupDatabase(Path.Combine(targetFolder, "GameFile.db"));
        }
    }


    private static List<MigrationFile> BuildFileList(string sourceRoot, string targetRoot)
    {
        List<MigrationFile> files = [];
        AddDirectoryFiles(sourceRoot, targetRoot, "image", false, files);
        AddDirectoryFiles(sourceRoot, targetRoot, "DatabaseBackup", false, files);

        bool screenshotsHardLink = CanUseHardLink(Path.Combine(sourceRoot, "Screenshots"), Path.Combine(targetRoot, "Screenshots"));
        bool backgroundHardLink = CanUseHardLink(Path.Combine(sourceRoot, "bg"), Path.Combine(targetRoot, "bg"));
        AddDirectoryFiles(sourceRoot, targetRoot, "Screenshots", screenshotsHardLink, files);
        AddDirectoryFiles(sourceRoot, targetRoot, "bg", backgroundHardLink, files);
        return files;
    }


    private static void AddDirectoryFiles(string sourceRoot, string targetRoot, string folderName, bool preferHardLink, List<MigrationFile> files)
    {
        string sourceFolder = Path.Combine(sourceRoot, folderName);
        if (!Directory.Exists(sourceFolder))
        {
            return;
        }
        string targetFolder = Path.Combine(targetRoot, folderName);
        Directory.CreateDirectory(targetFolder);
        foreach (string sourceDirectory in Directory.EnumerateDirectories(sourceFolder, "*", SearchOption.AllDirectories))
        {
            string relativePath = Path.GetRelativePath(sourceFolder, sourceDirectory);
            Directory.CreateDirectory(Path.Combine(targetFolder, relativePath));
        }
        foreach (string sourceFile in Directory.EnumerateFiles(sourceFolder, "*", SearchOption.AllDirectories))
        {
            string relativePath = Path.GetRelativePath(sourceFolder, sourceFile);
            files.Add(new MigrationFile(sourceFile, Path.Combine(targetFolder, relativePath), preferHardLink));
        }
    }


    private static bool CanUseHardLink(string sourceFolder, string targetFolder)
    {
        try
        {
            string? sourceRoot = Path.GetPathRoot(Path.GetFullPath(sourceFolder));
            string? targetRoot = Path.GetPathRoot(Path.GetFullPath(targetFolder));
            if (string.IsNullOrWhiteSpace(sourceRoot) || string.IsNullOrWhiteSpace(targetRoot))
            {
                return false;
            }
            if (!string.Equals(sourceRoot, targetRoot, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
            string format = new DriveInfo(targetRoot!).DriveFormat;
            return format.Equals("NTFS", StringComparison.OrdinalIgnoreCase)
                || format.Equals("ReFS", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }


    private static void WriteInstalledConfiguration(string userDataFolder)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(@"Software\Starward");
        key.SetValue("UserDataFolder", Path.GetFullPath(userDataFolder), RegistryValueKind.String);
        if (!string.IsNullOrWhiteSpace(AppConfig.Language))
        {
            key.SetValue("Language", AppConfig.Language, RegistryValueKind.String);
        }
        else
        {
            key.DeleteValue("Language", false);
        }
    }


    private sealed record MigrationFile(string Source, string Target, bool PreferHardLink);


    #endregion



}

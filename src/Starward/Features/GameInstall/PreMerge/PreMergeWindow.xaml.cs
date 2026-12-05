using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Starward.Core;
using Starward.Core.HoYoPlay;
using Starward.Core.Passport;
using Starward.Features.GameLauncher;
using Starward.Features.GameSelector;
using Starward.GameInstall;
using Starward.GameInstall.Model;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.GameInstall.PreMerge;


[INotifyPropertyChanged]
public sealed partial class PreMergeWindow : WindowBase
{

    private readonly ILogger<PreMergeWindow> _logger = AppConfig.GetLogger<PreMergeWindow>();

    private readonly HoYoPlayService _hoYoPlayService = AppConfig.GetService<HoYoPlayService>();

    private readonly PreMergeService _service = new();

    private readonly CancellationTokenSource _windowCancellation = new();

    private string? _taskGameId;

    private bool _allowClose;

    private bool _closeDialogOpen;


    public PreMergeWindow()
    {
        this.InitializeComponent();
        InitializeWindow();
        _service.ProgressChanged += OnProgressChanged;
        AppWindow.Closing += AppWindow_Closing;
    }



    private void InitializeWindow()
    {
        AppWindow.TitleBar.ExtendsContentIntoTitleBar = true;
        Title = Lang.ToolboxSetting_GameInstallExtern;
        RootGrid.RequestedTheme = ShouldAppsUseDarkMode() ? ElementTheme.Dark : ElementTheme.Light;
        SystemBackdrop = new DesktopAcrylicBackdrop();
        AdaptTitleBarButtonColorToActuallTheme();
        SetIcon();
        CenterInScreen(720, 480);
    }



    public ObservableCollection<PreMergeGameItem> Games { get; } = new();

    public bool IsLoading
    {
        get => field;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(IsEmpty));
                OnPropertyChanged(nameof(ShowSetup));
            }
        }
    }

    public bool IsEmpty => !IsLoading && Games.Count == 0;

    public PreMergeGameItem? SelectedGame
    {
        get => field;
        set
        {
            if (SetProperty(ref field, value))
            {
                if (!IsTaskActive && !IsStarting)
                {
                    CurrentTask = null;
                    _taskGameId = null;
                    ErrorMessage = null;
                }
                OnPropertyChanged(nameof(HasSelectedGame));
                OnPropertyChanged(nameof(SelectedInstalledVersion));
                OnPropertyChanged(nameof(SelectedPredownloadVersion));
                OnPropertyChanged(nameof(ShowSetup));
                OnPropertyChanged(nameof(CanStartMerge));
            }
        }
    }

    public bool HasSelectedGame => SelectedGame is not null;

    public string? SelectedInstalledVersion => SelectedGame?.InstalledVersion;

    public string? SelectedPredownloadVersion => SelectedGame?.PredownloadVersion;

    public string? ErrorMessage { get => field; set { if (SetProperty(ref field, value)) { OnPropertyChanged(nameof(HasError)); } } }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public GameInstallProgress? CurrentTask
    {
        get => field;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(IsTaskActive));
                OnPropertyChanged(nameof(ShowSetup));
                OnPropertyChanged(nameof(ShowProgress));
                OnPropertyChanged(nameof(ShowCompleted));
                OnPropertyChanged(nameof(CanSelectGame));
                OnPropertyChanged(nameof(CanStartMerge));
                OnPropertyChanged(nameof(StartMergeText));
                UpdateTaskProperties();
            }
        }
    }

    public bool IsTaskActive => CurrentTask is { State: RunnerState.Running or RunnerState.Paused or RunnerState.Queue };

    public bool IsStarting
    {
        get => field;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(ShowSetup));
                OnPropertyChanged(nameof(ShowProgress));
                OnPropertyChanged(nameof(CanSelectGame));
                OnPropertyChanged(nameof(CanStartMerge));
                if (value)
                {
                    ProgressPhaseText = Lang.DownloadGamePage_Preparing;
                    ProgressPercent = 0;
                    IsProgressIndeterminate = true;
                    ProgressPercentText = null;
                    ProgressBytesText = null;
                    ProgressSpeedText = null;
                    ProgressRemainText = null;
                }
            }
        }
    }

    public bool ShowSetup => HasSelectedGame && !IsLoading && !IsStarting && !IsTaskActive && CurrentTask?.State is not RunnerState.Finish;

    public bool ShowProgress => IsStarting || IsTaskActive;

    public bool ShowCompleted => CurrentTask?.State is RunnerState.Finish;

    public bool CanSelectGame => !IsStarting && !IsTaskActive;

    public bool CanStartMerge => SelectedGame is not null && !IsStarting && !IsTaskActive && CurrentTask?.State is not RunnerState.Finish;

    public string StartMergeText => CurrentTask?.State is RunnerState.Error or RunnerState.Stop ? Lang.Common_Restart : Lang.PreMergeWindow_StartMerge;

    public string? ProgressPhaseText { get => field; set => SetProperty(ref field, value); }

    public double ProgressPercent { get => field; set => SetProperty(ref field, value); }

    public bool IsProgressIndeterminate { get => field; set => SetProperty(ref field, value); }

    public string? ProgressPercentText { get => field; set => SetProperty(ref field, value); }

    public string? ProgressBytesText { get => field; set => SetProperty(ref field, value); }

    public string? ProgressSpeedText { get => field; set => SetProperty(ref field, value); }

    public string? ProgressRemainText { get => field; set => SetProperty(ref field, value); }

    public bool CanPause => CurrentTask?.State is RunnerState.Running;

    public bool CanResume => CurrentTask?.State is RunnerState.Paused or RunnerState.Queue;

    public bool CanStop => CurrentTask is { State: RunnerState.Running or RunnerState.Paused or RunnerState.Queue };

    public bool CanOpenFolder => CurrentTask is not null;


    private async void RootGrid_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await LoadGamesAsync(_windowCancellation.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            _logger.LogError(ex, "Load games.");
        }
    }



    private void RootGrid_Unloaded(object sender, RoutedEventArgs e)
    {
        try
        {
            RootGrid.Loaded -= RootGrid_Loaded;
            RootGrid.Unloaded -= RootGrid_Unloaded;
            _windowCancellation.Cancel();
            _service.ProgressChanged -= OnProgressChanged;
            _service.Dispose();
            _windowCancellation.Dispose();
        }
        catch { }
    }



    private async Task LoadGamesAsync(CancellationToken cancellation)
    {
        IsLoading = true;
        SelectedGame = null;
        Games.Clear();
        try
        {
            foreach (LauncherConfigModel launcher in LauncherConfigModel.GetEnabled())
            {
                try
                {
                    List<GameInfo> infos = await _hoYoPlayService.GetGameInfosAsync(launcher.ToLauncherConfig(), cancellation);
                    foreach (GameInfo info in infos)
                    {
                        if (info.GameServerConfigs?.Count > 0)
                        {
                            foreach (GameServerConfig server in info.GameServerConfigs)
                            {
                                await AddGameAsync(launcher, info, new GameId { Id = server.GameId, GameBiz = info.GameBiz }, server.I18nName ?? info.Display?.Name, cancellation);
                            }
                        }
                        else
                        {
                            await AddGameAsync(launcher, info, new GameId { Id = info.Id, GameBiz = info.GameBiz }, info.Display?.Name, cancellation);
                        }
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Load games of launcher {launcher}.", launcher.Id);
                }
            }
        }
        finally
        {
            IsLoading = false;
        }

        SelectedGame = Games.FirstOrDefault();
    }



    private async Task AddGameAsync(LauncherConfigModel launcher, GameInfo info, GameId gameId, string? name, CancellationToken cancellation)
    {
        try
        {
            GameConfig? config = await _hoYoPlayService.GetGameConfigAsync(gameId, cancellation);
            if (config?.DefaultDownloadMode is not DownloadMode.DOWNLOAD_MODE_CHUNK)
            {
                return;
            }

            string? installPath = GameLauncherService.GetGameInstallPath(gameId);
            if (string.IsNullOrWhiteSpace(installPath) || !Directory.Exists(installPath))
            {
                return;
            }

            GameConfigIni? configIni = await GameConfigService.GetGameConfigIniAsync(installPath, cancellation);
            string? installedVersion = configIni?.GameVersion?.ToString();
            if (string.IsNullOrWhiteSpace(installedVersion))
            {
                return;
            }

            GameBranch? branch = await _hoYoPlayService.GetGameBranchAsync(gameId, cancellation);
            string? predownloadVersion = branch?.PreDownload?.Tag;
            if (string.IsNullOrWhiteSpace(predownloadVersion))
            {
                return;
            }

            Games.Add(new PreMergeGameItem
            {
                GameId = gameId,
                LauncherConfig = launcher.ToLauncherConfig(),
                Name = string.IsNullOrWhiteSpace(name) ? gameId.GameBiz.Value : name,
                Icon = info.Display?.Icon?.Url ?? info.Display?.Thumbnail?.Url,
                LauncherName = launcher.Name,
                LauncherIcon = launcher.SmallIcon,
                InstallPath = installPath,
                InstalledVersion = installedVersion,
                PredownloadVersion = predownloadVersion,
            });
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Add game {game}.", gameId);
        }
    }



    private async void Button_StartMerge_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (SelectedGame is null || IsTaskActive || IsStarting)
            {
                return;
            }
            string? targetVersion = SelectedGame.PredownloadVersion;
            if (string.IsNullOrWhiteSpace(targetVersion))
            {
                ErrorMessage = Lang.PreMergeWindow_PredownloadNotAvailable;
                return;
            }
            GameInstallMergeMode mergeMode = RadioButtons_MergeMode.SelectedIndex == 1 ? GameInstallMergeMode.NewFilesOnly : GameInstallMergeMode.FullVersion;
            GameInstallRequestDTO request = CreateRequest(SelectedGame.InstallPath, mergeMode);
            await StartTaskAsync(request);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            _logger.LogError(ex, "Start predownload merge.");
        }
    }



    private GameInstallRequestDTO CreateRequest(string installPath, GameInstallMergeMode mergeMode)
    {
        PreMergeGameItem game = SelectedGame!;
        GameInstallRequestDTO request = new()
        {
            GameId = new GameIdDTO
            {
                Region = (int)game.LauncherConfig.Region,
                LauncherId = game.LauncherConfig.Id,
                Channel = game.LauncherConfig.Channel,
                SubChannel = game.LauncherConfig.SubChannel,
                IsBeta = game.LauncherConfig.IsBeta,
                GameBiz = game.GameId.GameBiz.Value,
                GameId = game.GameId.Id,
            },
            InstallPath = installPath,
            Operation = (int)GameInstallOperation.PreMerge,
            AudioLanguage = (int)AudioLanguage.None,
            MergeMode = (int)mergeMode,
        };
        if (game.LauncherConfig.IsBeta && _hoYoPlayService.PassportUserInfo is PassportUserInfo passport)
        {
            request.Passport = new PassportUserInfoDTO
            {
                Aid = passport.Aid,
                Mid = passport.Mid,
                Stoken = passport.Stoken,
            };
        }
        return request;
    }



    private async Task StartTaskAsync(GameInstallRequestDTO request)
    {
        ErrorMessage = null;
        _taskGameId = request.GameId.GameId;
        CurrentTask = null;
        IsStarting = true;
        try
        {
            GameInstallProgress? task = await _service.StartTaskAsync(request, _windowCancellation.Token);
            if (task is null)
            {
                ErrorMessage = Lang.RPCServiceExitedUnexpectedly;
                return;
            }
            CurrentTask = task;
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            _logger.LogError(ex, "Start predownload merge task.");
            try
            {
                await _service.StopTaskAsync(request.GameId.GameId, CancellationToken.None);
            }
            catch (Exception stopEx)
            {
                _logger.LogWarning(stopEx, "Stop predownload merge task after start failure.");
            }
        }
        finally
        {
            IsStarting = false;
        }
    }



    private void OnProgressChanged(object? sender, GameInstallProgress task)
    {
        if (task.Operation is not GameInstallOperation.PreMerge || task.GameId.Id != _taskGameId)
        {
            return;
        }
        DispatcherQueue.TryEnqueue(() =>
        {
            CurrentTask = task;
            if (!string.IsNullOrWhiteSpace(task.ErrorMessage))
            {
                ErrorMessage = task.ErrorMessage;
            }
        });
    }



    private void UpdateTaskProperties()
    {
        GameInstallProgress? task = CurrentTask;
        if (task is null)
        {
            ProgressPhaseText = null;
            ProgressPercent = 0;
            IsProgressIndeterminate = true;
            ProgressPercentText = null;
            ProgressBytesText = null;
            ProgressSpeedText = null;
            ProgressRemainText = null;
        }
        else
        {
            ProgressPhaseText = GameInstallProgressDisplay.GetOperationPhaseText(task);
            bool hasPercent = GameInstallProgressDisplay.TryGetPercent(task, out double percent);
            IsProgressIndeterminate = !hasPercent;
            ProgressPercent = hasPercent ? percent : 0;
            ProgressPercentText = hasPercent ? GameInstallProgressDisplay.ToPercentText(percent) : null;
            ProgressBytesText = task.ProgressDisplay.HasFlag(ProgressDisplay.StorageBytes)
                ? GameInstallProgressDisplay.ToBytesText(task.StorageFinishedBytes, task.StorageTotalBytes)
                : GameInstallProgressDisplay.ToBytesText(task.NetworkFinishedBytes, task.NetworkTotalBytes);
            ProgressSpeedText = GameInstallProgressDisplay.ToSpeedText(task.NetworkDownloadSpeed);
            ProgressRemainText = GameInstallProgressDisplay.ToRemainTimeText(task.RemainTimeSeconds);
        }
        OnPropertyChanged(nameof(CanPause));
        OnPropertyChanged(nameof(CanResume));
        OnPropertyChanged(nameof(CanStop));
        OnPropertyChanged(nameof(CanOpenFolder));
    }



    private async void Button_Pause_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (CurrentTask is null)
            {
                return;
            }
            CurrentTask = await _service.PauseTaskAsync(CurrentTask, _windowCancellation.Token);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            _logger.LogError(ex, "Pause task.");
        }
    }



    private async void Button_Resume_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (CurrentTask is null)
            {
                return;
            }
            CurrentTask = await _service.ContinueTaskAsync(CurrentTask, _windowCancellation.Token);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            _logger.LogError(ex, "Resume task.");
        }
    }



    private async void Button_Stop_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (CurrentTask is null)
            {
                return;
            }
            CurrentTask = await _service.StopTaskAsync(CurrentTask, _windowCancellation.Token);
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            _logger.LogError(ex, "Stop task.");
        }
    }



    private void Button_OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string? installPath = CurrentTask?.InstallPath ?? SelectedGame?.InstallPath;
            string? path = installPath is null ? null : Path.Join(installPath, "staging");
            if (Directory.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Open target folder.");
        }
    }



    private async void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_allowClose || (!IsTaskActive && !IsStarting))
        {
            return;
        }
        args.Cancel = true;
        if (_closeDialogOpen)
        {
            return;
        }
        _closeDialogOpen = true;
        try
        {
            ContentDialog dialog = new()
            {
                XamlRoot = RootGrid.XamlRoot,
                Title = Lang.PreMergeWindow_CloseConfirmTitle,
                Content = Lang.PreMergeWindow_CloseConfirmContent,
                PrimaryButtonText = Lang.PreMergeWindow_CloseConfirmPrimary,
                SecondaryButtonText = Lang.Common_Cancel,
                DefaultButton = ContentDialogButton.Secondary,
            };
            ContentDialogResult result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Primary)
            {
                _windowCancellation.Cancel();
                try
                {
                    if (CurrentTask is not null)
                    {
                        await _service.StopTaskAsync(CurrentTask, CancellationToken.None);
                    }
                    else if (!string.IsNullOrWhiteSpace(_taskGameId))
                    {
                        await _service.StopTaskAsync(_taskGameId, CancellationToken.None);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Stop task before closing window.");
                }
                _allowClose = true;
                Close();
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Confirm closing window.");
        }
        finally
        {
            _closeDialogOpen = false;
        }
    }


}

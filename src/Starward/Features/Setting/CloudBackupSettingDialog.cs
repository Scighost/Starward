using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.AppLifecycle;
using Starward.Features.Database.CloudBackup;
using Starward.Helpers;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

namespace Starward.Features.Setting;

/// <summary>
/// WinUI 3 Fluent configuration and restore dialog for Cloud Backup.
/// Supports enabling multiple destinations simultaneously (Local/OneDrive, WebDAV, S3),
/// preset or custom periodic auto-backup schedules, and granular gallery screenshot sync sources.
/// </summary>
internal sealed class CloudBackupSettingDialog : ContentDialog
{
    private readonly CloudBackupService _service;
    private readonly CloudBackupSettings _initialSettings;
    private readonly CloudBackupSecrets _initialSecrets;

    // Channel expanders & toggles
    private readonly ToggleSwitch _localToggle;
    private readonly Expander _localExpander;
    private readonly TextBox _localFolderBox;
    private readonly Button _testLocalBtn;

    private readonly ToggleSwitch _webDavToggle;
    private readonly Expander _webDavExpander;
    private readonly TextBox _webDavEndpointBox;
    private readonly TextBox _webDavUserBox;
    private readonly PasswordBox _webDavPasswordBox;
    private readonly TextBox _webDavPathBox;
    private readonly CheckBox _webDavAllowHttpCheck;
    private readonly Button _testWebDavBtn;

    private readonly ToggleSwitch _s3Toggle;
    private readonly Expander _s3Expander;
    private readonly TextBox _s3EndpointBox;
    private readonly TextBox _s3RegionBox;
    private readonly TextBox _s3BucketBox;
    private readonly TextBox _s3PrefixBox;
    private readonly TextBox _s3AccessKeyBox;
    private readonly PasswordBox _s3SecretKeyBox;
    private readonly CheckBox _s3PathStyleCheck;
    private readonly CheckBox _s3AllowHttpCheck;
    private readonly Button _testS3Btn;

    // Automation & screenshot card
    private readonly Border _automationCard;
    private readonly ComboBox _autoBackupScheduleCombo;
    private readonly NumberBox _customDaysBox;
    private readonly CheckBox _autoBackupCheck;
    private readonly CheckBox _syncScreenshotsCheck;
    private readonly StackPanel _screenshotSourcesPanel;
    private readonly CheckBox _syncDefaultScreenshotsCheck;
    private readonly CheckBox _syncGameScreenshotsCheck;
    private readonly CheckBox _syncExternalScreenshotsCheck;

    // Advanced / security collapsible expander
    private readonly Expander _advancedExpander;
    private readonly TextBlock _advancedHeaderSummary;
    private readonly PasswordBox _archivePasswordBox;
    private readonly CheckBox _clearArchivePasswordCheck;
    private readonly NumberBox _retentionBox;

    // Views & actions
    private readonly StackPanel _configView;
    private readonly StackPanel _historyView;
    private readonly ComboBox _historyProviderCombo;
    private readonly StackPanel _historyListPanel;
    private readonly TextBlock _historyStatusText;
    private readonly Border _restoreConfirmBar;
    private readonly TextBlock _restoreConfirmText;
    private readonly PasswordBox _restorePasswordBox;
    private readonly Button _restoreConfirmBtn;
    private readonly Button _testAllButton;
    private readonly Button _historyToggleButton;
    private readonly ProgressRing _busyRing;
    private readonly TextBlock _statusText;

    private CloudBackupItem? _pendingRestoreItem;
    private bool _pendingDeleteMode;
    private bool _isBusy;
    private bool _suppressHistoryReload;

    public bool SettingsSaved { get; private set; }

    public CloudBackupSettingDialog(CloudBackupService service)
    {
        _service = service;
        _initialSettings = service.LoadSettings();
        service.TryLoadSecrets(out _initialSecrets, out string? secretLoadWarning);

        Title = Lang.CloudBackup_Settings;
        PrimaryButtonText = Lang.CloudBackup_Save;
        CloseButtonText = Lang.CloudBackup_Close;
        DefaultButton = ContentDialogButton.Primary;
        PrimaryButtonClick += CloudBackupSettingDialog_PrimaryButtonClick;

        // ------------------------------------------------------------------
        // Section 1: Multi-channel destination cards (progressive disclosure)
        // ------------------------------------------------------------------
        var channelsTitle = new TextBlock
        {
            Text = Lang.CloudBackup_Destinations,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
        };

        // 1A. Local / synced folder (OneDrive / Dropbox / NAS)
        _localFolderBox = new TextBox
        {
            Header = Lang.CloudBackup_Folder,
            PlaceholderText = Lang.CloudBackup_FolderExample,
            Text = _initialSettings.LocalFolderPath,
        };
        var pickFolderBtn = new Button { Content = Lang.CloudBackup_Browse };
        pickFolderBtn.Click += async (_, _) =>
        {
            try
            {
                string? folder = await FileDialogHelper.PickFolderAsync(this.XamlRoot);
                if (!string.IsNullOrWhiteSpace(folder))
                {
                    _localFolderBox.Text = folder;
                }
            }
            catch { }
        };
        var oneDriveBtn = new Button { Content = Lang.CloudBackup_DetectOneDrive };
        oneDriveBtn.Click += (_, _) =>
        {
            string? detected = LocalFolderBackupProvider.TryDetectOneDriveFolder();
            if (!string.IsNullOrWhiteSpace(detected))
            {
                _localFolderBox.Text = detected;
                ShowStatus(string.Format(Lang.CloudBackup_OneDriveFound, detected));
            }
            else
            {
                ShowStatus(Lang.CloudBackup_OneDriveMissing);
            }
        };
        _testLocalBtn = new Button { Content = Lang.CloudBackup_Test };
        _testLocalBtn.Click += async (_, _) => await TestSingleChannelAsync(CloudBackupProviderType.LocalFolder);

        var localBtnRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        localBtnRow.Children.Add(pickFolderBtn);
        localBtnRow.Children.Add(oneDriveBtn);
        localBtnRow.Children.Add(_testLocalBtn);

        var localBody = new StackPanel { Spacing = 8 };
        localBody.Children.Add(_localFolderBox);
        localBody.Children.Add(localBtnRow);

        (_localExpander, _localToggle) = CreateChannelExpander(
            Lang.CloudBackup_FolderChannel,
            Lang.CloudBackup_FolderExamples,
            _initialSettings.EnableLocalFolder,
            localBody);

        // 1B. WebDAV
        _webDavEndpointBox = new TextBox
        {
            Header = Lang.CloudBackup_WebDavAddress,
            PlaceholderText = Lang.CloudBackup_WebDavExample,
            Text = _initialSettings.WebDavEndpoint,
        };
        _webDavUserBox = new TextBox
        {
            Header = Lang.CloudBackup_Username,
            PlaceholderText = Lang.CloudBackup_UsernameHint,
            Text = _initialSettings.WebDavUsername,
        };
        _webDavPasswordBox = new PasswordBox
        {
            Header = Lang.CloudBackup_Password,
            PlaceholderText = string.IsNullOrEmpty(_initialSecrets.WebDavPassword)
                ? Lang.CloudBackup_PasswordHint
                : Lang.CloudBackup_SecretSaved,
        };
        _webDavPathBox = new TextBox
        {
            Header = Lang.CloudBackup_Subfolder,
            PlaceholderText = "StarwardBackup",
            Text = string.IsNullOrWhiteSpace(_initialSettings.WebDavRemotePath) ? "StarwardBackup" : _initialSettings.WebDavRemotePath,
        };
        _webDavAllowHttpCheck = new CheckBox
        {
            Content = Lang.CloudBackup_WebDavHttp,
            IsChecked = _initialSettings.WebDavAllowInsecureHttp,
        };
        _testWebDavBtn = new Button { Content = Lang.CloudBackup_WebDavTest };
        _testWebDavBtn.Click += async (_, _) => await TestSingleChannelAsync(CloudBackupProviderType.WebDav);

        var webDavBody = new StackPanel { Spacing = 8 };
        webDavBody.Children.Add(_webDavEndpointBox);
        webDavBody.Children.Add(_webDavUserBox);
        webDavBody.Children.Add(_webDavPasswordBox);
        webDavBody.Children.Add(_webDavPathBox);
        webDavBody.Children.Add(_webDavAllowHttpCheck);
        webDavBody.Children.Add(_testWebDavBtn);

        (_webDavExpander, _webDavToggle) = CreateChannelExpander(
            "WebDAV",
            Lang.CloudBackup_WebDavExamples,
            _initialSettings.EnableWebDav,
            webDavBody);

        // 1C. S3-compatible object storage
        _s3EndpointBox = new TextBox
        {
            Header = Lang.CloudBackup_Endpoint,
            PlaceholderText = Lang.CloudBackup_EndpointHint,
            Text = _initialSettings.S3Endpoint,
        };
        _s3RegionBox = new TextBox
        {
            Header = Lang.CloudBackup_Region,
            PlaceholderText = "auto / us-east-1",
            Text = string.IsNullOrWhiteSpace(_initialSettings.S3Region) ? "auto" : _initialSettings.S3Region,
        };
        _s3BucketBox = new TextBox
        {
            Header = Lang.CloudBackup_Bucket,
            PlaceholderText = "my-starward-backup",
            Text = _initialSettings.S3Bucket,
        };
        _s3PrefixBox = new TextBox
        {
            Header = Lang.CloudBackup_Prefix,
            PlaceholderText = "StarwardBackup",
            Text = _initialSettings.S3Prefix,
        };
        _s3AccessKeyBox = new TextBox
        {
            Header = Lang.CloudBackup_AccessKey,
            Text = _initialSettings.S3AccessKeyId,
        };
        _s3SecretKeyBox = new PasswordBox
        {
            Header = Lang.CloudBackup_SecretKey,
            PlaceholderText = string.IsNullOrEmpty(_initialSecrets.S3SecretAccessKey)
                ? Lang.CloudBackup_SecretKeyHint
                : Lang.CloudBackup_SecretSaved,
        };
        _s3PathStyleCheck = new CheckBox
        {
            Content = Lang.CloudBackup_PathStyle,
            IsChecked = _initialSettings.S3ForcePathStyle,
        };
        _s3AllowHttpCheck = new CheckBox
        {
            Content = Lang.CloudBackup_S3Http,
            IsChecked = _initialSettings.S3AllowInsecureHttp,
        };
        _testS3Btn = new Button { Content = Lang.CloudBackup_S3Test };
        _testS3Btn.Click += async (_, _) => await TestSingleChannelAsync(CloudBackupProviderType.S3);

        var s3RegionBucketGrid = new Grid { ColumnSpacing = 8 };
        s3RegionBucketGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        s3RegionBucketGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.6, GridUnitType.Star) });
        Grid.SetColumn(_s3RegionBox, 0);
        Grid.SetColumn(_s3BucketBox, 1);
        s3RegionBucketGrid.Children.Add(_s3RegionBox);
        s3RegionBucketGrid.Children.Add(_s3BucketBox);

        var s3Body = new StackPanel { Spacing = 8 };
        s3Body.Children.Add(_s3EndpointBox);
        s3Body.Children.Add(s3RegionBucketGrid);
        s3Body.Children.Add(_s3PrefixBox);
        s3Body.Children.Add(_s3AccessKeyBox);
        s3Body.Children.Add(_s3SecretKeyBox);
        s3Body.Children.Add(_s3PathStyleCheck);
        s3Body.Children.Add(_s3AllowHttpCheck);
        s3Body.Children.Add(_testS3Btn);

        (_s3Expander, _s3Toggle) = CreateChannelExpander(
            Lang.CloudBackup_S3Channel,
            "Cloudflare R2 / AWS S3 / MinIO / OSS / COS",
            _initialSettings.EnableS3,
            s3Body);

        // ------------------------------------------------------------------
        // Section 2: Automation & Screenshot Sync (clean compact card)
        // ------------------------------------------------------------------
        _autoBackupScheduleCombo = new ComboBox
        {
            Header = Lang.CloudBackup_Schedule,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        (CloudBackupSchedule Schedule, string Label)[] schedules =
        [
            (CloudBackupSchedule.Off, Lang.CloudBackup_Off),
            (CloudBackupSchedule.Daily, Lang.CloudBackup_Daily),
            (CloudBackupSchedule.EveryThreeDays, Lang.CloudBackup_ThreeDays),
            (CloudBackupSchedule.Weekly, Lang.CloudBackup_Weekly),
            (CloudBackupSchedule.CustomDays, Lang.CloudBackup_Custom),
        ];
        foreach (var (schedule, label) in schedules)
        {
            var item = new ComboBoxItem { Tag = schedule, Content = label };
            _autoBackupScheduleCombo.Items.Add(item);
            if (schedule == _initialSettings.AutoBackupSchedule)
            {
                _autoBackupScheduleCombo.SelectedItem = item;
            }
        }
        if (_autoBackupScheduleCombo.SelectedItem is null) _autoBackupScheduleCombo.SelectedIndex = 0;

        _customDaysBox = new NumberBox
        {
            Header = Lang.CloudBackup_Days,
            Minimum = 1,
            Maximum = 365,
            Value = Math.Clamp(_initialSettings.CustomScheduleDays, 1, 365),
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
            Width = 128,
            Visibility = _initialSettings.AutoBackupSchedule == CloudBackupSchedule.CustomDays
                ? Visibility.Visible
                : Visibility.Collapsed,
        };
        _autoBackupScheduleCombo.SelectionChanged += (_, _) =>
        {
            _customDaysBox.Visibility = SelectedAutoBackupSchedule == CloudBackupSchedule.CustomDays
                ? Visibility.Visible
                : Visibility.Collapsed;
        };

        var scheduleGrid = new Grid { ColumnSpacing = 8 };
        scheduleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        scheduleGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_autoBackupScheduleCombo, 0);
        Grid.SetColumn(_customDaysBox, 1);
        scheduleGrid.Children.Add(_autoBackupScheduleCombo);
        scheduleGrid.Children.Add(_customDaysBox);

        _autoBackupCheck = new CheckBox
        {
            Content = Lang.CloudBackup_AfterLocal,
            IsChecked = _initialSettings.AutoBackupOnLocalBackup,
        };

        _syncScreenshotsCheck = new CheckBox
        {
            Content = Lang.CloudBackup_UploadScreenshots,
            IsChecked = _initialSettings.SyncScreenshots,
        };
        _syncDefaultScreenshotsCheck = new CheckBox
        {
            Content = Lang.CloudBackup_DefaultFolder,
            IsChecked = _initialSettings.SyncDefaultScreenshots,
            MinWidth = 0,
        };
        _syncGameScreenshotsCheck = new CheckBox
        {
            Content = Lang.CloudBackup_GameFolders,
            IsChecked = _initialSettings.SyncGameScreenshots,
            MinWidth = 0,
        };
        _syncExternalScreenshotsCheck = new CheckBox
        {
            Content = Lang.CloudBackup_ExternalFolders,
            IsChecked = _initialSettings.SyncExternalScreenshots,
            MinWidth = 0,
        };
        var screenshotSourcesRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
        };
        screenshotSourcesRow.Children.Add(_syncDefaultScreenshotsCheck);
        screenshotSourcesRow.Children.Add(_syncGameScreenshotsCheck);
        screenshotSourcesRow.Children.Add(_syncExternalScreenshotsCheck);

        _screenshotSourcesPanel = new StackPanel
        {
            Margin = new Thickness(28, -2, 0, 0),
            Spacing = 2,
            Visibility = _initialSettings.SyncScreenshots ? Visibility.Visible : Visibility.Collapsed,
        };
        _screenshotSourcesPanel.Children.Add(screenshotSourcesRow);
        _syncScreenshotsCheck.Checked += (_, _) => _screenshotSourcesPanel.Visibility = Visibility.Visible;
        _syncScreenshotsCheck.Unchecked += (_, _) => _screenshotSourcesPanel.Visibility = Visibility.Collapsed;

        var automationStack = new StackPanel { Spacing = 8 };
        automationStack.Children.Add(new TextBlock
        {
            Text = Lang.CloudBackup_Automation,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
        });
        automationStack.Children.Add(scheduleGrid);
        automationStack.Children.Add(_autoBackupCheck);
        automationStack.Children.Add(_syncScreenshotsCheck);
        automationStack.Children.Add(_screenshotSourcesPanel);

        _automationCard = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 10, 12, 10),
            BorderThickness = new Thickness(1),
            Background = GetThemeBrush("CardBackgroundFillColorDefaultBrush"),
            BorderBrush = GetThemeBrush("CardStrokeColorDefaultBrush"),
            Child = automationStack,
        };

        // ------------------------------------------------------------------
        // Section 3: Collapsible Advanced / Security Options (uncluttered!)
        // ------------------------------------------------------------------
        _archivePasswordBox = new PasswordBox
        {
            Header = Lang.CloudBackup_ArchivePassword,
            PlaceholderText = string.IsNullOrEmpty(_initialSecrets.ArchivePassword)
                ? Lang.CloudBackup_ArchiveHint
                : Lang.CloudBackup_ArchiveSaved,
        };
        _clearArchivePasswordCheck = new CheckBox
        {
            Content = Lang.CloudBackup_ClearPassword,
            Visibility = string.IsNullOrEmpty(_initialSecrets.ArchivePassword) ? Visibility.Collapsed : Visibility.Visible,
        };
        _retentionBox = new NumberBox
        {
            Header = Lang.CloudBackup_Retention,
            Minimum = 1,
            Maximum = 100,
            Value = Math.Clamp(_initialSettings.RetentionCount, 1, 100),
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
        };
        var securityNote = new TextBlock
        {
            Text = Lang.CloudBackup_Security,
            FontSize = 12,
            Foreground = GetThemeBrush("TextFillColorSecondaryBrush"),
            TextWrapping = TextWrapping.Wrap,
        };

        var advancedBody = new StackPanel { Spacing = 8 };
        advancedBody.Children.Add(_archivePasswordBox);
        advancedBody.Children.Add(_clearArchivePasswordCheck);
        advancedBody.Children.Add(_retentionBox);
        advancedBody.Children.Add(securityNote);

        _advancedHeaderSummary = new TextBlock
        {
            FontSize = 12,
            Foreground = GetThemeBrush("TextFillColorSecondaryBrush"),
        };
        var advancedHeader = new StackPanel { Spacing = 2 };
        advancedHeader.Children.Add(new TextBlock
        {
            Text = Lang.CloudBackup_Advanced,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
        });
        advancedHeader.Children.Add(_advancedHeaderSummary);

        _advancedExpander = new Expander
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            IsExpanded = false,
            Header = advancedHeader,
            Content = advancedBody,
        };

        _retentionBox.ValueChanged += (_, _) => UpdateAdvancedSummary();
        _archivePasswordBox.PasswordChanged += (_, _) => UpdateAdvancedSummary();
        _clearArchivePasswordCheck.Checked += (_, _) => UpdateAdvancedSummary();
        _clearArchivePasswordCheck.Unchecked += (_, _) => UpdateAdvancedSummary();

        // Action row inside dialog
        _testAllButton = new Button { Content = Lang.CloudBackup_TestAll };
        _testAllButton.Click += async (_, _) => await TestAllEnabledChannelsAsync();

        _historyToggleButton = new Button { Content = Lang.CloudBackup_History };
        _historyToggleButton.Click += async (_, _) => await OpenHistoryViewAsync();

        _busyRing = new ProgressRing
        {
            Width = 20,
            Height = 20,
            IsActive = false,
            Visibility = Visibility.Collapsed,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var actionRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 2, 0, 0) };
        actionRow.Children.Add(_testAllButton);
        actionRow.Children.Add(_historyToggleButton);
        actionRow.Children.Add(_busyRing);

        _configView = new StackPanel { Spacing = 10 };
        _configView.Children.Add(channelsTitle);
        _configView.Children.Add(_localExpander);
        _configView.Children.Add(_webDavExpander);
        _configView.Children.Add(_s3Expander);
        _configView.Children.Add(_automationCard);
        _configView.Children.Add(_advancedExpander);
        _configView.Children.Add(actionRow);

        // ------------------------------------------------------------------
        // Inline History / Restore view (with channel switcher)
        // ------------------------------------------------------------------
        var backBtn = new Button { Content = Lang.CloudBackup_Back };
        backBtn.Click += (_, _) => ShowConfigView();

        _historyProviderCombo = new ComboBox { MinWidth = 140 };
        _historyProviderCombo.SelectionChanged += async (_, _) =>
        {
            if (!_suppressHistoryReload && _historyView?.Visibility == Visibility.Visible)
            {
                await LoadRemoteHistoryAsync();
            }
        };

        var refreshBtn = new Button { Content = Lang.CloudBackup_Refresh };
        refreshBtn.Click += async (_, _) => await LoadRemoteHistoryAsync();

        var historyHeader = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        historyHeader.Children.Add(backBtn);
        historyHeader.Children.Add(_historyProviderCombo);
        historyHeader.Children.Add(refreshBtn);

        _historyStatusText = new TextBlock
        {
            FontSize = 12,
            Foreground = GetThemeBrush("TextFillColorSecondaryBrush"),
            TextWrapping = TextWrapping.Wrap,
        };
        _historyListPanel = new StackPanel { Spacing = 8 };

        _restoreConfirmText = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap };
        _restorePasswordBox = new PasswordBox
        {
            Header = Lang.CloudBackup_DecryptPassword,
            PlaceholderText = Lang.CloudBackup_DecryptHint,
            Margin = new Thickness(0, 4, 0, 0),
            Visibility = Visibility.Collapsed,
        };
        _restoreConfirmBtn = new Button { Content = Lang.CloudBackup_Confirm };
        _restoreConfirmBtn.Click += async (_, _) => await ExecutePendingHistoryActionAsync();
        var restoreCancelBtn = new Button { Content = Lang.Common_Cancel };
        restoreCancelBtn.Click += (_, _) => HideRestoreConfirmation();
        var confirmBtns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
        confirmBtns.Children.Add(_restoreConfirmBtn);
        confirmBtns.Children.Add(restoreCancelBtn);
        var confirmStack = new StackPanel { Spacing = 4 };
        confirmStack.Children.Add(_restoreConfirmText);
        confirmStack.Children.Add(_restorePasswordBox);
        confirmStack.Children.Add(confirmBtns);
        _restoreConfirmBar = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 8, 10, 8),
            BorderThickness = new Thickness(1),
            Background = GetThemeBrush("SystemFillColorCautionBackgroundBrush"),
            BorderBrush = GetThemeBrush("SystemFillColorCautionBrush"),
            Visibility = Visibility.Collapsed,
            Child = confirmStack,
        };

        _historyView = new StackPanel { Spacing = 10, Visibility = Visibility.Collapsed };
        _historyView.Children.Add(historyHeader);
        _historyView.Children.Add(_historyStatusText);
        _historyView.Children.Add(_restoreConfirmBar);
        _historyView.Children.Add(_historyListPanel);

        _statusText = new TextBlock
        {
            FontSize = 12,
            Foreground = GetThemeBrush("TextFillColorSecondaryBrush"),
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
        };

        var root = new StackPanel { Spacing = 10, MinWidth = 490 };
        root.Children.Add(_configView);
        root.Children.Add(_historyView);
        root.Children.Add(_statusText);

        Content = new ScrollViewer
        {
            MaxHeight = 540,
            Padding = new Thickness(0, 0, 12, 0),
            Content = root,
        };

        UpdateEnabledState();
        UpdateAdvancedSummary();
        if (!string.IsNullOrWhiteSpace(secretLoadWarning))
        {
            ShowStatus(secretLoadWarning);
        }
    }

    private (Expander Expander, ToggleSwitch Toggle) CreateChannelExpander(
        string title,
        string subtitle,
        bool isEnabled,
        UIElement body)
    {
        var titleBlock = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
        titleBlock.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
        });
        titleBlock.Children.Add(new TextBlock
        {
            Text = subtitle,
            FontSize = 11,
            Foreground = GetThemeBrush("TextFillColorSecondaryBrush"),
        });

        var toggle = new ToggleSwitch
        {
            IsOn = isEnabled,
            OnContent = Lang.CloudBackup_Enabled,
            OffContent = Lang.CloudBackup_Off,
            MinWidth = 0,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var headerGrid = new Grid { ColumnSpacing = 12 };
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(titleBlock, 0);
        Grid.SetColumn(toggle, 1);
        headerGrid.Children.Add(titleBlock);
        headerGrid.Children.Add(toggle);

        var expander = new Expander
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            IsExpanded = isEnabled,
            Header = headerGrid,
            Content = body,
        };

        toggle.Toggled += (_, _) =>
        {
            expander.IsExpanded = toggle.IsOn;
            UpdateEnabledState();
        };

        return (expander, toggle);
    }

    private bool HasAnyEnabledChannel =>
        _localToggle.IsOn || _webDavToggle.IsOn || _s3Toggle.IsOn;

    private CloudBackupSchedule SelectedAutoBackupSchedule =>
        _autoBackupScheduleCombo.SelectedItem is ComboBoxItem item && item.Tag is CloudBackupSchedule s
            ? s
            : CloudBackupSchedule.Off;

    private CloudBackupProviderType? SelectedHistoryProvider =>
        _historyProviderCombo.SelectedItem is ComboBoxItem item && item.Tag is CloudBackupProviderType t
            ? t
            : null;

    private void UpdateEnabledState()
    {
        bool any = HasAnyEnabledChannel;
        _automationCard.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        _advancedExpander.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        _testAllButton.IsEnabled = any && !_isBusy;
        _historyToggleButton.IsEnabled = any && !_isBusy;
    }

    private void UpdateAdvancedSummary()
    {
        int retention = double.IsNaN(_retentionBox.Value) ? 10 : Math.Clamp((int)Math.Round(_retentionBox.Value), 1, 100);
        bool hasPassword = _clearArchivePasswordCheck.IsChecked != true
            && (!string.IsNullOrEmpty(_archivePasswordBox.Password) || !string.IsNullOrEmpty(_initialSecrets.ArchivePassword));
        string encText = hasPassword ? Lang.CloudBackup_Encrypted : Lang.CloudBackup_Unencrypted;
        _advancedHeaderSummary.Text = string.Format(Lang.CloudBackup_Summary, retention, encText);
    }

    private (CloudBackupSettings Settings, CloudBackupSecrets Secrets) BuildCurrentConfig()
    {
        var settings = _initialSettings.Clone();
        settings.EnableLocalFolder = _localToggle.IsOn;
        settings.EnableWebDav = _webDavToggle.IsOn;
        settings.EnableS3 = _s3Toggle.IsOn;
        settings.Provider = CloudBackupProviderType.None;
        settings.Normalize();

        settings.AutoBackupSchedule = SelectedAutoBackupSchedule;
        settings.CustomScheduleDays = double.IsNaN(_customDaysBox.Value)
            ? 7
            : Math.Clamp((int)Math.Round(_customDaysBox.Value), 1, 365);
        settings.AutoBackupOnLocalBackup = _autoBackupCheck.IsChecked == true;

        settings.SyncScreenshots = _syncScreenshotsCheck.IsChecked == true;
        settings.SyncDefaultScreenshots = _syncDefaultScreenshotsCheck.IsChecked == true;
        settings.SyncGameScreenshots = _syncGameScreenshotsCheck.IsChecked == true;
        settings.SyncExternalScreenshots = _syncExternalScreenshotsCheck.IsChecked == true;

        settings.RetentionCount = double.IsNaN(_retentionBox.Value)
            ? 10
            : Math.Clamp((int)Math.Round(_retentionBox.Value), 1, 100);
        settings.AllowInsecureHttp = false;

        settings.WebDavEndpoint = _webDavEndpointBox.Text?.Trim() ?? string.Empty;
        settings.WebDavUsername = _webDavUserBox.Text?.Trim() ?? string.Empty;
        settings.WebDavRemotePath = _webDavPathBox.Text?.Trim() ?? "StarwardBackup";
        settings.WebDavAllowInsecureHttp = _webDavAllowHttpCheck.IsChecked == true;

        settings.S3Endpoint = _s3EndpointBox.Text?.Trim() ?? string.Empty;
        settings.S3Region = string.IsNullOrWhiteSpace(_s3RegionBox.Text) ? "auto" : _s3RegionBox.Text.Trim();
        settings.S3Bucket = _s3BucketBox.Text?.Trim() ?? string.Empty;
        settings.S3Prefix = _s3PrefixBox.Text?.Trim() ?? string.Empty;
        settings.S3AccessKeyId = _s3AccessKeyBox.Text?.Trim() ?? string.Empty;
        settings.S3ForcePathStyle = _s3PathStyleCheck.IsChecked == true;
        settings.S3AllowInsecureHttp = _s3AllowHttpCheck.IsChecked == true;

        settings.LocalFolderPath = _localFolderBox.Text?.Trim() ?? string.Empty;

        var secrets = new CloudBackupSecrets
        {
            WebDavPassword = string.IsNullOrEmpty(_webDavPasswordBox.Password) ? _initialSecrets.WebDavPassword : _webDavPasswordBox.Password,
            S3SecretAccessKey = string.IsNullOrEmpty(_s3SecretKeyBox.Password) ? _initialSecrets.S3SecretAccessKey : _s3SecretKeyBox.Password,
            ArchivePassword = _clearArchivePasswordCheck.IsChecked == true
                ? string.Empty
                : (string.IsNullOrEmpty(_archivePasswordBox.Password) ? _initialSecrets.ArchivePassword : _archivePasswordBox.Password),
        };
        return (settings, secrets);
    }

    private async Task TestSingleChannelAsync(CloudBackupProviderType providerType)
    {
        if (_isBusy) return;
        SetBusy(true);
        string name = CloudBackupService.GetProviderDisplayName(providerType);
        ShowStatus(string.Format(Lang.CloudBackup_Testing, name));
        try
        {
            var (settings, secrets) = BuildCurrentConfig();
            await _service.TestConnectionAsync(settings, secrets, providerType);
            ShowStatus(string.Format(Lang.CloudBackup_TestPassed, name));
        }
        catch (Exception ex)
        {
            ShowStatus(string.Format(Lang.CloudBackup_TestFailed, name, ex.Message));
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task TestAllEnabledChannelsAsync()
    {
        if (_isBusy) return;
        var (settings, secrets) = BuildCurrentConfig();
        var enabled = settings.GetEnabledProviders();
        if (enabled.Count == 0)
        {
            ShowStatus(Lang.CloudBackup_SelectDestination);
            return;
        }
        SetBusy(true);
        ShowStatus(string.Format(Lang.CloudBackup_TestingAll, enabled.Count));
        var results = new List<string>(enabled.Count);
        try
        {
            foreach (var providerType in enabled)
            {
                string name = CloudBackupService.GetProviderDisplayName(providerType);
                try
                {
                    await _service.TestConnectionAsync(settings, secrets, providerType);
                    results.Add(string.Format(Lang.CloudBackup_Success, name));
                }
                catch (Exception ex)
                {
                    results.Add(string.Format(Lang.CloudBackup_Failure, name, ex.Message));
                }
            }
            ShowStatus(string.Join(Environment.NewLine, results));
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async Task OpenHistoryViewAsync()
    {
        var (settings, _) = BuildCurrentConfig();
        var enabled = settings.GetEnabledProviders();
        if (enabled.Count == 0)
        {
            ShowStatus(Lang.CloudBackup_SelectDestination);
            return;
        }

        _suppressHistoryReload = true;
        try
        {
            _historyProviderCombo.Items.Clear();
            foreach (var providerType in enabled)
            {
                _historyProviderCombo.Items.Add(new ComboBoxItem
                {
                    Tag = providerType,
                    Content = CloudBackupService.GetProviderDisplayName(providerType),
                });
            }
            _historyProviderCombo.SelectedIndex = 0;
        }
        finally
        {
            _suppressHistoryReload = false;
        }

        _configView.Visibility = Visibility.Collapsed;
        _historyView.Visibility = Visibility.Visible;
        HideRestoreConfirmation();
        await LoadRemoteHistoryAsync();
    }

    private void ShowConfigView()
    {
        HideRestoreConfirmation();
        _historyView.Visibility = Visibility.Collapsed;
        _configView.Visibility = Visibility.Visible;
    }

    private async Task LoadRemoteHistoryAsync()
    {
        if (_isBusy) return;
        if (SelectedHistoryProvider is not { } providerType) return;
        SetBusy(true);
        HideRestoreConfirmation();
        _historyListPanel.Children.Clear();
        string providerName = CloudBackupService.GetProviderDisplayName(providerType);
        _historyStatusText.Text = string.Format(Lang.CloudBackup_Loading, providerName);
        try
        {
            var (settings, secrets) = BuildCurrentConfig();
            IReadOnlyList<CloudBackupItem> items = await _service.ListRemoteBackupsAsync(settings, secrets, providerType);
            if (items.Count == 0)
            {
                _historyStatusText.Text = string.Format(Lang.CloudBackup_Empty, providerName);
                return;
            }
            _historyStatusText.Text = string.Format(Lang.CloudBackup_Count, providerName, items.Count);
            foreach (var item in items)
            {
                _historyListPanel.Children.Add(BuildHistoryRow(item));
            }
        }
        catch (Exception ex)
        {
            _historyStatusText.Text = string.Format(Lang.CloudBackup_ListFailed, providerName, ex.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private Border BuildHistoryRow(CloudBackupItem item)
    {
        var grid = new Grid { ColumnSpacing = 10 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { Spacing = 2 };
        left.Children.Add(new TextBlock
        {
            Text = item.FileName,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        string timeText = item.LastModifiedUtc > DateTimeOffset.MinValue
            ? item.LastModifiedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")
            : Lang.CloudBackup_UnknownTime;
        left.Children.Add(new TextBlock
        {
            Text = $"{timeText}  ·  {FormatBytes(item.Size)}",
            FontSize = 11,
            Foreground = GetThemeBrush("TextFillColorSecondaryBrush"),
        });
        Grid.SetColumn(left, 0);
        grid.Children.Add(left);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        var dlBtn = new Button { Content = Lang.CloudBackup_Download };
        dlBtn.Click += async (_, _) => await DownloadRemoteItemAsync(item);
        var restoreBtn = new Button { Content = Lang.CloudBackup_Restore };
        restoreBtn.Click += (_, _) => ShowRestoreConfirmation(item, deleteMode: false);
        var delBtn = new Button { Content = Lang.Common_Delete };
        delBtn.Click += (_, _) => ShowRestoreConfirmation(item, deleteMode: true);
        actions.Children.Add(dlBtn);
        actions.Children.Add(restoreBtn);
        actions.Children.Add(delBtn);
        Grid.SetColumn(actions, 1);
        grid.Children.Add(actions);

        return new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 8, 10, 8),
            BorderThickness = new Thickness(1),
            Background = GetThemeBrush("CardBackgroundFillColorDefaultBrush"),
            BorderBrush = GetThemeBrush("CardStrokeColorDefaultBrush"),
            Child = grid,
        };
    }

    private async Task DownloadRemoteItemAsync(CloudBackupItem item)
    {
        if (_isBusy || SelectedHistoryProvider is not { } providerType) return;
        SetBusy(true);
        ShowStatus(string.Format(Lang.CloudBackup_Downloading, item.FileName));
        try
        {
            var (settings, secrets) = BuildCurrentConfig();
            string path = await _service.DownloadToLocalBackupFolderAsync(item.FileName, settings, secrets, providerType);
            ShowStatus(string.Format(Lang.CloudBackup_Downloaded, path));
        }
        catch (Exception ex)
        {
            ShowStatus(string.Format(Lang.CloudBackup_DownloadFailed, ex.Message));
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void ShowRestoreConfirmation(CloudBackupItem item, bool deleteMode)
    {
        _pendingRestoreItem = item;
        _pendingDeleteMode = deleteMode;
        _restorePasswordBox.Password = string.Empty;
        if (deleteMode)
        {
            _restoreConfirmText.Text = string.Format(Lang.CloudBackup_DeletePrompt, item.FileName);
            _restorePasswordBox.Visibility = Visibility.Collapsed;
            _restoreConfirmBtn.Content = Lang.CloudBackup_ConfirmDelete;
        }
        else
        {
            _restoreConfirmText.Text = string.Format(Lang.CloudBackup_RestorePrompt, item.FileName);
            _restorePasswordBox.Visibility = Visibility.Visible;
            _restoreConfirmBtn.Content = Lang.CloudBackup_ConfirmRestore;
        }
        _restoreConfirmBar.Visibility = Visibility.Visible;
    }

    private void HideRestoreConfirmation()
    {
        _pendingRestoreItem = null;
        _restorePasswordBox.Password = string.Empty;
        _restorePasswordBox.Visibility = Visibility.Collapsed;
        _restoreConfirmBar.Visibility = Visibility.Collapsed;
    }

    private async Task ExecutePendingHistoryActionAsync()
    {
        if (_isBusy || _pendingRestoreItem is null || SelectedHistoryProvider is not { } providerType) return;
        var item = _pendingRestoreItem;
        bool deleteMode = _pendingDeleteMode;
        SetBusy(true);
        try
        {
            var (settings, secrets) = BuildCurrentConfig();
            if (deleteMode)
            {
                ShowStatus(string.Format(Lang.CloudBackup_Deleting, item.FileName));
                await _service.DeleteRemoteBackupAsync(item.FileName, settings, secrets, providerType);
                HideRestoreConfirmation();
                ShowStatus(string.Format(Lang.CloudBackup_Deleted, item.FileName));
                SetBusy(false);
                await LoadRemoteHistoryAsync();
                return;
            }

            ShowStatus(string.Format(Lang.CloudBackup_Restoring, item.FileName));
            string? restorePasswordOverride = string.IsNullOrEmpty(_restorePasswordBox.Password) ? null : _restorePasswordBox.Password;
            await _service.RestoreFromRemoteAsync(item.FileName, archivePasswordOverride: restorePasswordOverride, overrideSettings: settings, overrideSecrets: secrets, targetProvider: providerType);
            HideRestoreConfirmation();
            try
            {
                AppInstance.GetCurrent().UnregisterKey();
                Process.Start(AppConfig.StarwardExecutePath);
                App.Current.Exit(true);
            }
            catch (Exception restartEx)
            {
                ShowStatus($"数据库已恢复成功，但自动重启失败，请手动重启 Starward：{restartEx.Message}");
            }
        }
        catch (Exception ex)
        {
            ShowStatus(string.Format(deleteMode ? Lang.CloudBackup_DeleteFailed : Lang.CloudBackup_RestoreFailed, ex.Message));
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void CloudBackupSettingDialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        try
        {
            var (settings, secrets) = BuildCurrentConfig();
            _service.SaveSettings(settings, secrets);
            SettingsSaved = true;
        }
        catch (Exception ex)
        {
            args.Cancel = true;
            ShowStatus(string.Format(Lang.CloudBackup_SaveFailed, ex.Message));
        }
    }

    private void SetBusy(bool busy)
    {
        _isBusy = busy;
        _historyProviderCombo.IsEnabled = !busy;
        _busyRing.IsActive = busy;
        _busyRing.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        bool any = HasAnyEnabledChannel;
        _testAllButton.IsEnabled = !busy && any;
        _historyToggleButton.IsEnabled = !busy && any;
        _testLocalBtn.IsEnabled = !busy;
        _testWebDavBtn.IsEnabled = !busy;
        _testS3Btn.IsEnabled = !busy;
        IsPrimaryButtonEnabled = !busy;
    }

    private void ShowStatus(string message)
    {
        _statusText.Text = message;
        _statusText.Visibility = Visibility.Visible;
    }

    private static Brush? GetThemeBrush(string key)
    {
        if (Application.Current?.Resources is ResourceDictionary res && res.TryGetValue(key, out object? val) && val is Brush brush)
        {
            return brush;
        }
        return null;
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1L << 30) return $"{bytes / (double)(1L << 30):F2} GB";
        if (bytes >= 1L << 20) return $"{bytes / (double)(1L << 20):F2} MB";
        if (bytes >= 1L << 10) return $"{bytes / (double)(1L << 10):F1} KB";
        return $"{bytes} B";
    }
}

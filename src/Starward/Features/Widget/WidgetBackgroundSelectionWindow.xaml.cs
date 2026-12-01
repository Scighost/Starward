using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Starward.Core.GameRecord;
using Starward.Core.GameRecord.Widget;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Graphics;

namespace Starward.Features.Widget;

[INotifyPropertyChanged]
public sealed partial class WidgetBackgroundSelectionWindow : WindowBase
{

    public ObservableCollection<WidgetBackgroundItem> Items { get; } = [];



    private WidgetState? _state;

    private GameRecordRole? _role;

    private CancellationTokenSource? _loadCancellationTokenSource;



    public WidgetBackgroundSelectionWindow()
    {
        RoleLabel = "";
        ErrorMessage = "";
        InitializeComponent();
        InitializeWindow();
        this.Closed += WidgetBackgroundSelectionWindow_Closed;
    }



    public string WidgetId => _state?.Id ?? "";



    [ObservableProperty]
    public partial string RoleLabel { get; set; }



    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LoadingVisibility))]
    public partial bool IsLoading { get; set; }



    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ErrorVisibility))]
    public partial bool HasError { get; set; }



    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyVisibility))]
    public partial bool IsEmpty { get; set; }



    [ObservableProperty]
    public partial string ErrorMessage { get; set; }



    public Visibility LoadingVisibility => IsLoading ? Visibility.Visible : Visibility.Collapsed;

    public Visibility ErrorVisibility => HasError ? Visibility.Visible : Visibility.Collapsed;

    public Visibility EmptyVisibility => IsEmpty ? Visibility.Visible : Visibility.Collapsed;



    private void InitializeWindow()
    {
        Title = Lang.Widget_BackgroundCharacterImages;
        AppWindow.TitleBar.ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.IconShowOptions = IconShowOptions.ShowIconAndSystemMenu;
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        CenterInScreen(666, 720);
        RootGrid.RequestedTheme = ShouldAppsUseDarkMode() ? ElementTheme.Dark : ElementTheme.Light;
        AdaptTitleBarButtonColorToActuallTheme();
        SetDragRectangles(new RectInt32(0, 0, 100000, (int)(48 * UIScale)));
        SetIcon();
    }



    internal void SetWidget(WidgetState state, GameRecordRole role)
    {
        _state = state;
        _role = role;
        string nickname = string.IsNullOrWhiteSpace(role.Nickname) ? role.Uid.ToString() : role.Nickname;
        string region = string.IsNullOrWhiteSpace(role.RegionName) ? role.Region : role.RegionName;
        RoleLabel = string.IsNullOrWhiteSpace(region) ? $"{nickname} Lv.{role.Level}" : $"{nickname} · {region} Lv.{role.Level}";
        _ = LoadAsync(forceUpdate: true);
    }



    private async Task LoadAsync(bool forceUpdate)
    {
        _loadCancellationTokenSource?.Cancel();
        var cancellationTokenSource = new CancellationTokenSource();
        _loadCancellationTokenSource = cancellationTokenSource;
        CancellationToken cancellationToken = cancellationTokenSource.Token;

        IsLoading = true;
        HasError = false;
        IsEmpty = false;
        ErrorMessage = "";
        Items.Clear();
        GridView_Backgrounds.SelectedItems.Clear();

        try
        {
            WidgetState? state = _state;
            GameRecordRole? role = _role;
            if (state is null || role is null)
            {
                return;
            }
            GameWidgetDefinition? definition = GameWidgetDefinition.FindByBiz(role.GameBiz);
            if (definition is null)
            {
                throw new NotSupportedException($"Game '{role.GameBiz}' is not supported by the widget.");
            }

            var dataService = AppConfig.GetService<WidgetDataService>();
            List<WidgetBackgroundImage> backgrounds = await dataService.GetBackgroundsAsync(definition, role, forceUpdate, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!ReferenceEquals(_loadCancellationTokenSource, cancellationTokenSource))
            {
                return;
            }

            List<WidgetBackgroundImage> candidates = backgrounds.Where(x => !string.IsNullOrWhiteSpace(x.Url)).ToList();
            for (int i = 0; i < candidates.Count; i++)
            {
                Items.Add(new WidgetBackgroundItem(candidates[i]));
            }

            HashSet<string> selectedIds = state.BackgroundIds.ToHashSet(StringComparer.Ordinal);
            foreach (WidgetBackgroundItem item in Items)
            {
                if (selectedIds.Contains(item.Image.Id))
                {
                    GridView_Backgrounds.SelectedItems.Add(item);
                }
            }
            IsEmpty = Items.Count == 0;
        }
        catch (OperationCanceledException)
        {
            // The window was closed or another selection started.
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(_loadCancellationTokenSource, cancellationTokenSource))
            {
                Serilog.Log.Error(ex, "Load widget background images failed");
                HasError = true;
                ErrorMessage = Lang.Widget_FailedToLoadBackgroundImages;
            }
        }
        finally
        {
            if (ReferenceEquals(_loadCancellationTokenSource, cancellationTokenSource))
            {
                IsLoading = false;
                _loadCancellationTokenSource = null;
            }
            cancellationTokenSource.Dispose();
        }
    }



    private void Button_Retry_Click(object sender, RoutedEventArgs e)
    {
        _ = LoadAsync(forceUpdate: true);
    }



    private void Button_Cancel_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }



    private void Button_Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_state is null || IsLoading)
            {
                return;
            }
            List<string> ids = GridView_Backgrounds.SelectedItems
                .OfType<WidgetBackgroundItem>()
                .Select(x => x.Image.Id)
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.Ordinal)
                .ToList();
            WidgetProvider.UpdateBackgrounds(_state, ids);
            Close();
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Save widget background images failed");
        }
    }



    private void WidgetBackgroundSelectionWindow_Closed(object sender, WindowEventArgs args)
    {
        _loadCancellationTokenSource?.Cancel();
        _loadCancellationTokenSource = null;
        this.Closed -= WidgetBackgroundSelectionWindow_Closed;
        Items.Clear();
        _state = null;
        _role = null;
        this.Bindings.StopTracking();
    }



}



public sealed class WidgetBackgroundItem
{

    public WidgetBackgroundItem(WidgetBackgroundImage image)
    {
        Image = image;
        Url = image.Url;
    }


    public WidgetBackgroundImage Image { get; }

    public string Url { get; }

}

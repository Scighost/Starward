using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using Starward.Core;
using Starward.Core.GameRecord;
using Starward.Core.GameRecord.Genshin.ImaginariumTheater;
using Starward.Helpers;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Windows.UI;


namespace Starward.Features.GameRecord.Genshin;

public sealed partial class ImaginariumTheaterPage : PageBase
{

    private readonly ILogger<ImaginariumTheaterPage> _logger = AppConfig.GetLogger<ImaginariumTheaterPage>();

    private readonly GameRecordGenshinService _gameRecordService = AppConfig.GetService<GameRecordGenshinService>();


    public ImaginariumTheaterPage()
    {
        this.InitializeComponent();
    }



    private GameRecordRole gameRole;


    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        if (e.Parameter is GameRecordRole role)
        {
            gameRole = role;
        }
    }



    protected override async void OnLoaded()
    {
        await Task.Delay(160);
        InitializeTheaterData();
    }



    protected override void OnUnloaded()
    {
        CurrentTheater = null;
        TheaterList = null!;
    }




    public bool HasData { get; set => SetProperty(ref field, value); }



    public List<ImaginariumTheaterInfo> TheaterList { get; set => SetProperty(ref field, value); }


    public ImaginariumTheaterInfo? CurrentTheater { get; set => SetProperty(ref field, value); }



    private void InitializeTheaterData()
    {
        try
        {
            CurrentTheater = null;
            var list = _gameRecordService.GetImaginariumTheaterInfoList(gameRole);
            if (list.Count != 0)
            {
                TheaterList = list;
                ListView_TheaterList.SelectedIndex = 0;
            }
            else
            {
                Image_Emoji.Visibility = Visibility.Visible;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Init theater data ({gameBiz}, {uid}).", gameRole?.GameBiz, gameRole?.Uid);
        }
    }




    [RelayCommand]
    private async Task RefreshDataAsync()
    {
        try
        {
            if (gameRole is null)
            {
                return;
            }
            await _gameRecordService.RefreshImaginariumTheaterInfoAsync(gameRole);
            InitializeTheaterData();
        }
        catch (miHoYoApiException ex)
        {
            _logger.LogError(ex, "Refresh theater data ({gameBiz}, {uid}).", gameRole?.GameBiz, gameRole?.Uid);
            InAppToast.MainWindow?.Warning(Lang.Common_AccountError, ex.Message);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Refresh theater data ({gameBiz}, {uid}).", gameRole?.GameBiz, gameRole?.Uid);
            InAppToast.MainWindow?.Warning(Lang.Common_NetworkError, ex.Message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Refresh theater data ({gameBiz}, {uid}).", gameRole?.GameBiz, gameRole?.Uid);
            InAppToast.MainWindow?.Error(ex);
        }
    }




    private void ListView_TheaterList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        try
        {
            if (e.AddedItems.FirstOrDefault() is ImaginariumTheaterInfo info)
            {
                CurrentTheater = _gameRecordService.GetImaginariumTheaterInfo(gameRole, info.ScheduleId);
                HasData = CurrentTheater?.HasData ?? false;
                Image_Emoji.Visibility = HasData ? Visibility.Collapsed : Visibility.Visible;
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Selection changed ({gameBiz}, {uid}).", gameRole?.GameBiz, gameRole?.Uid);
        }
    }




    public static string DifficultyMode(int difficult)
    {
        return difficult switch
        {
            1 => Lang.ImaginariumTheaterPage_EasyMode,
            2 => Lang.ImaginariumTheaterPage_NormalMode,
            3 => Lang.ImaginariumTheaterPage_HardMode,
            4 => Lang.ImaginariumTheaterPage_VisionaryMode,
            5 => Lang.ImaginariumTheaterPage_LunarMode,
            _ => "",
        };
    }


    public static Visibility LunarModeVisibility(int difficult)
    {
        return difficult == 5 ? Visibility.Visible : Visibility.Collapsed;
    }


    public static string ActX(int x)
    {
        return string.Format(Lang.ImaginariumTheaterPage_Act0, x);
    }


    public static string ArcanaChallengeX(int x)
    {
        return string.Format(Lang.ImaginariumTheaterPage_ArcanaChallenge0, x);
    }


    public static Visibility StarIconVisibility(int value)
    {
        return value == 0 ? Visibility.Collapsed : Visibility.Visible;
    }



    public static List<int> GetNormalMedalRoundList(List<int>? list, int difficultyId)
    {
        if (list is null)
        {
            return new List<int>();
        }
        return difficultyId == 5 ? list.Take(10).ToList() : list;
    }



    public static List<int> GetExtraMedalRoundList(List<int>? list, int difficultyId)
    {
        if (list is null || difficultyId != 5)
        {
            return new List<int>();
        }
        return list.Skip(10).ToList();
    }



    public static Visibility ExtraMedalDividerVisibility(List<int>? list, int difficultyId)
    {
        return difficultyId == 5 && list?.Count > 10 ? Visibility.Visible : Visibility.Collapsed;
    }



    public static string PerformancesTime(int second)
    {
        var ts = TimeSpan.FromSeconds(second);
        return $"{ts.Minutes}m {ts.Seconds}s";
    }



    public static Visibility FightStatisicVisibility(int value)
    {
        return value == 0 ? Visibility.Collapsed : Visibility.Visible;
    }



    public static BitmapImage? HeraldryImage(int heraldry)
    {
        return heraldry switch
        {
            0 => new BitmapImage(new("ms-appx:///Assets/Image/UI_RoleCombat_Medal_0.png")),
            1 => new BitmapImage(new("ms-appx:///Assets/Image/UI_RoleCombat_Medal_1.png")),
            2 => new BitmapImage(new("ms-appx:///Assets/Image/UI_RoleCombat_Medal_2.png")),
            3 => new BitmapImage(new("ms-appx:///Assets/Image/UI_RoleCombat_Medal_3.png")),
            4 => new BitmapImage(new("ms-appx:///Assets/Image/UI_RoleCombat_Medal_4.png")),
            5 => new BitmapImage(new("ms-appx:///Assets/Image/UI_RoleCombat_Medal_5.png")),
            _ => null,
        };
    }




    public static string DifficultyIdToMaxRound(int difficulty)
    {
        return difficulty switch
        {
            1 => "3",
            2 => "6",
            3 => "8",
            4 => "10",
            5 => "12",
            _ => "-",
        };
    }



    public static Visibility IsBrilliantBlessingVisibility(int? level)
    {
        return level switch
        {
            null or 0 => Visibility.Collapsed,
            _ => Visibility.Visible,
        };
    }



    public static double BrilliantBlessingBuffOpacity(int level)
    {
        return level switch
        {
            0 => 0.3,
            _ => 1,
        };
    }



    private static readonly SolidColorBrush TrialAvatarBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0xE5, 0x78, 0x82));

    private static readonly SolidColorBrush SupportAvatarBrush = new SolidColorBrush(Color.FromArgb(0xFF, 0x4F, 0x8C, 0xC9));

    private static readonly SolidColorBrush TransparentBrush = new SolidColorBrush(Color.FromArgb(0x00, 0x00, 0x00, 0x00));


    public static Visibility AvatarTypeVisibility(int avatarType)
    {
        return avatarType is 2 or 3 ? Visibility.Visible : Visibility.Collapsed;
    }


    public static Brush AvatarTypeBrush(int avatarType)
    {
        return avatarType switch
        {
            2 => TrialAvatarBrush,
            3 => SupportAvatarBrush,
            _ => TransparentBrush,
        };
    }


    public static string AvatarTypeText(int avatarType)
    {
        return avatarType switch
        {
            2 => Lang.ImaginariumTheaterPage_TrialAvatar,
            3 => Lang.ImaginariumTheaterPage_SupportAvatar,
            _ => "",
        };
    }


}



public partial class TheaterStarIconVisibilityConverter : IValueConverter
{

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        return value is 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language)
    {
        throw new NotImplementedException();
    }
}




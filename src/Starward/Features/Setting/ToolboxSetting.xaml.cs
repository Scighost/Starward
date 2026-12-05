using Microsoft.Extensions.Logging;
using Microsoft.UI.Xaml;
using Starward.Features.Gacha.UIGF;
using Starward.Features.Gacha.ZZZGachaToolbox;
using Starward.Features.GameInstall.PreMerge;
using Starward.Features.Screenshot;
using System.Collections.Generic;


namespace Starward.Features.Setting;

public sealed partial class ToolboxSetting : PageBase
{


    private readonly ILogger<ToolboxSetting> _logger = AppConfig.GetLogger<ToolboxSetting>();


    public ToolboxSetting()
    {
        this.InitializeComponent();
    }



    protected override void OnLoaded()
    {
        ToolboxItems =
         [
            new ToolboxItem("\xE794",
                            null,
                            nameof(UIGF4GachaWindow),
                            nameof(Lang.ToolboxSetting_GachaRecordsImportExport),
                            ""){ Description="UIGF v4.2" },
            new ToolboxItem(null,
                            "ms-appx:///Assets/Image/GachaTicket2Big.png",
                            nameof(ZZZGachaInfoWindow),
                            nameof(Lang.ToolboxSetting_ZZZGachaItemImages),
                            nameof(Lang.ToolboxSetting_DisplayItemImagesInZZZGachaRecordPage)),
            new ToolboxItem("\xE91B",
                            null,
                            nameof(ImageViewWindow2),
                            nameof(Lang.ToolboxSetting_ImageViewer),
                            nameof(Lang.ToolboxSetting_ViewOrEditImage)),
            new ToolboxItem("\xE896",
                            null,
                            nameof(PreMergeWindow),
                            nameof(Lang.ToolboxSetting_GameInstallExtern),
                            nameof(Lang.ToolboxSetting_GameInstallExternDescription)),
        ];
    }



    protected override void OnUnloaded()
    {
        ToolboxItems = null!;
    }



    public List<ToolboxItem> ToolboxItems { get; set => SetProperty(ref field, value); }


    private static PreMergeWindow? _preMergeWindow;



    private void OnLanguageChanged(object _, LanguageChangedMessage __)
    {
        foreach (var item in ToolboxItems)
        {
            item.UpdateLanguage();
        }
    }




    private void Button_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (sender is FrameworkElement { DataContext: ToolboxItem item })
            {
                if (item.Tag is nameof(ZZZGachaInfoWindow))
                {
                    new ZZZGachaInfoWindow().Activate();
                }
                if (item.Tag is nameof(UIGF4GachaWindow))
                {
                    new UIGF4GachaWindow().Activate();
                }
                if (item.Tag is nameof(ImageViewWindow2))
                {
                    new ImageViewWindow2().ShowWindow(XamlRoot.ContentIslandEnvironment.AppWindowId);
                }
                if (item.Tag is nameof(PreMergeWindow))
                {
                    if (_preMergeWindow is null)
                    {
                        _preMergeWindow = new PreMergeWindow();
                        _preMergeWindow.Closed += (_, _) => _preMergeWindow = null;
                    }
                    _preMergeWindow.Activate();
                }
            }
        }
        catch { }
    }



}

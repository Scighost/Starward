using Starward.Core.GameRecord.Genshin.Widget;
using Starward.Core.GameRecord.HoyolabWidget;
using Starward.Core.GameRecord.StarRail.Widget;
using Starward.Core.GameRecord.ZZZ.Widget;

namespace Starward.Core.GameRecord.Widget;

internal static class WidgetBackgroundImageMapper
{

    public static List<WidgetBackgroundImage> FromGenshin(GenshinWidgetBackground data)
    {
        return data.AvatarList?.Select(x => new WidgetBackgroundImage
        {
            Id = x.Id.ToString(),
            Name = x.Name,
            Url = x.Image,
            Color = x.Color,
        }).ToList() ?? [];
    }


    public static List<WidgetBackgroundImage> FromStarRail(StarRailWidgetAvatarList data)
    {
        return data.AvatarList?.Select(x => new WidgetBackgroundImage
        {
            Id = x.ItemId,
            Name = x.ItemName,
            Url = x.BackgroundPic,
            Color = x.BorderColor,
        }).ToList() ?? [];
    }


    public static List<WidgetBackgroundImage> FromZZZ(ZZZWidgetAvatarBackground data)
    {
        return data.AvatarSkinListV2?.Select(x => new WidgetBackgroundImage
        {
            Id = (x.SkinId != 0 ? x.SkinId : x.AvatarId).ToString(),
            Name = x.SkinName,
            Url = x.SkinBackgroundUrl,
            Color = x.Color,
        }).ToList() ?? [];
    }


    public static List<WidgetBackgroundImage> FromHoyolabCalendarBackground(List<HoyolabWidgetCalendarBg>? list)
    {
        return list?.Select(x => new WidgetBackgroundImage
        {
            Id = x.Id,
            Name = x.Title,
            Url = x.ImgUrl,
            Color = x.BgColor,
        }).ToList() ?? [];
    }

}

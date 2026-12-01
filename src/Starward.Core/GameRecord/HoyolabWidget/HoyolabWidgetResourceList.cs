using System.Text.Json.Serialization;

namespace Starward.Core.GameRecord.HoyolabWidget;

internal static class HoyolabWidgetGameId
{
    public const int Genshin = 2;

    public const int StarRail = 6;

    public const int ZZZ = 8;
}


internal static class HoyolabWidgetScene
{
    public const string CalendarWidgetBg = nameof(CalendarWidgetBg);
}


/// <summary>
/// HoYoLab resource/list 请求体
/// </summary>
internal class HoyolabWidgetResourceListRequest
{

    [JsonPropertyName("game_id")]
    public int GameId { get; set; }


    [JsonPropertyName("scene")]
    public string[] Scene { get; set; } = [HoyolabWidgetScene.CalendarWidgetBg];

}


/// <summary>
/// HoYoLab resource/list 响应
/// </summary>
internal class HoyolabWidgetResourceListResponse
{

    [JsonPropertyName("calendar_bg_scope")]
    public HoyolabWidgetCalendarBgScope? CalendarBgScope { get; set; }


    [JsonPropertyName("widget_config_file_url")]
    public string? WidgetConfigFileUrl { get; set; }

}


internal class HoyolabWidgetCalendarBgScope
{

    [JsonPropertyName("calendar_bgs")]
    public List<HoyolabWidgetCalendarBg> CalendarBgs { get; set; }

}


internal class HoyolabWidgetCalendarBg
{

    [JsonPropertyName("id")]
    public string Id { get; set; }


    [JsonPropertyName("title")]
    public string Title { get; set; }


    [JsonPropertyName("img_url")]
    public string ImgUrl { get; set; }


    [JsonPropertyName("bg_color")]
    public string BgColor { get; set; }

}

using System.Text.Json.Serialization;

namespace Starward.Core.GameRecord.ZZZ.Widget;

/// <summary>
/// 绝区零小组件角色背景列表（/event/game_record_zzz/api/zzz/get_widget_avatar_background）
/// </summary>
internal class ZZZWidgetAvatarBackground
{

    /// <summary>
    /// 旧版角色皮肤背景
    /// </summary>
    [JsonPropertyName("avatar_skin_list")]
    public List<ZZZWidgetAvatarSkin> AvatarSkinList { get; set; }


    [JsonPropertyName("element_type_list")]
    public List<ZZZWidgetAvatarBackgroundOption> ElementTypeList { get; set; }


    [JsonPropertyName("avatar_profession_list")]
    public List<ZZZWidgetAvatarBackgroundOption> AvatarProfessionList { get; set; }


    /// <summary>
    /// 角色皮肤背景
    /// </summary>
    [JsonPropertyName("avatar_skin_list_v2")]
    public List<ZZZWidgetAvatarSkin> AvatarSkinListV2 { get; set; }

}



/// <summary>
/// 绝区零小组件角色背景筛选项
/// </summary>
internal class ZZZWidgetAvatarBackgroundOption
{

    [JsonPropertyName("id")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public int Id { get; set; }


    [JsonPropertyName("icon_url")]
    public string IconUrl { get; set; }


    [JsonPropertyName("select_icon_url")]
    public string SelectIconUrl { get; set; }

}



/// <summary>
/// 绝区零小组件角色皮肤背景
/// </summary>
internal class ZZZWidgetAvatarSkin
{

    [JsonPropertyName("avatar_id")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public int AvatarId { get; set; }


    [JsonPropertyName("skin_name")]
    public string SkinName { get; set; }


    /// <summary>
    /// 背景图片 URL
    /// </summary>
    [JsonPropertyName("skin_background_url")]
    public string SkinBackgroundUrl { get; set; }


    [JsonPropertyName("element_type")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public int ElementType { get; set; }


    [JsonPropertyName("avatar_profession")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public int AvatarProfession { get; set; }


    [JsonPropertyName("skin_id")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public int SkinId { get; set; }


    /// <summary>
    /// 主题色
    /// </summary>
    [JsonPropertyName("color")]
    public string Color { get; set; }

}

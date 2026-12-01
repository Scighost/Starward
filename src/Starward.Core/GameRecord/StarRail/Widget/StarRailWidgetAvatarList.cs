using System.Text.Json.Serialization;

namespace Starward.Core.GameRecord.StarRail.Widget;

/// <summary>
/// 星穹铁道小组件角色背景列表（/game_record/app/hkrpg/aapi/get_widget_avatar_list）
/// </summary>
internal class StarRailWidgetAvatarList
{

    [JsonPropertyName("avatar_list")]
    public List<StarRailWidgetAvatar> AvatarList { get; set; }


    [JsonPropertyName("avatar_base_type_list")]
    public List<StarRailWidgetAvatarBaseType> AvatarBaseTypeList { get; set; }


    [JsonPropertyName("damage_type_list")]
    public List<StarRailWidgetDamageType> DamageTypeList { get; set; }

}



/// <summary>
/// 星穹铁道小组件角色背景
/// </summary>
internal class StarRailWidgetAvatar
{

    [JsonPropertyName("item_id")]
    public string ItemId { get; set; }


    [JsonPropertyName("item_name")]
    public string ItemName { get; set; }


    [JsonPropertyName("icon_url")]
    public string IconUrl { get; set; }


    [JsonPropertyName("damage_type")]
    public string DamageType { get; set; }


    [JsonPropertyName("rarity")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public int Rarity { get; set; }


    [JsonPropertyName("avatar_base_type")]
    public string AvatarBaseType { get; set; }


    [JsonPropertyName("element")]
    public string Element { get; set; }


    [JsonPropertyName("border_color")]
    public string BorderColor { get; set; }


    /// <summary>
    /// 背景图片 URL
    /// </summary>
    [JsonPropertyName("background_pic")]
    public string BackgroundPic { get; set; }

}



/// <summary>
/// 星穹铁道小组件角色命途
/// </summary>
internal class StarRailWidgetAvatarBaseType
{

    [JsonPropertyName("avatar_base_type")]
    public string AvatarBaseType { get; set; }


    [JsonPropertyName("icon")]
    public string Icon { get; set; }

}



/// <summary>
/// 星穹铁道小组件伤害类型
/// </summary>
internal class StarRailWidgetDamageType
{

    [JsonPropertyName("damage_type")]
    public string DamageType { get; set; }


    [JsonPropertyName("icon")]
    public string Icon { get; set; }

}

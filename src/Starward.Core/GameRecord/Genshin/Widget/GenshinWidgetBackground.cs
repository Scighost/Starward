using System.Text.Json.Serialization;

namespace Starward.Core.GameRecord.Genshin.Widget;

/// <summary>
/// 原神小组件角色背景列表（/game_record/app/genshin/aapi/widget/background）
/// </summary>
internal class GenshinWidgetBackground
{

    [JsonPropertyName("avatar_list")]
    public List<GenshinWidgetAvatar> AvatarList { get; set; }

}



/// <summary>
/// 原神小组件角色背景
/// </summary>
internal class GenshinWidgetAvatar
{

    [JsonPropertyName("id")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public long Id { get; set; }


    /// <summary>
    /// 角色名
    /// </summary>
    [JsonPropertyName("name")]
    public string Name { get; set; }


    /// <summary>
    /// 背景图片 URL
    /// </summary>
    [JsonPropertyName("image")]
    public string Image { get; set; }


    /// <summary>
    /// 主题色
    /// </summary>
    [JsonPropertyName("color")]
    public string Color { get; set; }

}

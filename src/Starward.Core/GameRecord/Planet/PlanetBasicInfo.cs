using System.Text.Json.Serialization;

namespace Starward.Core.GameRecord.Planet;

public class PlanetBasicInfo
{
    [JsonPropertyName("avatar")]
    public string Avatar { get; set; }

    [JsonPropertyName("nickname")]
    public string Nickname { get; set; }

    [JsonPropertyName("region")]
    public string Region { get; set; }

    [JsonPropertyName("level")]
    public int Level { get; set; }

    [JsonPropertyName("galaxy_type")]
    public int GalaxyType { get; set; }

    [JsonPropertyName("main_land_name")]
    public string MainLandName { get; set; }

    [JsonPropertyName("cumulative_login_days")]
    public int CumulativeLoginDays { get; set; }

    [JsonPropertyName("planet_tree_level")]
    public int PlanetTreeLevel { get; set; }

    [JsonPropertyName("avatar_id")]
    public int AvatarId { get; set; }

    [JsonPropertyName("is_online")]
    public bool IsOnline { get; set; }

    [JsonPropertyName("register_time")]
    public string RegisterTime { get; set; }

    [JsonPropertyName("last_login_time")]
    public string LastLoginTime { get; set; }

    [JsonPropertyName("galaxy_name")]
    public string GalaxyName { get; set; }
}
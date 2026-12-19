using System.Text.Json.Serialization;

namespace Starward.Core.GameRecord.ZZZ.GachaRecord;

public static class ZZZOfficialGachaTypeMapper
{

    public static int ParseGachaType(string? gachaType)
    {
        if (string.IsNullOrWhiteSpace(gachaType))
        {
            return 0;
        }
        if (int.TryParse(gachaType, out int numeric))
        {
            return numeric;
        }
        return gachaType.Trim().ToUpperInvariant() switch
        {
            "GACHA_TYPE_PERMANENT" => 1,
            "GACHA_TYPE_CHARACTER_UP" => 2,
            "GACHA_TYPE_WEAPON_UP" => 3,
            "GACHA_TYPE_BANGBOO" => 5,
            "GACHA_TYPE_CHARACTER_RETURN" => 102,
            "GACHA_TYPE_WEAPON_RETURN" => 103,
            _ => 0,
        };
    }

}


public class ZZZOfficialGachaIndexData
{

    [JsonPropertyName("cur_ver")]
    public string CurVer { get; set; } = "";


    [JsonPropertyName("total_gacha_count")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public int TotalGachaCount { get; set; }


    [JsonPropertyName("total_s_count")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public int TotalSCount { get; set; }


    [JsonPropertyName("type_stats")]
    public List<ZZZOfficialGachaTypeStat> TypeStats { get; set; } = new();

}


public class ZZZOfficialGachaTypeStat
{

    [JsonPropertyName("gacha_type")]
    public string GachaType { get; set; } = "";


    [JsonPropertyName("total_count")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public int TotalCount { get; set; }


    [JsonPropertyName("up_count")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public int UpCount { get; set; }


    [JsonPropertyName("avr_up_count")]
    public string AvrUpCount { get; set; } = "";


    [JsonPropertyName("has_data_vers")]
    public List<string> HasDataVers { get; set; } = new();


    [JsonPropertyName("new_s_max_times")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public int NewSMaxTimes { get; set; }


    [JsonPropertyName("next_s_cur_times")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public int NextSCurTimes { get; set; }


    [JsonPropertyName("s_count")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public int SCount { get; set; }

}


public class ZZZOfficialGachaPoolStatData
{

    [JsonPropertyName("cur_ver")]
    public string CurVer { get; set; } = "";


    [JsonPropertyName("list")]
    public List<ZZZOfficialGachaPoolItem> List { get; set; } = new();

}


public class ZZZOfficialGachaPoolItem
{

    [JsonPropertyName("gacha_type")]
    public string GachaType { get; set; } = "";


    [JsonPropertyName("gacha_state")]
    public string GachaState { get; set; } = "";


    [JsonPropertyName("start_ts")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public long StartTs { get; set; }


    [JsonPropertyName("end_ts")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public long EndTs { get; set; }


    [JsonPropertyName("version")]
    public string Version { get; set; } = "";


    [JsonPropertyName("cur_records")]
    public List<ZZZOfficialGachaPullRecord> CurRecords { get; set; } = new();

}


public class ZZZOfficialGachaPullRecord
{

    [JsonPropertyName("item_id")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public int ItemId { get; set; }


    [JsonPropertyName("name")]
    public string Name { get; set; } = "";


    [JsonPropertyName("icon")]
    public string Icon { get; set; } = "";


    [JsonPropertyName("item_type")]
    public string ItemType { get; set; } = "";


    [JsonPropertyName("rarity")]
    public string Rarity { get; set; } = "";


    [JsonPropertyName("is_up")]
    public bool IsUp { get; set; }


    [JsonPropertyName("up_tag")]
    public string UpTag { get; set; } = "";


    [JsonPropertyName("count")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public int Count { get; set; }


    [JsonPropertyName("record_time")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public long RecordTime { get; set; }


    [JsonPropertyName("sort")]
    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
    public int Sort { get; set; }

}

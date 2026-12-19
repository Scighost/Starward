using Dapper;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using MiniExcelLibs;
using Starward.Core;
using Starward.Core.Gacha;
using Starward.Core.Gacha.Genshin;
using Starward.Core.Gacha.StarRail;
using Starward.Core.Gacha.ZZZ;
using Starward.Core.GameRecord;
using Starward.Core.GameRecord.ZZZ.GachaRecord;
using Starward.Features.Database;
using Starward.Features.Gacha.UIGF;
using Starward.Features.GameRecord.ZZZ;
using Starward.Helpers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.Gacha;

internal class ZZZGachaService : GachaLogService
{


    protected override GameBiz CurrentGameBiz { get; } = GameBiz.nap;

    protected override string GachaTableName { get; } = "ZZZGachaItem";


    private readonly GameRecordZZZService _gameRecordService;



    public ZZZGachaService(ILogger<ZZZGachaService> logger, ZZZGachaClient client, GameRecordZZZService gameRecordService) : base(logger, client)
    {
        _gameRecordService = gameRecordService;
    }


    private static void EnsureOfficialGachaTables(SqliteConnection dapper)
    {
        dapper.Execute("""
            CREATE TABLE IF NOT EXISTS ZZZOfficialGachaSummary
            (
                Uid           INTEGER NOT NULL,
                GachaType     INTEGER NOT NULL,
                TotalCount    INTEGER NOT NULL,
                SCount        INTEGER NOT NULL,
                UpCount       INTEGER NOT NULL,
                NextSCurTimes INTEGER NOT NULL,
                CurrentVer    TEXT    NOT NULL DEFAULT '',
                UpdatedAt     TEXT    NOT NULL,
                PRIMARY KEY (Uid, GachaType)
            );
            CREATE TABLE IF NOT EXISTS ZZZOfficialGachaRecord
            (
                Uid        INTEGER NOT NULL,
                GachaType  INTEGER NOT NULL,
                Sort       INTEGER NOT NULL,
                ItemId     INTEGER NOT NULL,
                Name       TEXT    NOT NULL,
                Icon       TEXT    NOT NULL DEFAULT '',
                ItemType   TEXT    NOT NULL DEFAULT '',
                Rarity     TEXT    NOT NULL DEFAULT 'S',
                IsUp       INTEGER NOT NULL DEFAULT 0,
                UpTag      TEXT    NOT NULL DEFAULT '',
                PullCount  INTEGER NOT NULL,
                RecordTime INTEGER NOT NULL,
                Version    TEXT    NOT NULL DEFAULT '',
                PRIMARY KEY (Uid, GachaType, Sort)
            );
            CREATE INDEX IF NOT EXISTS IX_ZZZOfficialGachaRecord_Uid_Type ON ZZZOfficialGachaRecord (Uid, GachaType);
            """);
    }


    public override List<long> GetUids()
    {
        using var dapper = DatabaseService.CreateConnection();
        EnsureOfficialGachaTables(dapper);
        return dapper.Query<long>("""
            SELECT Uid FROM ZZZGachaItem
            UNION
            SELECT Uid FROM ZZZOfficialGachaSummary
            ORDER BY Uid;
            """).ToList();
    }


    public bool HasLocalGachaLog(long uid)
    {
        using var dapper = DatabaseService.CreateConnection();
        return dapper.QueryFirstOrDefault<int>("SELECT 1 FROM ZZZGachaItem WHERE Uid = @uid LIMIT 1;", new { uid }) == 1;
    }


    public bool HasOfficialGachaStat(long uid)
    {
        using var dapper = DatabaseService.CreateConnection();
        EnsureOfficialGachaTables(dapper);
        return dapper.QueryFirstOrDefault<int>("SELECT 1 FROM ZZZOfficialGachaSummary WHERE Uid = @uid LIMIT 1;", new { uid }) == 1;
    }


    protected override List<GachaLogItemEx> GetGachaLogItemsByQueryType(IEnumerable<GachaLogItemEx> items, IGachaType type)
    {
        return type switch
        {
            _ => items.Where(x => x.GachaType == type.Value).ToList(),
        };
    }



    public override List<GachaLogItemEx> GetGachaLogItemEx(long uid)
    {
        using var dapper = DatabaseService.CreateConnection();
        var list = dapper.Query<GachaLogItemEx>("""
            SELECT item.*, info.Icon FROM ZZZGachaItem item LEFT JOIN ZZZGachaInfo info ON item.ItemId=Info.Id WHERE Uid=@uid ORDER BY item.Id;
            """, new { uid }).ToList();
        foreach (var type in QueryGachaTypes)
        {
            var l = GetGachaLogItemsByQueryType(list, type);
            int index = 0;
            int pity = 0;
            bool hasNoUp = GachaNoUp.Dictionary.TryGetValue($"{CurrentGameBiz}{type.Value}", out var noUp);
            foreach (var item in l)
            {
                item.Index = ++index;
                item.Pity = ++pity;
                if (item.RankType == 4)
                {
                    pity = 0;
                    item.HasUpItem = hasNoUp;
                    if (hasNoUp)
                    {
                        bool isUp = true;
                        if (noUp!.Items.TryGetValue(item.ItemId, out GachaNoUpItem? noUpItem))
                        {
                            foreach ((DateTime start, DateTime end) in noUpItem.NoUpTimes)
                            {
                                if (item.Time >= start && item.Time <= end)
                                {
                                    isUp = false;
                                    break;
                                }
                            }
                        }
                        item.IsUp = isUp;
                    }
                }
            }
        }
        return list;
    }



    public override async Task<long> GetGachaLogAsync(string url, bool all, string? lang = null, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        using var dapper = DatabaseService.CreateConnection();
        // 正在获取 uid
        progress?.Report(Lang.GachaLogService_GettingUid);
        var uid = await _client.GetUidByGachaUrlAsync(url);
        if (uid == 0)
        {
            // 该账号最近6个月没有抽卡记录
            progress?.Report(Lang.GachaLogService_ThisAccountHasNoGachaRecordsInTheLast6Months);
        }
        else
        {
            long endId = 0;
            if (!all)
            {
                endId = dapper.QueryFirstOrDefault<long>($"SELECT Id FROM {GachaTableName} WHERE Uid = @Uid ORDER BY Id DESC LIMIT 1;", new { Uid = uid });
                _logger.LogInformation($"Last gacha log id of uid {uid} is {endId}");
            }

            var internalProgress = new Progress<(IGachaType GachaType, int Page)>((x) => progress?.Report(string.Format(Lang.GachaLogService_GetGachaProgressText, x.GachaType.ToLocalization(), x.Page)));
            var list = (await _client.GetGachaLogAsync(url, endId, lang, internalProgress, cancellationToken)).ToList();
            if (cancellationToken.IsCancellationRequested)
            {
                throw new TaskCanceledException();
            }
            var oldCount = dapper.QueryFirstOrDefault<int>($"SELECT COUNT(*) FROM {GachaTableName} WHERE Uid = @Uid;", new { Uid = uid });
            InsertGachaLogItems(list);
            var newCount = dapper.QueryFirstOrDefault<int>($"SELECT COUNT(*) FROM {GachaTableName} WHERE Uid = @Uid;", new { Uid = uid });
            // 获取 {list.Count} 条记录，新增 {newCount - oldCount} 条记录
            progress?.Report(string.Format(Lang.GachaLogService_GetGachaResult, list.Count, newCount - oldCount));
        }
        return uid;
    }


    public async Task<long> GetGachaLogByGameRecordAsync(GameRecordRole role, bool all, string? lang = null, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        if (role is null)
        {
            throw new ArgumentNullException(nameof(role));
        }
        using var dapper = DatabaseService.CreateConnection();
        // 正在获取 uid
        progress?.Report(Lang.GachaLogService_GettingUid);
        long uid = role.Uid;
        if (uid == 0)
        {
            // 该账号最近6个月没有抽卡记录
            progress?.Report(Lang.GachaLogService_ThisAccountHasNoGachaRecordsInTheLast6Months);
            return 0;
        }

        // requestLanguage: global 场景下，用于更新 HoYoLAB 请求头语言。
        // recordLanguage: 用于本地落库语言标记与 item_type 映射规则（国服固定 zh-cn）。
        bool isGlobal = role.GameBiz?.EndsWith("_global", StringComparison.OrdinalIgnoreCase) ?? false;
        string recordLanguage = "zh-cn";
        string? requestLanguage = null;
        if (isGlobal)
        {
            string sourceLanguage = string.IsNullOrWhiteSpace(lang)
                ? System.Globalization.CultureInfo.CurrentUICulture.Name
                : lang;
            string normalizedLanguage = LanguageUtil.FilterLanguage(sourceLanguage);

            requestLanguage = normalizedLanguage;
            recordLanguage = normalizedLanguage;
        }

        long endId = 0;
        if (!all)
        {
            endId = dapper.QueryFirstOrDefault<long>($"SELECT Id FROM {GachaTableName} WHERE Uid = @Uid ORDER BY Id DESC LIMIT 1;", new { Uid = uid });
            _logger.LogInformation("Last gacha log id of uid {Uid} is {EndId}", uid, endId);
        }

        var list = new List<GachaLogItem>();
        foreach (IGachaType queryType in QueryGachaTypes)
        {
            ZZZGachaType gachaType = queryType.Value;
            bool stop = false;
            long? queryEndId = null;
            int page = 1;
            while (!stop)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(string.Format(Lang.GachaLogService_GetGachaProgressText, queryType.ToLocalization(), page));
                var data = await _gameRecordService.GetZZZGachaRecordAsync(role, gachaType, queryEndId, requestLanguage, cancellationToken);
                var pageItems = data.GachaItemList ?? new List<ZZZGachaRecordItem>();
                if (pageItems.Count == 0)
                {
                    break;
                }
                foreach (var item in pageItems)
                {
                    if (!all && endId > 0 && item.Id <= endId)
                    {
                        stop = true;
                        break;
                    }
                    list.Add(ToGachaLogItem(uid, gachaType, item, recordLanguage));
                }
                if (stop || !data.HasMore)
                {
                    break;
                }
                long nextEndId = pageItems.Last().Id;
                if (nextEndId <= 0 || nextEndId == queryEndId.GetValueOrDefault())
                {
                    _logger.LogWarning("ZZZ gacha_record paging is not advancing (Uid: {Uid}, GachaType: {GachaType}, EndId: {EndId}). Stop paging to avoid infinite loop.", uid, gachaType, nextEndId);
                    break;
                }
                queryEndId = nextEndId;
                page++;
            }
        }

        var oldCount = dapper.QueryFirstOrDefault<int>($"SELECT COUNT(*) FROM {GachaTableName} WHERE Uid = @Uid;", new { Uid = uid });
        InsertGachaLogItems(list);
        var newCount = dapper.QueryFirstOrDefault<int>($"SELECT COUNT(*) FROM {GachaTableName} WHERE Uid = @Uid;", new { Uid = uid });
        // 获取 {list.Count} 条记录，新增 {newCount - oldCount} 条记录
        progress?.Report(string.Format(Lang.GachaLogService_GetGachaResult, list.Count, newCount - oldCount));
        return uid;
    }


    public async Task<long> SyncOfficialGachaStatAsync(GameRecordRole role, string? lang = null, IProgress<string>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(role);
        progress?.Report(Lang.GachaLogService_GettingUid);
        long uid = role.Uid;
        if (uid == 0)
        {
            progress?.Report(Lang.ZZZGachaService_OfficialGachaStatEmpty);
            return 0;
        }

        bool isGlobal = role.GameBiz?.EndsWith("_global", StringComparison.OrdinalIgnoreCase) ?? false;
        string? requestLanguage = null;
        if (isGlobal)
        {
            string sourceLanguage = string.IsNullOrWhiteSpace(lang)
                ? System.Globalization.CultureInfo.CurrentUICulture.Name
                : lang;
            requestLanguage = LanguageUtil.FilterLanguage(sourceLanguage);
        }

        var index = await _gameRecordService.GetZZZOfficialGachaIndexAsync(role, requestLanguage, cancellationToken);
        var typeStats = index?.TypeStats ?? new List<ZZZOfficialGachaTypeStat>();
        if (typeStats.Count == 0 || typeStats.All(x => x.TotalCount <= 0))
        {
            progress?.Report(Lang.ZZZGachaService_OfficialGachaStatEmpty);
            return uid;
        }

        const int requestGapMs = 350;
        const int maxVersPerRequest = 10;
        string updatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        string currentVer = index?.CurVer ?? "";

        var summaryRows = new List<ZZZOfficialGachaSummaryRow>();
        var recordRows = new List<ZZZOfficialGachaRecordRow>();

        foreach (var stat in typeStats)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int gachaTypeValue = ZZZOfficialGachaTypeMapper.ParseGachaType(stat.GachaType);
            if (gachaTypeValue <= 0)
            {
                continue;
            }

            summaryRows.Add(new ZZZOfficialGachaSummaryRow
            {
                Uid = uid,
                GachaType = gachaTypeValue,
                TotalCount = Math.Max(0, stat.TotalCount),
                SCount = Math.Max(0, stat.SCount),
                UpCount = Math.Max(0, stat.UpCount),
                NextSCurTimes = Math.Max(0, stat.NextSCurTimes),
                CurrentVer = currentVer,
                UpdatedAt = updatedAt,
            });

            if (stat.TotalCount <= 0)
            {
                continue;
            }

            ZZZGachaType gachaType = gachaTypeValue;
            progress?.Report(string.Format(Lang.ZZZGachaService_SyncOfficialGachaStatProgress, gachaType.ToLocalization()));

            var pools = new List<ZZZOfficialGachaPoolItem>();
            var seenPoolKeys = new HashSet<string>(StringComparer.Ordinal);

            await Task.Delay(requestGapMs, cancellationToken);
            var curPoolData = await _gameRecordService.GetZZZOfficialGachaCurPoolStatAsync(role, gachaTypeValue, requestLanguage, cancellationToken);
            if (curPoolData?.List is not null)
            {
                foreach (var pool in curPoolData.List)
                {
                    string key = $"{pool.GachaType}|{pool.Version}|{pool.StartTs}|{pool.EndTs}";
                    if (seenPoolKeys.Add(key))
                    {
                        pools.Add(pool);
                    }
                }
            }

            var versions = (stat.HasDataVers ?? new List<string>())
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Distinct(StringComparer.Ordinal)
                .ToList();

            for (int offset = 0; offset < versions.Count; offset += maxVersPerRequest)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var batch = versions.GetRange(offset, Math.Min(maxVersPerRequest, versions.Count - offset));
                await Task.Delay(requestGapMs, cancellationToken);
                var histPoolData = await _gameRecordService.GetZZZOfficialGachaHistPoolStatAsync(role, gachaTypeValue, batch, requestLanguage, cancellationToken);
                if (histPoolData?.List is not null)
                {
                    foreach (var pool in histPoolData.List)
                    {
                        string key = $"{pool.GachaType}|{pool.Version}|{pool.StartTs}|{pool.EndTs}";
                        if (seenPoolKeys.Add(key))
                        {
                            pools.Add(pool);
                        }
                    }
                }
            }

            var seenSorts = new HashSet<int>();
            foreach (var pool in pools)
            {
                if (pool.CurRecords is null)
                {
                    continue;
                }
                foreach (var rec in pool.CurRecords)
                {
                    if (rec.Sort <= 0 || rec.ItemId <= 0 || !seenSorts.Add(rec.Sort))
                    {
                        continue;
                    }
                    recordRows.Add(new ZZZOfficialGachaRecordRow
                    {
                        Uid = uid,
                        GachaType = gachaTypeValue,
                        Sort = rec.Sort,
                        ItemId = rec.ItemId,
                        Name = rec.Name ?? "",
                        Icon = rec.Icon ?? "",
                        ItemType = rec.ItemType ?? "",
                        Rarity = string.IsNullOrWhiteSpace(rec.Rarity) ? "S" : rec.Rarity,
                        IsUp = rec.IsUp ? 1 : 0,
                        UpTag = rec.UpTag ?? "",
                        PullCount = Math.Max(0, rec.Count),
                        RecordTime = rec.RecordTime,
                        Version = pool.Version ?? "",
                    });
                }
            }
        }

        using var dapper = DatabaseService.CreateConnection();
        EnsureOfficialGachaTables(dapper);
        using var tx = dapper.BeginTransaction();
        dapper.Execute("DELETE FROM ZZZOfficialGachaSummary WHERE Uid = @uid;", new { uid }, tx);
        dapper.Execute("DELETE FROM ZZZOfficialGachaRecord WHERE Uid = @uid;", new { uid }, tx);
        if (summaryRows.Count > 0)
        {
            dapper.Execute("""
                INSERT OR REPLACE INTO ZZZOfficialGachaSummary (Uid, GachaType, TotalCount, SCount, UpCount, NextSCurTimes, CurrentVer, UpdatedAt)
                VALUES (@Uid, @GachaType, @TotalCount, @SCount, @UpCount, @NextSCurTimes, @CurrentVer, @UpdatedAt);
                """, summaryRows, tx);
        }
        if (recordRows.Count > 0)
        {
            dapper.Execute("""
                INSERT OR REPLACE INTO ZZZOfficialGachaRecord (Uid, GachaType, Sort, ItemId, Name, Icon, ItemType, Rarity, IsUp, UpTag, PullCount, RecordTime, Version)
                VALUES (@Uid, @GachaType, @Sort, @ItemId, @Name, @Icon, @ItemType, @Rarity, @IsUp, @UpTag, @PullCount, @RecordTime, @Version);
                """, recordRows, tx);
        }
        tx.Commit();

        int totalPulls = summaryRows.Sum(x => x.TotalCount);
        progress?.Report(string.Format(Lang.ZZZGachaService_SyncOfficialGachaStatResult, totalPulls, recordRows.Count));
        return uid;
    }


    public (List<GachaTypeStats> GachaStats, List<GachaLogItemEx> ItemStats) GetOfficialGachaTypeStats(long uid)
    {
        var statsList = new List<GachaTypeStats>();
        var allSItems = new List<GachaLogItemEx>();
        using var dapper = DatabaseService.CreateConnection();
        EnsureOfficialGachaTables(dapper);

        var summaries = dapper.Query<ZZZOfficialGachaSummaryRow>(
            "SELECT * FROM ZZZOfficialGachaSummary WHERE Uid = @uid;", new { uid }).ToDictionary(x => x.GachaType);
        if (summaries.Count == 0)
        {
            return (statsList, allSItems);
        }

        var records = dapper.Query<ZZZOfficialGachaRecordRow>("""
            SELECT r.*, COALESCE(NULLIF(r.Icon, ''), info.Icon, '') AS Icon
            FROM ZZZOfficialGachaRecord r
            LEFT JOIN ZZZGachaInfo info ON r.ItemId = info.Id
            WHERE r.Uid = @uid
            ORDER BY r.GachaType, r.Sort;
            """, new { uid }).GroupBy(x => x.GachaType).ToDictionary(g => g.Key, g => g.ToList());

        foreach (IGachaType type in QueryGachaTypes)
        {
            if (!summaries.TryGetValue(type.Value, out var summary) || summary.TotalCount <= 0)
            {
                continue;
            }

            records.TryGetValue(type.Value, out var typeRecords);
            typeRecords ??= new List<ZZZOfficialGachaRecordRow>();
            bool hasNoUp = GachaNoUp.Dictionary.TryGetValue($"{CurrentGameBiz}{type.Value}", out _);

            var sItems = new List<GachaLogItemEx>(typeRecords.Count);
            foreach (var rec in typeRecords)
            {
                DateTime itemTime = rec.RecordTime > 0
                    ? DateTimeOffset.FromUnixTimeSeconds(rec.RecordTime).ToLocalTime().DateTime
                    : DateTime.Now;
                var item = new GachaLogItemEx
                {
                    Uid = uid,
                    Id = rec.Sort,
                    GachaType = type.Value,
                    ItemId = rec.ItemId,
                    Name = rec.Name,
                    Icon = rec.Icon,
                    ItemType = rec.ItemType,
                    RankType = 4,
                    Count = 1,
                    Time = itemTime,
                    Index = rec.Sort,
                    Pity = rec.PullCount,
                    HasUpItem = hasNoUp,
                    IsUp = rec.IsUp != 0,
                };
                sItems.Add(item);
                allSItems.Add(item);
            }

            int sCount = summary.SCount > 0 ? summary.SCount : sItems.Count;
            int upCount = hasNoUp ? (summary.UpCount > 0 ? summary.UpCount : sItems.Count(x => x.IsUp)) : 0;
            int pity5 = Math.Clamp(summary.NextSCurTimes, 0, summary.TotalCount);
            int settledPulls = Math.Max(0, summary.TotalCount - pity5);

            DateTime fallbackTime = DateTime.TryParse(summary.UpdatedAt, out var parsedUpdated) ? parsedUpdated : DateTime.Now;
            DateTime startTime = sItems.Count > 0 ? sItems.First().Time : fallbackTime;
            DateTime endTime = sItems.Count > 0 ? sItems.Last().Time : fallbackTime;

            var stats = new GachaTypeStats
            {
                GachaType = type.Value,
                GachaTypeText = type.ToLocalization(),
                Count = summary.TotalCount,
                Count_5 = sCount,
                Count_5_Up = upCount,
                Count_4 = 0,
                Count_3 = 0,
                Ratio_5 = (double)sCount / summary.TotalCount,
                Ratio_4 = 0,
                Ratio_3 = 0,
                Pity_5 = pity5,
                Pity_4 = 0,
                Average_5 = sCount > 0 ? (double)settledPulls / sCount : 0,
                Average_5_Up = upCount > 0 ? (double)settledPulls / upCount : 0,
                StartTime = startTime,
                EndTime = endTime,
                List_5 = sItems.AsEnumerable().Reverse().ToList(),
                List_4 = new List<GachaLogItemEx>(),
            };

            stats.List_5.Insert(0, new GachaLogItemEx
            {
                Name = Lang.GachaStatsCard_Pity,
                Pity = stats.Pity_5,
                Time = endTime,
                HasUpItem = hasNoUp,
            });

            statsList.Add(stats);
        }

        var groupStats = allSItems
            .GroupBy(x => x.ItemId)
            .Select(g =>
            {
                var first = g.First();
                first.ItemCount = g.Count();
                return first;
            })
            .OrderByDescending(x => x.RankType)
            .ThenByDescending(x => x.ItemCount)
            .ThenByDescending(x => x.Time)
            .ToList();

        return (statsList, groupStats);
    }


    /// <summary>
    /// 仅在显示层合并本地逐条记录与官方调频统计，不修改任何数据库表。
    /// - 总抽数、S 级历史与 UP 统计优先采用官方全量统计，并补齐官方快照之后本地新增的 S 级记录；
    /// - A/B 级统计、保底与概率保留本地逐条记录口径，避免被官方全量抽数稀释。
    /// </summary>
    public (List<GachaTypeStats> GachaStats, List<GachaLogItemEx> ItemStats) GetMergedGachaTypeStats(long uid)
    {
        var (localStatsList, localGroupStats) = GetGachaTypeStats(uid);
        var (officialStatsList, officialGroupStats) = GetOfficialGachaTypeStats(uid);

        if (officialStatsList.Count == 0)
        {
            return (localStatsList, localGroupStats);
        }
        if (localStatsList.Count == 0)
        {
            return (officialStatsList, officialGroupStats);
        }

        var localMap = localStatsList.ToDictionary(x => x.GachaType);
        var officialMap = officialStatsList.ToDictionary(x => x.GachaType);
        var mergedStatsList = new List<GachaTypeStats>();
        var mergedSItemsForGroup = new List<GachaLogItemEx>();

        foreach (IGachaType type in QueryGachaTypes)
        {
            localMap.TryGetValue(type.Value, out var local);
            officialMap.TryGetValue(type.Value, out var official);

            if (official is null && local is null)
            {
                continue;
            }
            if (official is null)
            {
                mergedStatsList.Add(local!);
                mergedSItemsForGroup.AddRange((local!.List_5 ?? new List<GachaLogItemEx>()).Where(x => x.ItemId > 0));
                continue;
            }
            if (local is null)
            {
                mergedStatsList.Add(official);
                mergedSItemsForGroup.AddRange((official.List_5 ?? new List<GachaLogItemEx>()).Where(x => x.ItemId > 0));
                continue;
            }

            var officialS = (official.List_5 ?? new List<GachaLogItemEx>()).Where(x => x.ItemId > 0).ToList();
            var localS = (local.List_5 ?? new List<GachaLogItemEx>()).Where(x => x.ItemId > 0).ToList();
            bool hasNoUp = GachaNoUp.Dictionary.TryGetValue($"{CurrentGameBiz}{type.Value}", out _);

            DateTime? officialLatestSTime = officialS.Count > 0 ? officialS.Max(x => x.Time) : null;
            var newerLocalS = new List<GachaLogItemEx>();
            foreach (var item in localS)
            {
                bool alreadyInOfficial = officialS.Any(o =>
                    o.ItemId == item.ItemId && Math.Abs((o.Time - item.Time).TotalSeconds) <= 2);
                if (!alreadyInOfficial && (officialLatestSTime is null || item.Time > officialLatestSTime.Value))
                {
                    newerLocalS.Add(item);
                }
            }

            var combinedS = newerLocalS
                .Concat(officialS)
                .OrderByDescending(x => x.Time)
                .ThenByDescending(x => x.Id)
                .ToList();

            int totalCount = official.Count;
            int sCount = official.Count_5 + newerLocalS.Count;
            int upCount = hasNoUp
                ? official.Count_5_Up + newerLocalS.Count(x => x.IsUp)
                : 0;
            int pity5 = newerLocalS.Count > 0 ? local.Pity_5 : official.Pity_5;
            if (newerLocalS.Count > 0)
            {
                int addedPulls = newerLocalS.Sum(x => x.Pity) + Math.Max(0, local.Pity_5 - official.Pity_5);
                if (addedPulls > 0)
                {
                    totalCount += addedPulls;
                }
            }
            int settledPulls = Math.Max(0, totalCount - pity5);
            DateTime startTime = official.StartTime < local.StartTime ? official.StartTime : local.StartTime;
            DateTime endTime = official.EndTime > local.EndTime ? official.EndTime : local.EndTime;

            var merged = new GachaTypeStats
            {
                GachaType = type.Value,
                GachaTypeText = type.ToLocalization(),
                Count = totalCount,
                Count_5 = sCount,
                Count_5_Up = upCount,
                Ratio_5 = totalCount > 0 ? (double)sCount / totalCount : 0,
                // A/B 级数据仅存在于本地逐条记录中，保留本地口径的概率与保底
                Count_4 = local.Count_4,
                Count_3 = local.Count_3,
                Ratio_4 = local.Ratio_4,
                Ratio_3 = local.Ratio_3,
                Pity_4 = local.Pity_4,
                List_4 = local.List_4 ?? new List<GachaLogItemEx>(),
                Pity_5 = pity5,
                Average_5 = sCount > 0 ? (double)settledPulls / sCount : 0,
                Average_5_Up = upCount > 0 ? (double)settledPulls / upCount : 0,
                StartTime = startTime,
                EndTime = endTime,
                List_5 = combinedS,
            };

            merged.List_5.Insert(0, new GachaLogItemEx
            {
                Name = Lang.GachaStatsCard_Pity,
                Pity = merged.Pity_5,
                Time = endTime,
                HasUpItem = hasNoUp,
            });

            mergedStatsList.Add(merged);
            mergedSItemsForGroup.AddRange(combinedS);
        }

        var mergedGroupS = mergedSItemsForGroup
            .GroupBy(x => x.ItemId)
            .Select(g =>
            {
                var first = g.First();
                first.ItemCount = g.Count();
                return first;
            });

        var localNonSGroup = localGroupStats.Where(x => x.RankType < 4);

        var mergedGroupStats = mergedGroupS
            .Concat(localNonSGroup)
            .OrderByDescending(x => x.RankType)
            .ThenByDescending(x => x.ItemCount)
            .ThenByDescending(x => x.Time)
            .ToList();

        return (mergedStatsList, mergedGroupStats);
    }


    public override (List<GachaTypeStats> GachaStats, List<GachaLogItemEx> ItemStats) GetGachaTypeStats(long uid)
    {
        var statsList = new List<GachaTypeStats>();
        var groupStats = new List<GachaLogItemEx>();
        using var dapper = DatabaseService.CreateConnection();
        var allItems = GetGachaLogItemEx(uid);
        if (allItems.Count > 0)
        {
            foreach (IGachaType type in QueryGachaTypes)
            {
                var list = GetGachaLogItemsByQueryType(allItems, type);
                if (list.Count == 0)
                {
                    continue;
                }
                var stats = new GachaTypeStats
                {
                    GachaType = type.Value,
                    GachaTypeText = type.ToLocalization(),
                    Count = list.Count,
                    Count_5_Up = list.Count(x => x.RankType == 4 && x.IsUp),
                    Count_5 = list.Count(x => x.RankType == 4),
                    Count_4 = list.Count(x => x.RankType == 3),
                    Count_3 = list.Count(x => x.RankType == 2),
                    StartTime = list.First().Time,
                    EndTime = list.Last().Time
                };
                stats.Ratio_5 = (double)stats.Count_5 / stats.Count;
                stats.Ratio_4 = (double)stats.Count_4 / stats.Count;
                stats.Ratio_3 = (double)stats.Count_3 / stats.Count;
                stats.List_5 = list.Where(x => x.RankType == 4).Reverse().ToList();
                stats.List_4 = list.Where(x => x.RankType == 3).Reverse().ToList();
                stats.Pity_5 = list.Last().Pity;
                if (list.Last().RankType == 4)
                {
                    stats.Pity_5 = 0;
                }
                stats.Average_5 = (double)(stats.Count - stats.Pity_5) / stats.Count_5;
                stats.Pity_4 = list.Count - 1 - list.FindLastIndex(x => x.RankType == 3);

                if (stats.Count_5_Up > 0)
                {
                    int c = stats.Count - stats.Pity_5;
                    stats.Average_5_Up = (double)c / stats.Count_5_Up;
                }

                int pity_4 = 0;
                foreach (var item in list)
                {
                    pity_4++;
                    if (item.RankType == 3)
                    {
                        item.Pity = pity_4;
                        pity_4 = 0;
                    }
                }

                statsList.Add(stats);
                if (CurrentGameBiz == GameBiz.hk4e && type.Value == GenshinGachaType.NoviceWish && stats.Count == 20)
                {
                    continue;
                }
                else if (CurrentGameBiz == GameBiz.hkrpg && type.Value == StarRailGachaType.DepartureWarp && stats.Count == 50)
                {
                    continue;
                }
                else
                {
                    stats.List_5.Insert(0, new GachaLogItemEx
                    {
                        Name = Lang.GachaStatsCard_Pity,
                        Pity = stats.Pity_5,
                        Time = list.Last().Time,
                        HasUpItem = GachaNoUp.Dictionary.TryGetValue($"{CurrentGameBiz}{type.Value}", out _),
                    });
                    stats.List_4.Insert(0, new GachaLogItemEx
                    {
                        Name = Lang.GachaStatsCard_Pity,
                        Pity = stats.Pity_4,
                        Time = list.Last().Time,
                        HasUpItem = GachaNoUp.Dictionary.TryGetValue($"{CurrentGameBiz}{type.Value}", out _),
                    });
                }
            }
            groupStats = allItems.GroupBy(x => x.ItemId)
                                 .Select(x => { var item = x.First(); item.ItemCount = x.Count(); return item; })
                                 .OrderByDescending(x => x.RankType)
                                 .ThenByDescending(x => x.ItemCount)
                                 .ThenByDescending(x => x.Time)
                                 .ToList();
        }
        return (statsList, groupStats);
    }




    protected override int InsertGachaLogItems(List<GachaLogItem> items)
    {
        using var dapper = DatabaseService.CreateConnection();
        using var t = dapper.BeginTransaction();
        var affect = dapper.Execute("""
            INSERT OR REPLACE INTO ZZZGachaItem (Uid, Id, Name, Time, ItemId, ItemType, RankType, GachaType, Count, Lang)
            VALUES (@Uid, @Id, @Name, @Time, @ItemId, @ItemType, @RankType, @GachaType, @Count, @Lang);
            """, items, t);
        t.Commit();
        return affect;
    }



    public override async Task ExportGachaLogAsync(long uid, string file, string format)
    {
        if (format is "excel")
        {
            await ExportAsExcelAsync(uid, file);
        }
        else
        {
            await ExportAsJsonAsync(uid, file);
        }
    }



    private async Task ExportAsJsonAsync(long uid, string output)
    {
        using var dapper = DatabaseService.CreateConnection();
        var list = dapper.Query<ZZZGachaItem>($"SELECT * FROM {GachaTableName} WHERE Uid = @uid ORDER BY Id;", new { uid }).ToList();
        DateTimeOffset time = DateTimeOffset.Now;
        var uigfObj = new UIGF3File<ZZZGachaItem>
        {
            Info = new UIAF3FileInfo
            {
                Uid = uid,
                Lang = list.Last().Lang ?? "",
                ExportTimestamp = time.ToUnixTimeSeconds(),
                ExportTime = time.ToString("yyyy-MM-dd HH:mm:ss"),
                ExportAppVersion = AppConfig.AppVersion,
            },
            List = list,
        };
        using FileStream fs = File.Create(output);
        await JsonSerializer.SerializeAsync(fs, uigfObj, AppConfig.JsonSerializerOptions);
    }


    private async Task ExportAsExcelAsync(long uid, string output)
    {
        using var dapper = DatabaseService.CreateConnection();
        var list = GetGachaLogItemEx(uid);
        var template = Path.Combine(AppContext.BaseDirectory, @"Assets\Template\ZZZGachaLog.xlsx");
        if (File.Exists(template))
        {
            await MiniExcel.SaveAsByTemplateAsync(output, template, new { list });
        }
    }




    public override long ImportGachaLog(string file)
    {
        var str = File.ReadAllText(file);
        var obj = JsonSerializer.Deserialize<UIGF3File<ZZZGachaItem>>(str);
        if (obj != null)
        {
            string lang = obj.Info.Lang ?? "";
            long uid = obj.Info.Uid;
            foreach (var item in obj.List)
            {
                if (item.Lang is null)
                {
                    item.Lang = lang;
                }
                if (item.Uid == 0)
                {
                    item.Uid = uid;
                }
            }
            var count = InsertGachaLogItems(obj.List.ToList<GachaLogItem>());
            // 成功导入调频记录 {count} 条
            InAppToast.MainWindow?.Success($"Uid {obj.Info.Uid}", string.Format(Lang.ZZZGachaService_ImportSignalSearchRecordsSuccessfully, count), 5000);
            return obj.Info.Uid;
        }
        return 0;
    }



    public override async Task<string> UpdateGachaInfoAsync(GameBiz gameBiz, string lang, CancellationToken cancellationToken = default)
    {
        var data = await _client.GetZZZGachaInfoAsync(gameBiz, lang, cancellationToken);
        using var dapper = DatabaseService.CreateConnection();
        using var t = dapper.BeginTransaction();
        const string insertSql = """
            INSERT OR REPLACE INTO ZZZGachaInfo (Id, Name, Icon, Rarity, ElementType, Profession)
            VALUES (@Id, @Name, @Icon, @Rarity, @ElementType, @Profession);
            """;
        dapper.Execute(insertSql, data.List, t);
        t.Commit();
        return data.Language;
    }


    public override async Task<(string Language, int Count)> ChangeGachaItemNameAsync(GameBiz gameBiz, string lang, CancellationToken cancellationToken = default)
    {
        lang = await UpdateGachaInfoAsync(gameBiz, lang, cancellationToken);
        using var dapper = DatabaseService.CreateConnection();
        int count = dapper.Execute("""
             INSERT OR REPLACE INTO ZZZGachaItem (Uid, Id, Name, Time, ItemId, ItemType, RankType, GachaType, Count, Lang)
             SELECT item.Uid, item.Id, info.Name, Time, ItemId, ItemType, RankType, GachaType, Count, @Lang
             FROM ZZZGachaItem item INNER JOIN ZZZGachaInfo info ON item.ItemId = info.Id;
             """, new { Lang = lang });
        return (lang, count);
    }



    private static GachaLogItem ToGachaLogItem(long uid, ZZZGachaType gachaType, ZZZGachaRecordItem item, string language)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (uid == 0)
        {
            throw new ArgumentException("Uid cannot be 0.", nameof(uid));
        }
        if (gachaType.Value == 0)
        {
            throw new ArgumentException("GachaType cannot be 0.", nameof(gachaType));
        }
        if (item.Id == 0)
        {
            throw new ArgumentException("Id cannot be 0.", nameof(item));
        }
        if (item.ItemId == 0)
        {
            throw new ArgumentException("ItemId cannot be 0.", nameof(item));
        }
        if (item.Date == default)
        {
            throw new ArgumentException("Date cannot be default value.", nameof(item));
        }
        if (string.IsNullOrWhiteSpace(item.ItemName))
        {
            throw new ArgumentException("ItemName cannot be null or empty.", nameof(item));
        }
        if (string.IsNullOrWhiteSpace(item.ItemType))
        {
            throw new ArgumentException("ItemType cannot be null or empty.", nameof(item));
        }
        if (string.IsNullOrWhiteSpace(item.Rarity))
        {
            throw new ArgumentException("Rarity cannot be null or empty.", nameof(item));
        }
        if (string.IsNullOrWhiteSpace(language))
        {
            throw new ArgumentException("Language cannot be null or empty.", nameof(language));
        }

        int rankType = item.Rarity.ToUpperInvariant() switch
        {
            "S" => 4,
            "A" => 3,
            "B" => 2,
            _ => 0,
        };
        if (rankType == 0)
        {
            throw new ArgumentException($"Invalid rarity value: {item.Rarity}.", nameof(item));
        }

        bool isChinese = language.StartsWith("zh", StringComparison.OrdinalIgnoreCase);

        return new ZZZGachaItem
        {
            Uid = uid,
            Id = item.Id,
            GachaType = gachaType,
            Name = item.ItemName,
            ItemType = item.ItemType.ToUpperInvariant() switch
            {
                "ITEM_TYPE_AVATAR" => isChinese ? "代理人" : item.ItemType,
                "ITEM_TYPE_WEAPON" => isChinese ? "音擎" : item.ItemType,
                "ITEM_TYPE_BANGBOO" => isChinese ? "邦布" : item.ItemType,
                _ => item.ItemType,
            },
            RankType = rankType,
            Time = item.Date,
            ItemId = item.ItemId,
            Count = 1,
            Lang = language,
        };
    }




    private class UIGFObj
    {
        public UIGFObj() { }

        public UIGFObj(long uid, List<ZZZGachaItem> list)
        {
            this.info = new UIGFInfo(uid, list);
            this.list = list;
        }

        public UIGFInfo info { get; set; }

        public List<ZZZGachaItem> list { get; set; }
    }


    private class UIGFInfo
    {
        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)]
        public long uid { get; set; }

        public string lang { get; set; }

        public int region_time_zone { get; set; } = 0;

        [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString)]
        public long export_timestamp { get; set; }

        public string export_app { get; set; } = "Starward";

        public string export_app_version { get; set; } = AppConfig.AppVersion ?? "";

        public string uigf_version { get; set; } = "v1.0";

        public UIGFInfo() { }

        public UIGFInfo(long uid, List<ZZZGachaItem> list)
        {
            this.uid = uid;
            lang = list.FirstOrDefault()?.Lang ?? "";
            export_timestamp = DateTimeOffset.Now.ToUnixTimeSeconds();
        }
    }


    private sealed class ZZZOfficialGachaSummaryRow
    {
        public long Uid { get; set; }
        public int GachaType { get; set; }
        public int TotalCount { get; set; }
        public int SCount { get; set; }
        public int UpCount { get; set; }
        public int NextSCurTimes { get; set; }
        public string CurrentVer { get; set; } = "";
        public string UpdatedAt { get; set; } = "";
    }


    private sealed class ZZZOfficialGachaRecordRow
    {
        public long Uid { get; set; }
        public int GachaType { get; set; }
        public int Sort { get; set; }
        public int ItemId { get; set; }
        public string Name { get; set; } = "";
        public string Icon { get; set; } = "";
        public string ItemType { get; set; } = "";
        public string Rarity { get; set; } = "S";
        public int IsUp { get; set; }
        public string UpTag { get; set; } = "";
        public int PullCount { get; set; }
        public long RecordTime { get; set; }
        public string Version { get; set; } = "";
    }


}

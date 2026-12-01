using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Starward.Core;
using Starward.Core.GameRecord;
using Starward.Core.GameRecord.Widget;
using Starward.Features.GameRecord;
using Starward.Features.GameRecord.Genshin;
using Starward.Features.GameRecord.StarRail;
using Starward.Features.GameRecord.ZZZ;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.Widget;

internal sealed class WidgetDataService
{

    private const int MaxSetupAccounts = 6;


    private readonly GameRecordRoleService _roleService;

    private readonly GameRecordGenshinService _genshinService;

    private readonly GameRecordStarRailService _starRailService;

    private readonly GameRecordZZZService _zzzService;

    private readonly ILogger<WidgetDataService> _logger;



    public WidgetDataService(IServiceProvider serviceProvider, ILogger<WidgetDataService> logger)
    {
        _roleService = serviceProvider.GetRequiredService<GameRecordRoleService>();
        _genshinService = serviceProvider.GetRequiredService<GameRecordGenshinService>();
        _starRailService = serviceProvider.GetRequiredService<GameRecordStarRailService>();
        _zzzService = serviceProvider.GetRequiredService<GameRecordZZZService>();
        _logger = logger;
    }



    public List<GameRecordRole> GetRoles(GameWidgetDefinition definition)
    {
        var list = new List<GameRecordRole>();
        foreach (GameBiz biz in definition.Bizs)
        {
            try
            {
                list.AddRange(GameRecordRoleService.GetGameRoles(biz));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Read game roles failed for {Biz}", biz.Value);
            }
        }

        return list
            .GroupBy(x => (x.GameBiz, x.Uid))
            .Select(x => x.First())
            .OrderByDescending(x => !string.IsNullOrWhiteSpace(x.Cookie))
            .ThenBy(x => x.GameBiz.EndsWith("_cn", StringComparison.Ordinal) ? 0 : x.GameBiz.EndsWith("_global", StringComparison.Ordinal) ? 1 : 2)
            .ThenBy(x => x.Uid)
            .ToList();
    }



    public GameRecordRole? FindRole(GameWidgetDefinition definition, string? biz, long uid)
    {
        if (uid <= 0)
        {
            return null;
        }
        List<GameRecordRole> roles = GetRoles(definition);
        return roles.FirstOrDefault(x => x.Uid == uid && string.Equals(x.GameBiz, biz, StringComparison.Ordinal))
            ?? roles.FirstOrDefault(x => x.Uid == uid);
    }



    public WidgetPayload BuildSetup(GameWidgetDefinition? game, IReadOnlyList<GameRecordRole> roles)
    {
        var accounts = new JsonArray();
        if (game is not null)
        {
            foreach (GameRecordRole role in roles.Take(MaxSetupAccounts))
            {
                accounts.Add(new JsonObject
                {
                    ["label"] = BuildRoleLabel(role),
                    ["uid"] = role.Uid.ToString(CultureInfo.InvariantCulture),
                });
            }
        }

        var data = new JsonObject
        {
            ["selectionStage"] = game is null ? "game" : "account",
            ["gameTitle"] = game?.Title ?? "",
            ["hasAccounts"] = accounts.Count > 0,
            ["accounts"] = accounts,
        };

        return new WidgetPayload(WidgetTemplate.GetSetupTemplate(), data.ToJsonString(), true);
    }



    public async Task<WidgetPayload> BuildAsync(GameWidgetDefinition definition, GameRecordRole? role, bool forceUpdate, IReadOnlyList<string> backgroundIds, string? excludeBackgroundId, CancellationToken cancellationToken)
    {
        if (role is null)
        {
            return BuildMessage(Lang.Widget_NoGameAccount, Lang.Widget_OpenStarwardBindAHoYoLABAccountAndRefreshTheDailyNoteFirst);
        }

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            object dailyNote = await FetchAsync(definition, role, forceUpdate, timeout.Token);
            WidgetCardModel model = WidgetCardBuilder.Build(definition, role, dailyNote);

            WidgetBackgroundImage? background = await GetBackgroundAsync(definition, role, backgroundIds, excludeBackgroundId, timeout.Token);
            string? avatar = WidgetImageUrlProvider.GetAvatar(role);
            string? cardImage = await WidgetCardImageRenderer.RenderAsync(definition, model, background, avatar, timeout.Token);
            if (!string.IsNullOrWhiteSpace(cardImage))
            {
                return new WidgetPayload(WidgetTemplate.GetImageTemplate(), WidgetTemplate.BuildImageData(cardImage), false, background?.Id);
            }

            string fallbackAvatar = WidgetImageUrlProvider.GetAvatar(role) ?? "";
            string data = BuildData(definition, model, fallbackAvatar);
            return new WidgetPayload(WidgetTemplate.GetCardTemplate(), data, false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("Build widget data for {Definition} ({Biz}, {Uid}) timed out", definition.Key, role.GameBiz, role.Uid);
            return BuildMessage(role.Nickname, Lang.Widget_DailyNoteUnavailable);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (NotSupportedException ex)
        {
            _logger.LogWarning(ex, "Build widget data for {Definition} failed", definition.Key);
            return BuildMessage(role.Nickname, Lang.Widget_ThisServerDoesNotSupportDailyNotes);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Build widget data for {Definition} ({Biz}, {Uid}) failed", definition.Key, role.GameBiz, role.Uid);
            return BuildMessage(role.Nickname, BuildErrorMessage(ex));
        }
    }



    public static WidgetPayload BuildMessage(string? title, string message, bool placeholder = false)
    {
        string data = WidgetTemplate.BuildMessageData(title ?? "", message ?? "");
        return new WidgetPayload(WidgetTemplate.GetEmptyTemplate(), data, placeholder) { IsMessage = true };
    }



    private static string BuildRoleLabel(GameRecordRole role)
    {
        string nickname = string.IsNullOrWhiteSpace(role.Nickname) ? role.Uid.ToString(CultureInfo.InvariantCulture) : role.Nickname;
        string region = string.IsNullOrWhiteSpace(role.RegionName) ? role.Region : role.RegionName;
        return string.IsNullOrWhiteSpace(region) ? $"{nickname} \u00b7 Lv.{role.Level}" : $"{nickname} \u00b7 {region} Lv.{role.Level}";
    }



    private async Task<object> FetchAsync(GameWidgetDefinition definition, GameRecordRole role, bool forceUpdate, CancellationToken cancellationToken)
    {
        try
        {
            return await FetchCoreAsync(definition, role, forceUpdate, cancellationToken);
        }
        catch (miHoYoApiException ex) when (ex.ReturnCode is -100 or 10001)
        {
            _logger.LogInformation(ex, "Daily note login expired for {Biz}, {Uid}; refreshing the role cookie", role.GameBiz, role.Uid);
            await _roleService.UpdateGameRoleAsync(role, cancellationToken);
            GameRecordRole? updated = FindRole(definition, role.GameBiz, role.Uid);
            if (updated is not null)
            {
                role = updated;
            }
            return await FetchCoreAsync(definition, role, true, cancellationToken);
        }
    }



    private Task<object> FetchCoreAsync(GameWidgetDefinition definition, GameRecordRole role, bool forceUpdate, CancellationToken cancellationToken)
    {
        if (GameBiz.TryParse(role.GameBiz, out GameBiz gameBiz) && gameBiz.IsBilibili())
        {
            throw new NotSupportedException("Bilibili server is not supported by the daily note API.");
        }
        return definition.Game switch
        {
            GameBiz.hk4e => FetchGenshinAsync(role, forceUpdate, cancellationToken),
            GameBiz.hkrpg => FetchStarRailAsync(role, forceUpdate, cancellationToken),
            GameBiz.nap => FetchZzzAsync(role, forceUpdate, cancellationToken),
            _ => throw new NotSupportedException($"Game '{definition.Game}' is not supported."),
        };
    }



    private async Task<object> FetchGenshinAsync(GameRecordRole role, bool forceUpdate, CancellationToken cancellationToken)
    {
        return await _genshinService.GetGenshinDailyNoteAsync(role, forceUpdate, cancellationToken);
    }



    private async Task<object> FetchStarRailAsync(GameRecordRole role, bool forceUpdate, CancellationToken cancellationToken)
    {
        return await _starRailService.GetStarRailDailyNoteAsync(role, forceUpdate, cancellationToken);
    }



    private async Task<object> FetchZzzAsync(GameRecordRole role, bool forceUpdate, CancellationToken cancellationToken)
    {
        return await _zzzService.GetZZZDailyNoteAsync(role, forceUpdate, cancellationToken);
    }



    /// <summary>
    /// Returns the account's background catalog. The game record service
    /// caches the list; a forced refresh bypasses that cache and is used by
    /// the selection window so the user always sees the current list.
    /// </summary>
    public Task<List<WidgetBackgroundImage>> GetBackgroundsAsync(GameWidgetDefinition definition, GameRecordRole role, bool forceUpdate, CancellationToken cancellationToken)
    {
        return definition.Game switch
        {
            GameBiz.hk4e => _genshinService.GetWidgetBackgroundAsync(role, forceUpdate, cancellationToken),
            GameBiz.hkrpg => _starRailService.GetWidgetBackgroundAsync(role, forceUpdate, cancellationToken),
            GameBiz.nap => _zzzService.GetWidgetBackgroundAsync(role, forceUpdate, cancellationToken),
            _ => throw new NotSupportedException($"Game '{definition.Game}' is not supported."),
        };
    }



    /// <summary>
    /// Picks the background for this refresh. Selected ids that exist in the
    /// catalog are preferred; when none are selected or none match, the first
    /// catalog image is used. Multiple matches rotate randomly and avoid
    /// repeating the previous image.
    /// </summary>
    private async Task<WidgetBackgroundImage?> GetBackgroundAsync(GameWidgetDefinition definition, GameRecordRole role, IReadOnlyList<string> selectedIds, string? excludeBackgroundId, CancellationToken cancellationToken)
    {
        List<WidgetBackgroundImage> items;
        try
        {
            items = await GetBackgroundsAsync(definition, role, false, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Fetch widget backgrounds for {Definition} ({Biz}) failed", definition.Key, role.GameBiz);
            return null;
        }

        List<WidgetBackgroundImage> candidates = items
            .Where(x => !string.IsNullOrWhiteSpace(x.Url))
            .ToList();
        if (candidates.Count == 0)
        {
            return null;
        }

        HashSet<string> selected = selectedIds
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .ToHashSet(StringComparer.Ordinal);
        List<WidgetBackgroundImage> pool = selected.Count == 0
            ? []
            : candidates.Where(x => selected.Contains(x.Id)).ToList();
        if (pool.Count == 0)
        {
            return candidates[0];
        }
        if (pool.Count == 1)
        {
            return pool[0];
        }
        if (!string.IsNullOrWhiteSpace(excludeBackgroundId))
        {
            List<WidgetBackgroundImage> withoutPrevious = pool
                .Where(x => !string.Equals(x.Id, excludeBackgroundId, StringComparison.Ordinal))
                .ToList();
            if (withoutPrevious.Count > 0)
            {
                pool = withoutPrevious;
            }
        }
        return pool[Random.Shared.Next(pool.Count)];
    }



    private string BuildData(GameWidgetDefinition definition, WidgetCardModel model, string avatar)
    {
        var data = new JsonObject
        {
            ["gameTitle"] = definition.Title,
            ["staminaIcon"] = WidgetImageUrlProvider.GetStaminaIcon(definition),
            ["updatedAt"] = model.UpdatedAt,
            ["nickname"] = model.Nickname,
            ["level"] = model.Level,
            ["region"] = model.Region,
            ["avatar"] = avatar,
            ["stamina"] = model.Stamina,
            ["staminaMax"] = model.StaminaMax,
            ["isFull"] = model.IsFull,
            ["refillTime"] = model.RefillTime,
            ["refillDays"] = model.RefillDays,
        };

        for (int i = 0; i < 7; i++)
        {
            WidgetNoteRow? row = i < model.Notes.Count ? model.Notes[i] : null;
            string prefix = $"note{i + 1}";
            data[prefix + "Label"] = row?.Label ?? "";
            data[prefix + "Value"] = row?.Value ?? "";
            data[prefix + "Icon"] = row is null ? "" : WidgetImageUrlProvider.GetNoteIcon(definition, row.IconKey);
            data[prefix + "Color"] = row?.Color ?? "default";
            data[prefix + "Numeric"] = row?.Numeric ?? false;
        }

        return data.ToJsonString();
    }



    private string BuildErrorMessage(Exception exception)
    {
        if (exception is miHoYoApiException apiException)
        {
            return $"{Lang.Widget_DailyNoteUnavailable} ({apiException.ReturnCode})";
        }
        return Lang.Widget_DailyNoteUnavailable;
    }



}

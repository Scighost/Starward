using Starward.Core;
using Starward.Core.Localization;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Starward.Features.Widget;

/// <summary>
/// The single widget definition declared in the sparse package manifest.
/// </summary>
internal static class WidgetDefinition
{

    public const string Id = "Starward_RealtimeNotes";

}



/// <summary>
/// Static description of one game supported by the widget. The manifest only
/// declares <see cref="WidgetDefinition"/>, so this is game metadata rather
/// than a widget definition.
/// </summary>
internal sealed class GameWidgetDefinition
{

    /// <summary>
    /// Stable key derived from <see cref="GameBiz"/>, for example <c>genshin</c>.
    /// </summary>
    public required string Key { get; init; }

    /// <summary>
    /// Game part of <see cref="GameBiz"/>, for example <c>hk4e</c>.
    /// </summary>
    public required string Game { get; init; }

    /// <summary>
    /// Localized game name. Resolved on every read because the widget provider
    /// can switch language without restarting.
    /// </summary>
    public string Title => Game switch
    {
        GameBiz.hk4e => CoreLang.Game_GenshinImpact,
        GameBiz.hkrpg => CoreLang.Game_HonkaiStarRail,
        GameBiz.nap => CoreLang.Game_ZZZ,
        _ => Key,
    };

    /// <summary>
    /// Fallback background color for the letter avatar, as an RGB hex string
    /// without a leading '#'.
    /// </summary>
    public required string PlaceholderColor { get; init; }

    /// <summary>
    /// Game record servers supported by the widget. Only miHoYo (cn) and
    /// HoYoLAB (global) provide the daily note and background APIs; Bilibili
    /// is a game channel without its own record server.
    /// </summary>
    public required GameBiz[] Bizs { get; init; }



    public static readonly GameWidgetDefinition Genshin = new()
    {
        Key = "genshin",
        Game = GameBiz.hk4e,
        PlaceholderColor = "1f6feb",
        Bizs = [GameBiz.hk4e_cn, GameBiz.hk4e_global],
    };


    public static readonly GameWidgetDefinition StarRail = new()
    {
        Key = "starrail",
        Game = GameBiz.hkrpg,
        PlaceholderColor = "7c3aed",
        Bizs = [GameBiz.hkrpg_cn, GameBiz.hkrpg_global],
    };


    public static readonly GameWidgetDefinition Zzz = new()
    {
        Key = "zzz",
        Game = GameBiz.nap,
        PlaceholderColor = "d97706",
        Bizs = [GameBiz.nap_cn, GameBiz.nap_global],
    };



    public static IReadOnlyList<GameWidgetDefinition> All { get; } = [Genshin, StarRail, Zzz];



    public static bool TryGet(string? key, out GameWidgetDefinition definition)
    {
        foreach (var item in All)
        {
            if (string.Equals(item.Key, key, StringComparison.Ordinal))
            {
                definition = item;
                return true;
            }
        }
        definition = null!;
        return false;
    }



    public static GameWidgetDefinition? FindByBiz(string? biz)
    {
        if (string.IsNullOrWhiteSpace(biz))
        {
            return null;
        }
        return All.FirstOrDefault(x => x.Bizs.Any(item => string.Equals(item.Value, biz, StringComparison.OrdinalIgnoreCase)));
    }


}

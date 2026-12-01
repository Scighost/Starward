using Starward.Core.GameRecord;
using System;

namespace Starward.Features.Widget;

/// <summary>
/// Builds image values for widget data. Note and stamina icons are inlined
/// from <c>Assets/Widget</c> as PNG data URIs; the account avatar comes from
/// the game-record data. Background images are selected by
/// <see cref="WidgetDataService"/> and loaded by <see cref="WidgetRenderAssets"/>.
/// </summary>
internal static class WidgetImageUrlProvider
{

    /// <summary>
    /// Avatar for the bitmap card. Returns <see langword="null"/> when the
    /// account has no usable head icon, so the painter draws a letter instead.
    /// The text fallback substitutes an empty string, which hides the avatar
    /// column in the template.
    /// </summary>
    public static string? GetAvatar(GameRecordRole role)
    {
        return IsHttpUrl(role.HeadIcon) ? role.HeadIcon : null;
    }



    public static string GetStaminaIcon(GameWidgetDefinition definition)
    {
        return WidgetLocalAssets.GetStaminaIconDataUri(definition);
    }



    public static string GetNoteIcon(GameWidgetDefinition definition, string key)
    {
        return WidgetLocalAssets.GetNoteIconDataUri(definition, key);
    }



    private static bool IsHttpUrl(string? value)
    {
        return !string.IsNullOrWhiteSpace(value)
            && Uri.TryCreate(value, UriKind.Absolute, out Uri? uri)
            && (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                || string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase));
    }

}

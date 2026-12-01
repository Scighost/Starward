using System;
using System.Collections.Concurrent;
using System.IO;

namespace Starward.Features.Widget;

/// <summary>
/// Locally shipped widget images. The bitmap card and the text fallback use
/// the same PNGs from <c>Assets/Widget</c>.
/// </summary>
internal static class WidgetLocalAssets
{

    private const string AssetFolder = "Widget";

    private static readonly ConcurrentDictionary<string, string> _dataUris = new(StringComparer.OrdinalIgnoreCase);



    public static string? GetAssetPath(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return null;
        }
        string path = Path.Combine(AppContext.BaseDirectory, "Assets", AssetFolder, fileName);
        return File.Exists(path) ? path : null;
    }



    public static string GetNoteIconFileName(GameWidgetDefinition definition, string key)
    {
        return $"{definition.Key}-{key}.png";
    }



    public static string GetStaminaIconFileName(GameWidgetDefinition definition)
    {
        return $"{definition.Key}-stamina.png";
    }



    public static string GetNoteIconDataUri(GameWidgetDefinition definition, string key)
    {
        return GetDataUri(GetNoteIconFileName(definition, key));
    }



    public static string GetStaminaIconDataUri(GameWidgetDefinition definition)
    {
        return GetDataUri(GetStaminaIconFileName(definition));
    }



    private static string GetDataUri(string fileName)
    {
        return _dataUris.GetOrAdd(fileName, static name =>
        {
            try
            {
                string? path = GetAssetPath(name);
                if (path is null)
                {
                    Serilog.Log.Warning("Widget image not found: {FileName}", name);
                    return "";
                }
                return "data:image/png;base64," + Convert.ToBase64String(File.ReadAllBytes(path));
            }
            catch (Exception ex)
            {
                Serilog.Log.Error(ex, "Read widget image {FileName} failed", name);
                return "";
            }
        });
    }

}

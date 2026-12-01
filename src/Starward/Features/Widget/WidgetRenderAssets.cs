using Microsoft.Graphics.Canvas;
using Starward.Helpers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.Widget;

/// <summary>
/// Loads the local icon set and the remote artwork used by the bitmap card.
/// Note and stamina icons ship flat inside <c>Assets/Widget</c>; backgrounds
/// and avatars go through <see cref="FileCache"/>.
/// </summary>
internal static class WidgetRenderAssets
{

    private static readonly Lock _lock = new();

    private static readonly Dictionary<string, CanvasBitmap> _localBitmaps = new(StringComparer.OrdinalIgnoreCase);

    private static CanvasDevice? _bitmapDevice;



    public static string? GetNoteIconPath(GameWidgetDefinition definition, string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }
        return WidgetLocalAssets.GetAssetPath(WidgetLocalAssets.GetNoteIconFileName(definition, key));
    }



    public static string? GetStaminaIconPath(GameWidgetDefinition definition)
    {
        return WidgetLocalAssets.GetAssetPath(WidgetLocalAssets.GetStaminaIconFileName(definition));
    }



    public static CanvasBitmap? LoadLocal(CanvasDevice device, string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }
        lock (_lock)
        {
            if (!ReferenceEquals(_bitmapDevice, device))
            {
                _bitmapDevice = device;
                _localBitmaps.Clear();
            }
            if (_localBitmaps.TryGetValue(path, out CanvasBitmap? cached))
            {
                return cached;
            }
        }

        CanvasBitmap bitmap;
        try
        {
            bitmap = CanvasBitmap.LoadAsync(device, path).AsTask().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Load widget icon {Path} failed", path);
            return null;
        }

        lock (_lock)
        {
            if (!ReferenceEquals(_bitmapDevice, device))
            {
                bitmap.Dispose();
                return null;
            }
            if (_localBitmaps.TryGetValue(path, out CanvasBitmap? existing))
            {
                bitmap.Dispose();
                return existing;
            }
            _localBitmaps[path] = bitmap;
            return bitmap;
        }
    }



    public static async Task<CanvasBitmap?> LoadRemoteAsync(CanvasDevice device, string? url, CancellationToken cancellationToken)
    {
        string? normalizedUrl = NormalizeUrl(url);
        if (normalizedUrl is null)
        {
            return null;
        }
        string? path;
        try
        {
            path = await FileCache.GetFromCacheAsync(normalizedUrl, throwOnError: true, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Download widget artwork {Url} failed", normalizedUrl);
            return null;
        }
        if (path is null)
        {
            return null;
        }
        try
        {
            return await CanvasBitmap.LoadAsync(device, path).AsTask(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Load widget artwork {Url} failed", normalizedUrl);
            return null;
        }
    }



    private static string? NormalizeUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }
        string value = url.Trim();
        if (value.StartsWith("//", StringComparison.Ordinal))
        {
            value = "https:" + value;
        }
        if (Uri.TryCreate(value, UriKind.Absolute, out Uri? uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            return value;
        }
        return null;
    }



}

using Microsoft.Graphics.Canvas;
using Starward.Core.GameRecord.Widget;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Starward.Features.Widget;

/// <summary>
/// Renders the live widget card to a PNG in the cache folder and returns a
/// <c>file://</c> URI for the Adaptive Card background image.
/// </summary>
internal static class WidgetCardImageRenderer
{

    private static readonly Lock _deviceLock = new();

    private static CanvasDevice? _device;

    private static long _lastTimestamp;



    public static async Task<string?> RenderAsync(GameWidgetDefinition definition, WidgetCardModel model, WidgetBackgroundImage? background, string? avatarUrl, CancellationToken cancellationToken)
    {
        try
        {
            string directory = Path.Combine(AppConfig.CacheFolder, "widget");
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, $"card-{model.GameBiz}-{model.Uid}-{NextTimestamp()}.png");
            await RenderToFileAsync(definition, model, background, avatarUrl, path, cancellationToken).ConfigureAwait(false);
            TrimCards(directory);
            return ToFileUri(path);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Serilog.Log.Error(ex, "Render widget card for {Game} failed", definition.Key);
            return null;
        }
    }



    /// <summary>
    /// Returns a strictly increasing Unix-second timestamp so cards rendered
    /// in parallel for the same account never write to the same file.
    /// </summary>
    private static long NextTimestamp()
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        while (true)
        {
            long last = Interlocked.Read(ref _lastTimestamp);
            long next = Math.Max(now, last + 1);
            if (Interlocked.CompareExchange(ref _lastTimestamp, next, last) == last)
            {
                return next;
            }
        }
    }



    private static async Task RenderToFileAsync(GameWidgetDefinition definition, WidgetCardModel model, WidgetBackgroundImage? background, string? avatarUrl, string path, CancellationToken cancellationToken)
    {
        CanvasDevice device = GetDevice();
        CanvasBitmap? backgroundBitmap = null;
        CanvasBitmap? avatarBitmap = null;
        try
        {
            backgroundBitmap = await WidgetRenderAssets.LoadRemoteAsync(device, background?.Url, cancellationToken).ConfigureAwait(false);
            avatarBitmap = await WidgetRenderAssets.LoadRemoteAsync(device, avatarUrl, cancellationToken).ConfigureAwait(false);

            string temporary = path + ".tmp";
            try
            {
                using (var target = new CanvasRenderTarget(device, WidgetCardPainter.Width, WidgetCardPainter.Height, 96f))
                {
                    using (CanvasDrawingSession session = target.CreateDrawingSession())
                    {
                        session.Clear(WidgetPalette.Black);
                        WidgetCardPainter.Paint(session, device, definition, model, background, backgroundBitmap, avatarBitmap);
                    }
                    await target.SaveAsync(temporary, CanvasBitmapFileFormat.Png).AsTask(cancellationToken).ConfigureAwait(false);
                }
                File.Move(temporary, path, true);
            }
            finally
            {
                if (File.Exists(temporary))
                {
                    try
                    {
                        File.Delete(temporary);
                    }
                    catch
                    {
                        // Cache cleanup is best effort.
                    }
                }
            }
            Serilog.Log.Information("Rendered widget card {Path} game={Game} background={Background}", path, definition.Key, background?.Name ?? "fallback");
        }
        catch
        {
            ResetDevice(device);
            throw;
        }
        finally
        {
            backgroundBitmap?.Dispose();
            avatarBitmap?.Dispose();
        }
    }



    private static CanvasDevice GetDevice()
    {
        lock (_deviceLock)
        {
            if (_device is not null)
            {
                return _device;
            }
            try
            {
                _device = CanvasDevice.GetSharedDevice();
            }
            catch (Exception ex)
            {
                Serilog.Log.Warning(ex, "Win2D shared device failed, using software rendering");
                _device = new CanvasDevice(forceSoftwareRenderer: true);
            }
            return _device;
        }
    }



    private static void ResetDevice(CanvasDevice device)
    {
        lock (_deviceLock)
        {
            if (ReferenceEquals(_device, device))
            {
                _device = null;
            }
        }
    }



    private static void TrimCards(string directory)
    {
        try
        {
            var files = new DirectoryInfo(directory).GetFiles("card-*.png");
            if (files.Length <= 40)
            {
                return;
            }
            Array.Sort(files, (a, b) => a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc));
            for (int i = 0; i < files.Length - 30; i++)
            {
                files[i].Delete();
            }
        }
        catch
        {
            // Cache cleanup is best effort.
        }
    }



    /// <summary>
    /// The Widgets Board expects literal path characters in the file URI. A
    /// percent-encoded URI (for example a space as %20) does not render, so do
    /// not use Uri.AbsoluteUri.
    /// </summary>
    private static string ToFileUri(string path) => "file:///" + path.Replace('\\', '/');

}

using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.Graphics.Canvas.Text;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Numerics;
using Windows.UI;
using Windows.UI.Text;

namespace Starward.Features.Widget;

internal enum WidgetTextAlign
{
    Left,
    Center,
    Right,
}



internal sealed class WidgetTextSegment
{

    public string Text { get; init; } = "";

    public float Size { get; init; }

    public bool Bold { get; init; }

    public Color Color { get; init; } = WidgetPalette.White;

    /// <summary>Line height of this text run, in pixels.</summary>
    public float LineHeight { get; init; }

    /// <summary>Horizontal gap before this segment, in pixels.</summary>
    public float GapBefore { get; init; }

}



internal readonly record struct WidgetTextShadow(float Blur, Color Color, float OffsetX, float OffsetY);



internal sealed class WidgetPreparedLine : IDisposable
{

    private readonly List<WidgetPreparedRun> _runs;


    public WidgetPreparedLine(List<WidgetPreparedRun> runs, float width)
    {
        _runs = runs;
        Width = width;
    }


    public float Width { get; }


    public void Draw(CanvasDrawingSession session, float x, float top)
    {
        foreach (WidgetPreparedRun run in _runs)
        {
            session.DrawTextLayout(run.Layout, new Vector2(x + run.X, top + run.Top), run.Color);
        }
    }


    public void Dispose()
    {
        foreach (WidgetPreparedRun run in _runs)
        {
            run.Layout.Dispose();
        }
    }

}



internal sealed class WidgetPreparedRun
{

    public CanvasTextLayout Layout { get; init; } = null!;

    public float X { get; init; }

    public float Top { get; init; }

    public Color Color { get; init; }

}



internal static class WidgetTextPainter
{

    /// <summary>
    /// Natural baseline and line height of a font face. They depend on the
    /// family, size, weight and UI culture, so they are cached instead of
    /// measuring a probe layout for every segment of every card.
    /// </summary>
    private static readonly ConcurrentDictionary<(string Culture, string Family, float Size, bool Bold), (float Baseline, float Height)> _naturalMetrics = new();



    public static WidgetPreparedLine Prepare(CanvasDevice device, IReadOnlyList<WidgetTextSegment> segments)
    {
        var prepared = new List<(CanvasTextLayout Layout, float X, float Baseline, Color Color)>();
        float cursor = 0;
        float lineBaseline = 0;

        try
        {
            foreach (WidgetTextSegment segment in segments)
            {
                cursor += segment.GapBefore;
                if (string.IsNullOrEmpty(segment.Text))
                {
                    continue;
                }

                float lineHeight = segment.LineHeight > 0 ? segment.LineHeight : segment.Size;
                (CanvasTextLayout layout, float width, float baseline) = CreateRunLayout(device, segment.Text, WidgetPalette.FontFamily, segment.Size, segment.Bold, lineHeight);
                prepared.Add((layout, cursor, baseline, segment.Color));
                cursor += width;
                lineBaseline = Math.Max(lineBaseline, baseline);
            }
        }
        catch
        {
            foreach ((CanvasTextLayout layout, _, _, _) in prepared)
            {
                layout.Dispose();
            }
            throw;
        }

        var runs = new List<WidgetPreparedRun>(prepared.Count);
        foreach ((CanvasTextLayout layout, float x, float baseline, Color color) in prepared)
        {
            runs.Add(new WidgetPreparedRun
            {
                Layout = layout,
                X = x,
                Top = lineBaseline - baseline,
                Color = color,
            });
        }
        return new WidgetPreparedLine(runs, cursor);
    }



    public static float Measure(CanvasDevice device, IReadOnlyList<WidgetTextSegment> segments)
    {
        using WidgetPreparedLine line = Prepare(device, segments);
        return line.Width;
    }



    public static float Draw(CanvasDrawingSession session, CanvasDevice device, IReadOnlyList<WidgetTextSegment> segments, float x, float top, WidgetTextAlign align = WidgetTextAlign.Left, float right = 0, float center = 0)
    {
        using WidgetPreparedLine line = Prepare(device, segments);
        float drawX = align switch
        {
            WidgetTextAlign.Right => right - line.Width,
            WidgetTextAlign.Center => center - line.Width / 2f,
            _ => x,
        };
        line.Draw(session, drawX, top);
        return line.Width;
    }



    public static void DrawWithShadow(CanvasDrawingSession session, CanvasDevice device, IReadOnlyList<(List<WidgetTextSegment> Segments, float X, float Top)> lines, IReadOnlyList<WidgetTextShadow> shadows)
    {
        using var commandList = new CanvasCommandList(device);
        var prepared = new List<(WidgetPreparedLine Line, float X, float Top)>();
        try
        {
            using (CanvasDrawingSession commandSession = commandList.CreateDrawingSession())
            {
                commandSession.TextAntialiasing = CanvasTextAntialiasing.ClearType;
                foreach ((List<WidgetTextSegment> segments, float x, float top) in lines)
                {
                    WidgetPreparedLine line = Prepare(device, segments);
                    prepared.Add((line, x, top));
                    line.Draw(commandSession, x, top);
                }
            }

            foreach (WidgetTextShadow shadow in shadows)
            {
                using var effect = new ShadowEffect
                {
                    Source = commandList,
                    BlurAmount = shadow.Blur,
                    ShadowColor = shadow.Color,
                };
                session.DrawImage(effect, new Vector2(shadow.OffsetX, shadow.OffsetY));
            }

            session.DrawImage(commandList);
        }
        finally
        {
            foreach (var item in prepared)
            {
                item.Line.Dispose();
            }
        }
    }



    private static (CanvasTextLayout Layout, float Width, float Baseline) CreateRunLayout(CanvasDevice device, string text, string family, float size, bool bold, float lineHeight)
    {
        (float naturalBaseline, float naturalHeight) = GetNaturalMetrics(device, family, size, bold);

        float lineBoxBaseline = (lineHeight - naturalHeight) / 2f + naturalBaseline;
        float baselineInLine = Math.Clamp(lineBoxBaseline, 0f, lineHeight);

        using CanvasTextFormat format = WidgetPalette.CreateFormat(family, size, bold, lineHeight);
        format.LineSpacingBaseline = baselineInLine;

        var layout = new CanvasTextLayout(device, text, format, float.MaxValue, float.MaxValue);
        try
        {
            float baseline = layout.LineMetrics.Length > 0 ? layout.LineMetrics[0].Baseline : lineBoxBaseline;
            float width;
            try
            {
                Vector2 caret = layout.GetCaretPosition(text.Length, false);
                width = caret.X;
            }
            catch
            {
                width = (float)layout.LayoutBoundsIncludingTrailingWhitespace.Width;
            }
            if (width <= 0)
            {
                width = (float)layout.LayoutBoundsIncludingTrailingWhitespace.Width;
            }
            return (layout, width, baseline);
        }
        catch
        {
            layout.Dispose();
            throw;
        }
    }



    private static (float Baseline, float Height) GetNaturalMetrics(CanvasDevice device, string family, float size, bool bold)
    {
        string culture = System.Globalization.CultureInfo.CurrentUICulture.Name;
        return _naturalMetrics.GetOrAdd((culture, family, size, bold), key =>
        {
            var format = new CanvasTextFormat
            {
                FontFamily = key.Family,
                FontSize = key.Size,
                FontWeight = WidgetPalette.Weight(key.Bold),
                FontStyle = FontStyle.Normal,
                FontStretch = FontStretch.Normal,
                WordWrapping = CanvasWordWrapping.NoWrap,
                LocaleName = key.Culture,
                LineSpacingMode = CanvasLineSpacingMode.Default,
            };
            using (format)
            using (var probe = new CanvasTextLayout(device, "Ag", format, float.MaxValue, float.MaxValue))
            {
                if (probe.LineMetrics.Length > 0)
                {
                    return (probe.LineMetrics[0].Baseline, probe.LineMetrics[0].Height);
                }
            }
            return (key.Size * 0.8f, key.Size * 1.25f);
        });
    }

}

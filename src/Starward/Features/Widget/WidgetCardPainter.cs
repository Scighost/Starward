using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using Starward.Core.GameRecord.Widget;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Windows.Foundation;
using Windows.UI;

namespace Starward.Features.Widget;

/// <summary>
/// Paints the 300x304 widget design at 2x into a 600x608 bitmap.
/// </summary>
internal static class WidgetCardPainter
{

    public const float Width = 600f;

    public const float Height = 608f;

    private const float S = 2f;



    private sealed class PanelStyle
    {

        public float X { get; init; }

        public float Y { get; init; } = 354f;

        public float W { get; init; }

        public float H { get; init; } = 244f;

        public float Radius { get; init; } = 32f;

        public float PadLeft { get; init; } = 20f;

        public float PadRight { get; init; } = 20f;

        public float PadTop { get; init; } = 10f;

        public float RowHeight { get; init; } = 56f;

        public float IconSize { get; init; } = 34f;

        public float IconGap { get; init; } = 12f;

        public float TitleSize { get; init; } = 26f;

        public float TitleLine { get; init; } = 30f;

        public float ValueSize { get; init; } = 28f;

        public float ValueLine { get; init; } = 28f;

        public bool Zzz { get; init; }

    }



    private sealed record NoteItem(string Label, string? IconPath, List<WidgetTextSegment> ValueSegments);



    public static void Paint(CanvasDrawingSession session, CanvasDevice device, GameWidgetDefinition definition, WidgetCardModel model, WidgetBackgroundImage? background, CanvasBitmap? backgroundBitmap, CanvasBitmap? avatarBitmap)
    {
        session.TextAntialiasing = CanvasTextAntialiasing.ClearType;
        switch (definition.Key)
        {
            case "starrail":
                PaintStarRail(session, device, definition, model, background, backgroundBitmap, avatarBitmap);
                break;
            case "zzz":
                PaintZzz(session, device, definition, model, background, backgroundBitmap, avatarBitmap);
                break;
            default:
                PaintGenshin(session, device, definition, model, background, backgroundBitmap, avatarBitmap);
                break;
        }
    }



    // -----------------------------------------------------------------------
    // Game layouts
    // -----------------------------------------------------------------------

    private static void PaintGenshin(CanvasDrawingSession session, CanvasDevice device, GameWidgetDefinition definition, WidgetCardModel model, WidgetBackgroundImage? background, CanvasBitmap? backgroundBitmap, CanvasBitmap? avatarBitmap)
    {
        Color baseColor = GetBackgroundColor(definition, background);
        using var baseLayer = CreateArtLayer(device, backgroundBitmap, baseColor, tint: true);
        session.DrawImage(baseLayer);

        DrawAccountChip(session, device, definition, model, avatarBitmap);
        DrawUpdatedAt(session, device, model);

        WidgetNoteRow? daily = model.Notes.FirstOrDefault(x => x.IconKey == "daily");
        List<WidgetNoteRow> rows = model.Notes.Where(x => x.IconKey != "daily").Take(5).ToList();

        DrawStaminaTop(session, device, definition, model, daily, showDaily: true);
        DrawNotesPanel(session, device, definition, rows, new PanelStyle { X = 14f, W = 572f });
    }



    private static void PaintStarRail(CanvasDrawingSession session, CanvasDevice device, GameWidgetDefinition definition, WidgetCardModel model, WidgetBackgroundImage? background, CanvasBitmap? backgroundBitmap, CanvasBitmap? avatarBitmap)
    {
        Color baseColor = GetBackgroundColor(definition, background);
        using var baseLayer = CreateArtLayer(device, backgroundBitmap, baseColor, tint: true);
        session.DrawImage(baseLayer);

        DrawAccountChip(session, device, definition, model, avatarBitmap);
        DrawUpdatedAt(session, device, model);
        DrawStaminaTop(session, device, definition, model, daily: null, showDaily: false);
        DrawNotesPanel(session, device, definition, model.Notes.Take(4).ToList(), new PanelStyle { X = 14f, W = 572f });
    }



    private static void PaintZzz(CanvasDrawingSession session, CanvasDevice device, GameWidgetDefinition definition, WidgetCardModel model, WidgetBackgroundImage? background, CanvasBitmap? backgroundBitmap, CanvasBitmap? avatarBitmap)
    {
        Color baseColor = GetBackgroundColor(definition, background);
        CanvasBitmap? letter = WidgetRenderAssets.LoadLocal(device, WidgetLocalAssets.GetAssetPath("zzz-letter-987x293.png"));
        using var baseLayer = CreateArtLayer(device, backgroundBitmap, baseColor, tint: false, letter);
        session.DrawImage(baseLayer);

        // The lower part of the card fades from transparent to the base
        // color. The note panel is drawn on top, so the fade is mostly
        // visible above it and around its rounded corners.
        DrawZzzBottomFade(session, device, baseColor);

        using (CanvasGeometry lightBase = CreateZzzLightBase(device))
        {
            session.FillGeometry(lightBase, WidgetPalette.FromHex(0x2D2D2B, 0.89));
        }

        DrawAccountChip(session, device, definition, model, avatarBitmap);
        DrawUpdatedAt(session, device, model);

        List<WidgetNoteRow> features = model.Notes
            .Where(x => x.IconKey is "survey" or "active")
            .Take(2)
            .ToList();
        List<WidgetNoteRow> rows = model.Notes
            .Where(x => x.IconKey is not "survey" and not "active")
            .Take(4)
            .ToList();

        DrawZzzInfo(session, device, definition, model, features);
        DrawNotesPanel(session, device, definition, rows, new PanelStyle { X = 12f, W = 576f, PadLeft = 18f, PadRight = 18f, Zzz = true });
    }



    // -----------------------------------------------------------------------
    // Background
    // -----------------------------------------------------------------------

    private static CanvasCommandList CreateArtLayer(CanvasDevice device, CanvasBitmap? backgroundBitmap, Color baseColor, bool tint, CanvasBitmap? letterWatermark = null)
    {
        var layer = new CanvasCommandList(device);
        try
        {
            using (CanvasDrawingSession session = layer.CreateDrawingSession())
            {
                session.Clear(baseColor);
                if (letterWatermark is not null)
                {
                    DrawZzzLetterWatermark(session, letterWatermark);
                }
                if (backgroundBitmap is not null)
                {
                    DrawArt(session, backgroundBitmap);
                }
                if (tint)
                {
                    DrawArtTint(session, device, baseColor);
                }
            }
            return layer;
        }
        catch
        {
            layer.Dispose();
            throw;
        }
    }



    private static Color GetBackgroundColor(GameWidgetDefinition definition, WidgetBackgroundImage? background)
    {
        Color fallback = definition.Key switch
        {
            "starrail" => WidgetPalette.FromHex(0x44174D),
            "zzz" => WidgetPalette.FromHex(0xC77DFB),
            _ => WidgetPalette.FromHex(0x172248),
        };
        return WidgetPalette.FromHex(background?.Color, fallback);
    }



    private static void DrawArt(CanvasDrawingSession session, CanvasBitmap bitmap)
    {
        float imageHeight = (float)(bitmap.Size.Height / bitmap.Size.Width * Width);
        session.DrawImage(bitmap, new Rect(0, 0, Width, imageHeight), bitmap.Bounds, 1f, CanvasImageInterpolation.HighQualityCubic);
    }



    /// <summary>
    /// Places the ZZZ letter watermark 49 px from the top with a height of
    /// 86 px in the 300x304 design; the card is drawn at 2x.
    /// </summary>
    private static void DrawZzzLetterWatermark(CanvasDrawingSession session, CanvasBitmap bitmap)
    {
        const float top = 49f * S;
        const float height = 86f * S;
        session.DrawImage(bitmap, new Rect(0, top, Width, height), bitmap.Bounds, 1f, CanvasImageInterpolation.HighQualityCubic);
    }



    /// <summary>
    /// Background tint: an alpha ramp over the first 71.6% of the card,
    /// followed by a solid base. The whole layer is filled in one pass so the
    /// ramp meets the solid color exactly at the boundary, avoiding a bright
    /// one-pixel seam across the note panel.
    /// </summary>
    private static void DrawArtTint(CanvasDrawingSession session, CanvasDevice device, Color color)
    {
        const double fadeRatio = 0.716;
        (double Position, double Alpha)[] curve =
        {
            (0.00, 0), (0.20, 0), (0.30, 22), (0.37, 43), (0.44, 66),
            (0.49, 91), (0.54, 112), (0.57, 135), (0.61, 158), (0.64, 178),
            (0.67, 196), (0.70, 211), (0.74, 226), (0.79, 239), (0.85, 247),
            (0.92, 252), (1.00, 255),
        };
        var stops = new CanvasGradientStop[curve.Length + 1];
        for (int i = 0; i < curve.Length; i++)
        {
            stops[i] = new CanvasGradientStop
            {
                Position = (float)(curve[i].Position * fadeRatio),
                Color = Color.FromArgb((byte)Math.Round(curve[i].Alpha), color.R, color.G, color.B),
            };
        }
        stops[^1] = new CanvasGradientStop
        {
            Position = 1f,
            Color = Color.FromArgb(255, color.R, color.G, color.B),
        };

        using var brush = new CanvasLinearGradientBrush(device, stops)
        {
            StartPoint = new Vector2(0, 0),
            EndPoint = new Vector2(0, Height),
        };
        session.FillRectangle(0, 0, Width, Height, brush);
    }



    /// <summary>
    /// The ZZZ bottom fade: starts at 197/345 of the card height and runs
    /// linearly from the base color at alpha 0 to fully opaque. It is drawn
    /// over the artwork and below the note panel.
    /// </summary>
    private static void DrawZzzBottomFade(CanvasDrawingSession session, CanvasDevice device, Color color)
    {
        const float fadeStart = 197f;
        const float referenceHeight = 345f;
        float top = Height * (fadeStart / referenceHeight);
        var stops = new[]
        {
            new CanvasGradientStop
            {
                Position = 0f,
                Color = Color.FromArgb(0, color.R, color.G, color.B),
            },
            new CanvasGradientStop
            {
                Position = 1f,
                Color = Color.FromArgb(255, color.R, color.G, color.B),
            },
        };
        using var brush = new CanvasLinearGradientBrush(device, stops)
        {
            StartPoint = new Vector2(0, top),
            EndPoint = new Vector2(0, Height),
        };
        session.FillRectangle(0, top, Width, Height - top, brush);
    }



    // -----------------------------------------------------------------------
    // Top account chip and update time
    // -----------------------------------------------------------------------

    private static void DrawAccountChip(CanvasDrawingSession session, CanvasDevice device, GameWidgetDefinition definition, WidgetCardModel model, CanvasBitmap? avatarBitmap)
    {
        const float chipX = 12f * S;
        const float chipY = 7f * S;
        const float chipHeight = 30f * S;
        const float maxChipWidth = 160f * S;
        const float chipPaddingLeft = 2f * S;
        const float chipPaddingRight = 8f * S;
        const float avatarSize = 24f * S;
        const float gap = 5f * S;
        const float nameSize = 12f * S;
        const float nameLine = 1.1f * nameSize;
        const float chromeWidth = chipPaddingLeft + avatarSize + gap + chipPaddingRight;
        float nameMaxWidth = Math.Min(120f * S, maxChipWidth - chromeWidth);

        string name = TrimToWidth(device, model.Nickname, nameSize, false, nameLine, nameMaxWidth, WidgetPalette.White);
        var nameSegments = new List<WidgetTextSegment>
        {
            TextSegment(name, nameSize, WidgetPalette.White, nameLine),
        };
        float nameWidth = WidgetTextPainter.Measure(device, nameSegments);
        float chipWidth = Math.Min(maxChipWidth, chromeWidth + nameWidth);

        using CanvasGeometry chip = RoundedRect(device, chipX, chipY, chipWidth, chipHeight, chipHeight / 2f);
        session.FillGeometry(chip, WidgetPalette.BlackAlpha(0.50));

        float avatarLeft = chipX + chipPaddingLeft;
        float avatarTop = chipY + (chipHeight - avatarSize) / 2f;
        float centerX = avatarLeft + avatarSize / 2f;
        float centerY = avatarTop + avatarSize / 2f;
        float imageRadius = avatarSize / 2f - 2f;
        using CanvasGeometry imageCircle = CanvasGeometry.CreateCircle(device, centerX, centerY, imageRadius);
        session.FillGeometry(imageCircle, WidgetPalette.WhiteAlpha(0.08));

        if (avatarBitmap is not null)
        {
            using (session.CreateLayer(1f, imageCircle))
            {
                DrawAvatarCover(session, avatarBitmap, centerX - imageRadius, centerY - imageRadius, imageRadius * 2f);
            }
        }
        else
        {
            session.FillGeometry(imageCircle, WidgetPalette.FromHex(definition.PlaceholderColor, WidgetPalette.White));
            string initial = FirstTextElement(model.Nickname);
            if (initial.Length == 0)
            {
                initial = "?";
            }
            var initialSegments = new List<WidgetTextSegment>
            {
                TextSegment(initial, 24f, WidgetPalette.White, 26f, bold: true),
            };
            WidgetTextPainter.Draw(session, device, initialSegments, 0, centerY - 13f, WidgetTextAlign.Center, center: centerX);
        }

        float copyX = avatarLeft + avatarSize + gap;
        float copyTop = chipY + (chipHeight - nameLine) / 2f;
        WidgetTextPainter.Draw(session, device, nameSegments, copyX, copyTop);
    }



    private static void DrawAvatarCover(CanvasDrawingSession session, CanvasBitmap bitmap, float x, float y, float size)
    {
        float scale = Math.Max(size / (float)bitmap.Size.Width, size / (float)bitmap.Size.Height);
        float sourceSize = size / scale;
        var source = new Rect((bitmap.Size.Width - sourceSize) / 2f, (bitmap.Size.Height - sourceSize) / 2f, sourceSize, sourceSize);
        session.DrawImage(bitmap, new Rect(x, y, size, size), source, 1f, CanvasImageInterpolation.HighQualityCubic);
    }



    private static void DrawUpdatedAt(CanvasDrawingSession session, CanvasDevice device, WidgetCardModel model)
    {
        if (string.IsNullOrWhiteSpace(model.UpdatedAt))
        {
            return;
        }
        string prefix = Lang.Widget_Updated;
        var segments = new List<WidgetTextSegment>
        {
            TextSegment(prefix + model.UpdatedAt, 20f, WidgetPalette.WhiteAlpha(0.68), 22f),
        };
        float width = WidgetTextPainter.Measure(device, segments);
        float x = 576f - width;
        WidgetTextPainter.DrawWithShadow(session, device, [(segments, x, 14f)], [new WidgetTextShadow(6f, WidgetPalette.BlackAlpha(0.45), 0f, 1f)]);
    }



    // -----------------------------------------------------------------------
    // Stamina block
    // -----------------------------------------------------------------------

    private static void DrawStaminaTop(CanvasDrawingSession session, CanvasDevice device, GameWidgetDefinition definition, WidgetCardModel model, WidgetNoteRow? daily, bool showDaily)
    {
        DrawIcon(session, device, WidgetRenderAssets.GetStaminaIconPath(definition), 24f, 284f, 48f, 7f, 0.28);

        var staminaLine = new List<WidgetTextSegment>
        {
            TextSegment(model.Stamina.ToString(), 40f, WidgetPalette.White, 40f, bold: true),
            TextSegment("/" + model.StaminaMax, 22f, WidgetPalette.WhiteAlpha(0.80), 22f),
        };
        List<WidgetTextSegment> refill = BuildRefillSegments(model, 22f, 24f, WidgetPalette.WhiteAlpha(0.84), WidgetPalette.Gold);

        const float textX = 24f + 48f + 8f;
        WidgetTextPainter.Draw(session, device, staminaLine, textX, 274f);
        WidgetTextPainter.Draw(session, device, refill, textX, 318f);

        if (showDaily && daily is not null && !string.IsNullOrEmpty(daily.Value))
        {
            Color color = daily.Color == "warning" ? WidgetPalette.Gold : WidgetPalette.WhiteAlpha(0.55);
            float staminaWidth = WidgetTextPainter.Measure(device, staminaLine);
            float available = 576f - (textX + staminaWidth + 16f);
            string text = string.IsNullOrWhiteSpace(daily.Label) ? daily.Value : $"{daily.Label} {daily.Value}";
            text = TrimToWidth(device, text, 22f, false, 24f, available, color);
            var dailySegments = new List<WidgetTextSegment>
            {
                TextSegment(text, 22f, color, 24f),
            };
            WidgetTextPainter.Draw(session, device, dailySegments, 0f, 318f, WidgetTextAlign.Right, right: 576f);
        }
    }



    private static void DrawZzzInfo(CanvasDrawingSession session, CanvasDevice device, GameWidgetDefinition definition, WidgetCardModel model, List<WidgetNoteRow> features)
    {
        DrawIcon(session, device, WidgetRenderAssets.GetStaminaIconPath(definition), 28f, 287f, 52f, 8f, 0.25);

        var energyLine = new List<WidgetTextSegment>
        {
            TextSegment(model.Stamina.ToString(), 36f, WidgetPalette.White, 36f, bold: true),
            TextSegment("/" + model.StaminaMax, 22f, WidgetPalette.WhiteAlpha(0.90), 22f),
        };
        List<WidgetTextSegment> refill = BuildRefillSegments(model, 22f, 24f, WidgetPalette.WhiteAlpha(0.76), WidgetPalette.Gold);
        WidgetTextPainter.Draw(session, device, energyLine, 88f, 282f);
        WidgetTextPainter.Draw(session, device, refill, 88f, 320f);

        if (features.Count == 0)
        {
            return;
        }

        const float chipHeight = 36f;
        // Membership and daily engagement sit 2 design px lower than the
        // original layout.
        const float chipBottom = 345f + (2f * S);
        const float iconSize = 24f;
        const float padX = 6f;
        const float gap = 4f;
        const float chipGap = 4f;
        const float valueLine = 24f;
        const float maxValueWidth = 132f;

        var chips = new List<(string? IconPath, List<WidgetTextSegment> ValueSegments, float Width)>();
        foreach (WidgetNoteRow feature in features)
        {
            string value = feature.Value;
            List<WidgetTextSegment> valueSegments = BuildValueSegments(value, 22f, valueLine, feature.Color);
            float valueWidth = WidgetTextPainter.Measure(device, valueSegments);
            if (valueWidth > maxValueWidth)
            {
                value = TrimToWidth(device, value, 22f, false, valueLine, maxValueWidth, WidgetPalette.White);
                valueSegments = BuildValueSegments(value, 22f, valueLine, feature.Color);
                valueWidth = WidgetTextPainter.Measure(device, valueSegments);
            }
            float width = 2f * 2f + padX * 2f + iconSize + gap + valueWidth;
            chips.Add((WidgetRenderAssets.GetNoteIconPath(definition, feature.IconKey), valueSegments, width));
        }

        float total = chips.Sum(x => x.Width) + chipGap * (chips.Count - 1);
        float x = 572f - total;
        float chipTop = chipBottom - chipHeight;
        foreach (var chip in chips)
        {
            DrawIcon(session, device, chip.IconPath, x + 2f + padX, chipTop + (chipHeight - iconSize) / 2f, iconSize, 0f, 0);

            WidgetTextPainter.Draw(session, device, chip.ValueSegments, x + 2f + padX + iconSize + gap, chipTop + (chipHeight - valueLine) / 2f);

            x += chip.Width + chipGap;
        }
    }



    // -----------------------------------------------------------------------
    // Notes panel
    // -----------------------------------------------------------------------

    private static void DrawNotesPanel(CanvasDrawingSession session, CanvasDevice device, GameWidgetDefinition definition, List<WidgetNoteRow> rows, PanelStyle style)
    {
        var items = rows.Select(row => new NoteItem(row.Label, WidgetRenderAssets.GetNoteIconPath(definition, row.IconKey), BuildValueSegments(row.Value, style.ValueSize, style.ValueLine, row.Color))).ToList();

        using CanvasGeometry panel = style.Zzz ? RoundedRect(device, style.X, style.Y, style.W, style.H, 16f, 16f, 30f, 30f) : RoundedRect(device, style.X, style.Y, style.W, style.H, style.Radius);
        if (style.Zzz)
        {
            session.FillGeometry(panel, WidgetPalette.FromHex(0x161817));
            session.DrawLine(style.X + 16f, style.Y + 1f, style.X + style.W - 16f, style.Y + 1f, WidgetPalette.WhiteAlpha(0.04), 2f);
        }
        else
        {
            session.FillGeometry(panel, WidgetPalette.WhiteAlpha(0.10));
            session.DrawGeometry(panel, WidgetPalette.WhiteAlpha(0.06), 2f);
            session.DrawLine(style.X + style.Radius, style.Y + 1f, style.X + style.W - style.Radius, style.Y + 1f, WidgetPalette.WhiteAlpha(0.06), 2f);
        }

        float contentLeft = style.X + 2f + style.PadLeft;
        float contentRight = style.X + style.W - 2f - style.PadRight;
        float titleX = contentLeft + style.IconSize + style.IconGap;

        for (int index = 0; index < Math.Min(5, items.Count); index++)
        {
            NoteItem item = items[index];
            float rowTop = style.Y + 2f + style.PadTop + index * style.RowHeight;
            float contentTop = rowTop;
            float contentHeight = style.RowHeight;
            if (index > 0)
            {
                session.DrawLine(contentLeft, rowTop + 1f, contentRight, rowTop + 1f, WidgetPalette.WhiteAlpha(0.078), 2f);
                contentTop += 2f;
                contentHeight -= 2f;
            }

            float iconTop = contentTop + (contentHeight - style.IconSize) / 2f;
            DrawIcon(session, device, item.IconPath, contentLeft, iconTop, style.IconSize, 4f, 0.20);

            float valueWidth = WidgetTextPainter.Measure(device, item.ValueSegments);
            float valueLeft = contentRight - 4f - valueWidth;
            float titleMaxWidth = Math.Max(0f, valueLeft - titleX);
            string title = TrimToWidth(device, item.Label, style.TitleSize, false, style.TitleLine, titleMaxWidth, WidgetPalette.White);
            float titleTop = contentTop + (contentHeight - style.TitleLine) / 2f - 1f;
            var titleSegments = new List<WidgetTextSegment>
            {
                TextSegment(title, style.TitleSize, WidgetPalette.White, style.TitleLine),
            };
            WidgetTextPainter.Draw(session, device, titleSegments, titleX, titleTop);

            float valueTop = contentTop + (contentHeight - style.ValueLine) / 2f - 1f;
            WidgetTextPainter.Draw(session, device, item.ValueSegments, 0f, valueTop, WidgetTextAlign.Right, right: contentRight - 4f);
        }
    }



    private static List<WidgetTextSegment> BuildValueSegments(string value, float size, float lineHeight, string state)
    {
        if (string.IsNullOrEmpty(value))
        {
            return [];
        }
        return [TextSegment(value, size, NoteColor(state), lineHeight)];
    }



    private static Color NoteColor(string state)
    {
        return state switch
        {
            "warning" => WidgetPalette.Gold,
            "good" => WidgetPalette.Green,
            "done" => WidgetPalette.WhiteAlpha(0.55),
            "muted" => WidgetPalette.WhiteAlpha(0.52),
            _ => WidgetPalette.WhiteAlpha(0.55),
        };
    }



    // -----------------------------------------------------------------------
    // Shared drawing helpers
    // -----------------------------------------------------------------------

    private static List<WidgetTextSegment> BuildRefillSegments(WidgetCardModel model, float size, float line, Color textColor, Color daysColor)
    {
        if (model.IsFull)
        {
            return [TextSegment(Lang.Widget_FullyRecovered, size, WidgetPalette.Green, line)];
        }

        var segments = new List<WidgetTextSegment>
        {
            TextSegment(Lang.Widget_FullAt, size, textColor, line),
        };
        if (!string.IsNullOrEmpty(model.RefillTime))
        {
            segments.Add(TextSegment(model.RefillTime, size, textColor, line));
        }
        if (model.RefillDays > 0)
        {
            segments.Add(TextSegment("+" + model.RefillDays, size, daysColor, line, gapBefore: 4f));
        }
        return segments;
    }



    private static CanvasGeometry RoundedRect(CanvasDevice device, float x, float y, float width, float height, float radius)
        => CanvasGeometry.CreateRoundedRectangle(device, x, y, width, height, radius, radius);



    private static CanvasGeometry RoundedRect(CanvasDevice device, float x, float y, float width, float height, float topLeft, float topRight, float bottomRight, float bottomLeft)
    {
        using var builder = new CanvasPathBuilder(device);
        builder.BeginFigure(x + topLeft, y);
        builder.AddLine(x + width - topRight, y);
        if (topRight > 0)
        {
            builder.AddArc(new Vector2(x + width - topRight, y + topRight), topRight, topRight, -MathF.PI / 2f, MathF.PI / 2f);
        }
        builder.AddLine(x + width, y + height - bottomRight);
        if (bottomRight > 0)
        {
            builder.AddArc(new Vector2(x + width - bottomRight, y + height - bottomRight), bottomRight, bottomRight, 0f, MathF.PI / 2f);
        }
        builder.AddLine(x + bottomLeft, y + height);
        if (bottomLeft > 0)
        {
            builder.AddArc(new Vector2(x + bottomLeft, y + height - bottomLeft), bottomLeft, bottomLeft, MathF.PI / 2f, MathF.PI / 2f);
        }
        builder.AddLine(x, y + topLeft);
        if (topLeft > 0)
        {
            builder.AddArc(new Vector2(x + topLeft, y + topLeft), topLeft, topLeft, MathF.PI, MathF.PI / 2f);
        }
        builder.EndFigure(CanvasFigureLoop.Closed);
        return CanvasGeometry.CreatePath(builder);
    }



    /// <summary>
    /// The ZZZ information panel follows the official nine-patch silhouette:
    /// a flat stamina shelf, a short rounded slope, and a flat chip shelf that
    /// stretches to the right edge. Coordinates are on the 600x608 bitmap.
    /// </summary>
    private static CanvasGeometry CreateZzzLightBase(CanvasDevice device)
    {
        using var builder = new CanvasPathBuilder(device);
        builder.BeginFigure(new Vector2(12f, 292.2f));
        builder.AddCubicBezier(new Vector2(12f, 280.5f), new Vector2(21.8f, 271f), new Vector2(33.8f, 271f));
        builder.AddLine(new Vector2(193.4f, 271f));
        builder.AddCubicBezier(new Vector2(211.1f, 271f), new Vector2(231.3f, 299.3f), new Vector2(248.8f, 299.3f));
        builder.AddLine(new Vector2(566.2f, 299.3f));
        builder.AddCubicBezier(new Vector2(578.2f, 299.3f), new Vector2(588f, 308.8f), new Vector2(588f, 320.5f));
        builder.AddLine(new Vector2(588f, 568f));
        builder.AddQuadraticBezier(new Vector2(588f, 598f), new Vector2(558f, 598f));
        builder.AddLine(new Vector2(42f, 598f));
        builder.AddQuadraticBezier(new Vector2(12f, 598f), new Vector2(12f, 568f));
        builder.EndFigure(CanvasFigureLoop.Closed);
        return CanvasGeometry.CreatePath(builder);
    }



    private static void DrawBitmapWithShadow(CanvasDrawingSession session, CanvasDevice device, CanvasBitmap bitmap, float x, float y, float width, float height, float shadowBlur, double shadowAlpha, float shadowOffsetY = 3f, CanvasGeometry? clip = null, float shadowOffsetX = 0f)
    {
        using var commandList = new CanvasCommandList(device);
        using (CanvasDrawingSession commandSession = commandList.CreateDrawingSession())
        {
            DrawBitmap(commandSession);
        }

        using (var shadow = new ShadowEffect
        {
            Source = commandList,
            BlurAmount = shadowBlur,
            ShadowColor = WidgetPalette.BlackAlpha(shadowAlpha),
        })
        {
            session.DrawImage(shadow, new Vector2(shadowOffsetX, shadowOffsetY));
        }

        DrawBitmap(session);


        void DrawBitmap(CanvasDrawingSession target)
        {
            if (clip is null)
            {
                target.DrawImage(bitmap, new Rect(x, y, width, height), bitmap.Bounds, 1f, CanvasImageInterpolation.HighQualityCubic);
                return;
            }
            using (target.CreateLayer(1f, clip))
            {
                target.DrawImage(bitmap, new Rect(x, y, width, height), bitmap.Bounds, 1f, CanvasImageInterpolation.HighQualityCubic);
            }
        }
    }



    private static void DrawIcon(CanvasDrawingSession session, CanvasDevice device, string? path, float x, float y, float size, float shadowBlur, double shadowAlpha)
    {
        if (string.IsNullOrEmpty(path))
        {
            return;
        }
        CanvasBitmap? bitmap = WidgetRenderAssets.LoadLocal(device, path);
        if (bitmap is null)
        {
            return;
        }
        if (shadowBlur > 0)
        {
            DrawBitmapWithShadow(session, device, bitmap, x, y, size, size, shadowBlur, shadowAlpha);
        }
        else
        {
            session.DrawImage(bitmap, new Rect(x, y, size, size), bitmap.Bounds, 1f, CanvasImageInterpolation.HighQualityCubic);
        }
    }


    // -----------------------------------------------------------------------
    // Text helpers
    // -----------------------------------------------------------------------

    private static WidgetTextSegment TextSegment(string text, float size, Color color, float lineHeight, bool bold = false, float gapBefore = 0f)
    {
        return new WidgetTextSegment
        {
            Text = text,
            Size = size,
            Bold = bold,
            Color = color,
            LineHeight = lineHeight,
            GapBefore = gapBefore,
        };
    }



    private static string TrimToWidth(CanvasDevice device, string text, float size, bool bold, float lineHeight, float maxWidth, Color color)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        bool Fits(string candidate)
        {
            return WidgetTextPainter.Measure(device, [TextSegment(candidate, size, color, lineHeight, bold)]) <= maxWidth;
        }

        if (Fits(text))
        {
            return text;
        }

        int low = 0;
        int high = text.Length - 1;
        string trimmed = "\u2026";
        while (low <= high)
        {
            int middle = (low + high) / 2;
            string candidate = text[..middle].TrimEnd() + "\u2026";
            if (Fits(candidate))
            {
                trimmed = candidate;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }
        return trimmed;
    }



    private static string FirstTextElement(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "";
        }
        return System.Globalization.StringInfo.GetNextTextElement(value.Trim());
    }



}

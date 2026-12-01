using Microsoft.Graphics.Canvas.Text;
using System;
using Windows.UI;
using Windows.UI.Text;

namespace Starward.Features.Widget;

/// <summary>
/// Colors and text formats shared by the bitmap widget card.
/// </summary>
internal static class WidgetPalette
{

    public static readonly Color White = Color.FromArgb(255, 255, 255, 255);

    public static readonly Color Black = Color.FromArgb(255, 0, 0, 0);

    public static readonly Color Gold = Color.FromArgb(255, 0xF5, 0xCF, 0x74);

    public static readonly Color Green = Color.FromArgb(255, 0x9F, 0xE3, 0xA2);

    /// <summary>
    /// MiSans shipped under Assets/Font. Win2D resolves the family through
    /// the package URI; the fragment is the family name inside the TTF.
    /// </summary>
    public const string FontFamily = "ms-appx:///Assets/Font/MiSans-Regular.ttf#MiSans";



    public static FontWeight Weight(bool bold) => new() { Weight = bold ? (ushort)700 : (ushort)400 };



    public static Color WhiteAlpha(double alpha) => Color.FromArgb(Alpha(alpha), 255, 255, 255);



    public static Color BlackAlpha(double alpha) => Color.FromArgb(Alpha(alpha), 0, 0, 0);



    public static Color FromHex(uint rgb, double alpha = 1.0) => Color.FromArgb(Alpha(alpha), (byte)((rgb >> 16) & 0xFF), (byte)((rgb >> 8) & 0xFF), (byte)(rgb & 0xFF));



    public static Color FromHex(string? value, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }
        string text = value.Trim().TrimStart('#');
        if (text.Length == 8)
        {
            text = text[2..];
        }
        if (text.Length == 6 && uint.TryParse(text, System.Globalization.NumberStyles.HexNumber, null, out uint rgb))
        {
            return FromHex(rgb);
        }
        return fallback;
    }



    public static byte Alpha(double alpha)
        => (byte)Math.Clamp((int)Math.Round(alpha * 255.0), 0, 255);



    public static CanvasTextFormat CreateFormat(string family, float size, bool bold, float lineHeight)
    {
        return new CanvasTextFormat
        {
            FontFamily = family,
            FontSize = size,
            FontWeight = Weight(bold),
            FontStyle = FontStyle.Normal,
            FontStretch = FontStretch.Normal,
            WordWrapping = CanvasWordWrapping.NoWrap,
            LocaleName = System.Globalization.CultureInfo.CurrentUICulture.Name,
            LineSpacingMode = CanvasLineSpacingMode.Uniform,
            LineSpacing = lineHeight,
            Options = CanvasDrawTextOptions.Default,
        };
    }

}

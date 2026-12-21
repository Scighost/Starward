using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using System;
using System.Diagnostics;
using Windows.UI;


namespace Starward.Controls;

[INotifyPropertyChanged]
public sealed partial class ColorfulTextBlock : UserControl
{


    public ColorfulTextBlock()
    {
        this.InitializeComponent();
    }




    public TextWrapping TextWrapping
    {
        get { return (TextWrapping)GetValue(TextWrappingProperty); }
        set { SetValue(TextWrappingProperty, value); }
    }

    // Using a DependencyProperty as the backing store for TextWrapping.  This enables animation, styling, binding, etc...
    public static readonly DependencyProperty TextWrappingProperty =
        DependencyProperty.Register("TextWrapping", typeof(TextWrapping), typeof(ColorfulTextBlock), new PropertyMetadata(default));



    [ObservableProperty]
    public partial string Text { get; set; }
    partial void OnTextChanged(string value)
    {
        var text = ThisTextBlock;
        text.Inlines.Clear();
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }
        try
        {
            var desc = value.AsSpan();
            int lastIndex = 0;
            int i = 0;
            while (i < desc.Length)
            {
                // 换行
                if (desc[i] == '\\' && i + 1 < desc.Length && desc[i + 1] == 'n')
                {
                    AddRun(text.Inlines, desc[lastIndex..i]);
                    text.Inlines.Add(new LineBreak());
                    i += 2;
                    lastIndex = i;
                    continue;
                }
                // 颜色
                if (desc[i] == '<' && desc[i..].StartsWith("<color=#"))
                {
                    int colorEnd = desc[i..].IndexOf('>');
                    if (colorEnd > 0)
                    {
                        var colorString = desc.Slice(i + 8, colorEnd - 8);
                        int contentStart = i + colorEnd + 1;
                        int textLength = desc[contentStart..].IndexOf("</color>");
                        if (textLength >= 0 && TryParseColor(colorString, out var color))
                        {
                            AddRun(text.Inlines, desc[lastIndex..i]);
                            text.Inlines.Add(new Run
                            {
                                Text = desc.Slice(contentStart, textLength).ToString(),
                                Foreground = new SolidColorBrush(color),
                            });
                            i = contentStart + textLength + 8;
                            lastIndex = i;
                            continue;
                        }
                    }
                }
                // 引用
                if (desc[i] == '<' && desc[i..].StartsWith("<i>"))
                {
                    int contentStart = i + 3;
                    int textLength = desc[contentStart..].IndexOf("</i>");
                    if (textLength >= 0)
                    {
                        AddRun(text.Inlines, desc[lastIndex..i]);
                        text.Inlines.Add(new Run
                        {
                            Text = desc.Slice(contentStart, textLength).ToString(),
                            FontStyle = Windows.UI.Text.FontStyle.Italic,
                        });
                        i = contentStart + textLength + 4;
                        lastIndex = i;
                        continue;
                    }
                }
                // 链接
                if (desc[i] == '{' && desc[i..].StartsWith("{LINK#"))
                {
                    int idEnd = desc[i..].IndexOf('}');
                    if (idEnd > 0)
                    {
                        int contentStart = i + idEnd + 1;
                        int textLength = desc[contentStart..].IndexOf("{/LINK}");
                        if (textLength >= 0)
                        {
                            AddRun(text.Inlines, desc[lastIndex..i]);
                            text.Inlines.Add(new Run
                            {
                                Text = desc.Slice(contentStart, textLength).ToString(),
                                TextDecorations = Windows.UI.Text.TextDecorations.Underline,
                            });
                            i = contentStart + textLength + 7;
                            lastIndex = i;
                            continue;
                        }
                    }
                }
                i++;
            }
            AddRun(text.Inlines, desc[lastIndex..]);
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex);
            ThisTextBlock.Inlines.Clear();
            ThisTextBlock.Text = value;
        }
    }


    private static void AddRun(InlineCollection inlines, ReadOnlySpan<char> text)
    {
        if (!text.IsEmpty)
        {
            inlines.Add(new Run { Text = text.ToString() });
        }
    }


    private static bool TryParseColor(ReadOnlySpan<char> text, out Color color)
    {
        color = default;
        if (text.Length is not (6 or 8))
        {
            return false;
        }
        Span<byte> bytes = stackalloc byte[4];
        for (int i = 0; i < text.Length; i += 2)
        {
            int high = HexValue(text[i]);
            int low = HexValue(text[i + 1]);
            if (high < 0 || low < 0)
            {
                return false;
            }
            bytes[i / 2] = (byte)((high << 4) | low);
        }
        color = text.Length == 6
            ? Color.FromArgb(0xFF, bytes[0], bytes[1], bytes[2])
            : Color.FromArgb(bytes[3], bytes[0], bytes[1], bytes[2]);
        return true;
    }


    private static int HexValue(char c)
    {
        return c switch
        {
            >= '0' and <= '9' => c - '0',
            >= 'a' and <= 'f' => c - 'a' + 10,
            >= 'A' and <= 'F' => c - 'A' + 10,
            _ => -1,
        };
    }






}

using System.Globalization;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace XEnterprise.Controls;

/// <summary>
/// Tên tệp dưới ô lưới. Dài quá ba dòng thì bỏ phần giữa, vì bản vẽ của một dự án
/// thường chung phần đầu và chỉ khác nhau ở số tầng, số bản và đuôi tệp.
/// </summary>
public sealed class TileName : Control
{
    const int Lines = 3;
    const double LineHeight = 17, FontSize = 12.5;

    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<TileName, string?>(nameof(Text));
    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }

    static TileName()
    {
        AffectsMeasure<TileName>(TextProperty, TextElement.FontFamilyProperty);
        AffectsRender<TileName>(TextProperty, TextElement.ForegroundProperty);
    }

    /// <summary>Phần tên thật sự hiện ra.</summary>
    internal string Shown { get; private set; } = "";

    protected override AutomationPeer OnCreateAutomationPeer() => new ControlAutomationPeer(this);

    TextLayout Lay(string text, double width) => new(text, new Typeface(TextElement.GetFontFamily(this), weight: TextElement.GetFontWeight(this)), FontSize,
        TextElement.GetForeground(this), TextAlignment.Center, TextWrapping.Wrap, maxWidth: width, lineHeight: LineHeight);

    bool Fits(string text, double width)
    {
        using var layout = Lay(text, width);
        return layout.TextLines.Count <= Lines;
    }

    protected override Size MeasureOverride(Size available)
    {
        double width = double.IsInfinity(available.Width) ? TilePanel.Narrowest : available.Width;
        Shown = Shorten(Text ?? "", text => Fits(text, width));
        return new Size(width, Lines * LineHeight);
    }

    /// <summary>Bỏ ít chữ nhất ở giữa để vừa chỗ. Cắt theo chữ nhìn thấy, nên dấu tiếng Việt và biểu tượng không bị tách.</summary>
    internal static string Shorten(string name, Func<string, bool> fits)
    {
        if (fits(name)) return name;
        int[] starts = StringInfo.ParseCombiningCharacters(name);
        int low = 0, high = starts.Length - 1;
        while (low < high)
        {
            int keep = (low + high + 1) / 2;
            if (fits(Cut(keep))) low = keep;
            else high = keep - 1;
        }
        return Cut(low);

        string Cut(int keep)
        {
            int head = keep / 2, tail = keep - head;
            return name[..starts[head]].TrimEnd() + "…" + (tail == 0 ? "" : name[starts[starts.Length - tail]..].TrimStart());
        }
    }

    public override void Render(DrawingContext context)
    {
        if (Shown.Length == 0) return;
        using var layout = Lay(Shown, Bounds.Width);
        layout.Draw(context, default);
    }
}

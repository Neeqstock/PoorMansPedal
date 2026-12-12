using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace PoorMansPedal.Desktop;

internal sealed class SevenSegmentDisplay : Control
{
    private static readonly int[] Digits = [0x3f, 0x06, 0x5b, 0x4f, 0x66, 0x6d, 0x7d, 0x07, 0x7f, 0x6f];
    private static readonly IBrush Lit = Brush.Parse("#263e2b");
    private static readonly IBrush Unlit = Brush.Parse("#a2b39a");
    private int _value;

    public int Value
    {
        get => _value;
        set
        {
            if (_value == value)
                return;
            _value = value;
            InvalidateMeasure();
            InvalidateVisual();
        }
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(Value.ToString(CultureInfo.InvariantCulture).Length * 16, 25);

    public override void Render(DrawingContext context)
    {
        string text = Value.ToString(CultureInfo.InvariantCulture);
        for (int i = 0; i < text.Length; i++)
        {
            int mask = Digits[text[i] - '0'];
            double x = i * 16;
            DrawSegment(context, mask, 0, new Rect(x + 3, 0, 9, 2));
            DrawSegment(context, mask, 1, new Rect(x + 12, 2, 2, 9));
            DrawSegment(context, mask, 2, new Rect(x + 12, 14, 2, 9));
            DrawSegment(context, mask, 3, new Rect(x + 3, 23, 9, 2));
            DrawSegment(context, mask, 4, new Rect(x + 1, 14, 2, 9));
            DrawSegment(context, mask, 5, new Rect(x + 1, 2, 2, 9));
            DrawSegment(context, mask, 6, new Rect(x + 3, 11.5, 9, 2));
        }
    }

    private static void DrawSegment(DrawingContext context, int mask, int bit, Rect rect) =>
        context.DrawRectangle((mask & (1 << bit)) != 0 ? Lit : Unlit, null, rect);
}

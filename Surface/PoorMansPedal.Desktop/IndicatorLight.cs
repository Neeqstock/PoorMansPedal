using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace PoorMansPedal.Desktop;

internal sealed class IndicatorLight : Border
{
    private static readonly IBrush Off = Brush.Parse("#3d211b");
    private static readonly IBrush On = Brush.Parse("#ff704a");

    public IndicatorLight()
    {
        Width = 9;
        Height = 9;
        CornerRadius = new CornerRadius(5);
        BorderThickness = new Thickness(1);
        BorderBrush = Brush.Parse("#9b684c");
        Background = Off;
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
    }

    public void SetActive(bool active) => Background = active ? On : Off;
}

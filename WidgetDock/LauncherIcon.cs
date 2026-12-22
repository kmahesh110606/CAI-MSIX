using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Cai.WidgetDock;

sealed class LauncherIcon : Grid
{
    static readonly SolidColorBrush WhiteInk = new(Microsoft.UI.Colors.White);
    static readonly SolidColorBrush DarkInk = new(Color.FromArgb(255, 35, 32, 31));
    readonly LinearGradientBrush darkGradient, lightGradient;
    readonly Microsoft.UI.Xaml.Shapes.Path icon = new()
    {
        Width = 17, Height = 17, Stretch = Stretch.Uniform,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
    };
    Geometry? outline, filled;
    string? symbol;
    bool light, hovered;

    internal LauncherIcon(string shape, (Color highlight, Color mid, Color shade) accent, FrameworkElement? backdrop = null)
    {
        Width = backdrop == null ? 22 : 32;
        Height = backdrop == null ? 22 : 26;
        darkGradient = Gradient(accent.highlight, accent.mid, accent.shade);
        lightGradient = Gradient(Mix(accent.mid, accent.shade, .36), Mix(accent.mid, accent.shade, .62), accent.shade);
        if (backdrop != null) Children.Add(backdrop);
        Children.Add(icon);
        SetSymbol(shape);
    }

    internal void SetSymbol(string shape)
    {
        if (symbol != shape)
        {
            symbol = shape;
            var resources = Application.Current.Resources;
            outline = ((PathIconSource)resources["Launcher." + shape + ".regular"]).Data;
            var filledKey = "Launcher." + shape;
            filled = resources.ContainsKey(filledKey) ? ((PathIconSource)resources[filledKey]).Data : outline;
        }
        Apply();
    }

    static Color Mix(Color from, Color to, double amount)
    {
        byte Blend(byte low, byte high) => (byte)Math.Round(low + (high - low) * amount);
        return Color.FromArgb(255, Blend(from.R, to.R), Blend(from.G, to.G), Blend(from.B, to.B));
    }

    static LinearGradientBrush Gradient(Color highlight, Color mid, Color shade) => new()
    {
        StartPoint = new Windows.Foundation.Point(0, 0),
        EndPoint = new Windows.Foundation.Point(1, 1),
        GradientStops =
        {
            new GradientStop { Color = highlight, Offset = 0 },
            new GradientStop { Color = mid, Offset = .48 },
            new GradientStop { Color = shade, Offset = 1 }
        }
    };

    internal void SetTheme(bool isLight) { light = isLight; Apply(); }
    internal void Hover(bool active) { hovered = active; Apply(); }

    void Apply()
    {
        icon.Data = hovered ? filled : outline;
        icon.Fill = hovered ? (light ? lightGradient : darkGradient) : light ? DarkInk : WhiteInk;
    }
}

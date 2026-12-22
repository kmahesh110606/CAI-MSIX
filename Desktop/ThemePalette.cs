using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace CaiDesktop
{
    internal static class ThemePalette
    {
        static readonly Dictionary<string, (string oled, string graphite, string light)> Colors =
            new Dictionary<string, (string, string, string)>(StringComparer.Ordinal)
        {
            ["WindowSurface"] = ("#080809", "#202124", "#F5F3F0"),
            ["WindowTint"] = ("#9308090A", "#93202124", "#92F5F3F0"),
            ["RailSurface"] = ("#17171B", "#292A2E", "#EAE7E3"),
            ["DrawerTint"] = ("#EC18181C", "#EE25262A", "#EBEFEDE9"),
            ["RailTint"] = ("#AA17171B", "#AD292A2E", "#AAEAE7E3"),
            ["Surface"] = ("#1B1B1E", "#2C2D31", "#F9F7F4"),
            ["SurfaceRaised"] = ("#252528", "#37383D", "#EFEBE7"),
            ["SurfaceSelected"] = ("#343438", "#43444A", "#E1DCD7"),
            ["SurfaceSunken"] = ("#121214", "#24252A", "#EDE9E5"),
            ["SurfaceTint"] = ("#32211D", "#402B27", "#F2DFD8"),
            ["InputSurface"] = ("#1B1B1E", "#303136", "#FFFFFF"),
            ["ComposerSurface"] = ("#EB171719", "#F32A2B2F", "#F7FFFEFC"),
            ["PopupSurface"] = ("#EF1A1A1D", "#F12C2D31", "#F7FCF9F5"),
            ["TextPrimary"] = ("#F2EFEF", "#F7F4F2", "#211E1D"),
            ["TextSecondary"] = ("#D3CFCE", "#DDD8D5", "#4A4542"),
            ["TextMuted"] = ("#AAA5A4", "#BAB6B4", "#645C58"),
            ["LogoInk"] = ("#F8F4F2", "#F8F4F2", "#322A27"),
            ["IconNeutral"] = ("#C6C3C3", "#D4CFCD", "#57504D"),
            ["TextAccent"] = ("#F16E55", "#FA8065", "#AB2A1F"),
            ["AccentSolid"] = ("#B93628", "#BD3728", "#A62D24"),
            ["AccentSelection"] = ("#924D42", "#965144", "#E9B4A8"),
            ["OnAccent"] = ("#FFF7F2", "#FFF7F2", "#FFF7F2"),
            ["BorderSubtle"] = ("#302E30", "#444246", "#D6CFC9"),
            ["BorderStrong"] = ("#5A5558", "#6F6568", "#AFA29B"),
            ["FocusBorder"] = ("#EA9080", "#F4A395", "#AC3026"),
            ["ToggleTrack"] = ("#4C494C", "#5B585E", "#BAB2AD"),
            ["ToggleThumb"] = ("#ECE8E8", "#F3EEEE", "#FBF9F7"),
            ["ScrollIdle"] = ("#5E5A63", "#726D73", "#A79C95"),
            ["ScrollHover"] = ("#95909A", "#A7A1A7", "#786E67"),
            ["ScrollDrag"] = ("#C1BCC6", "#D1CBCD", "#554A44"),
        };
        sealed class Tone : DependencyObject
        {
            internal static readonly DependencyProperty ValueProperty =
                DependencyProperty.Register(nameof(Value), typeof(Color), typeof(Tone));
            public Color Value { get => (Color)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
        }

        static readonly Dictionary<string, (Tone tone, SolidColorBrush brush)> Brushes =
            new Dictionary<string, (Tone, SolidColorBrush)>(StringComparer.Ordinal);
        internal static bool IsLight { get; private set; }
        internal static bool TransparencyEnabled => !SystemParameters.HighContrast && !Equals(Microsoft.Win32.Registry.GetValue(
            @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 1), 0);

        internal static SolidColorBrush Brush(string value)
        {
            if (!Colors.TryGetValue(value, out var tones)) return new SolidColorBrush(Parse(value));
            if (!Brushes.TryGetValue(value, out var entry))
            {
                var tone = new Tone { Value = Parse(tones.oled) };
                var brush = new SolidColorBrush();
                // A binding keeps the brush live even when a WPF template tries to freeze its resources.
                BindingOperations.SetBinding(brush, SolidColorBrush.ColorProperty, new Binding(nameof(Tone.Value)) { Source = tone });
                Brushes.Add(value, entry = (tone, brush));
            }
            return entry.brush;
        }

        internal static void Apply(string theme)
        {
            IsLight = theme == "Light";
            foreach (var tone in Colors)
            {
                var brush = Brush(tone.Key);
                var variants = tone.Value;
                Brushes[tone.Key].tone.Value = Parse(IsLight ? variants.light : theme == "Graphite" ? variants.graphite : variants.oled);
                if (Application.Current != null && !Application.Current.Resources.Contains(tone.Key))
                    Application.Current.Resources.Add(tone.Key, brush);
            }
        }

        static Color Parse(string value) => (Color)ColorConverter.ConvertFromString(value);

        internal static LinearGradientBrush MetallicRed() => new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
            GradientStops =
            {
                new GradientStop(Parse(IsLight ? "#CE4D36" : "#FFAA83"), 0),
                new GradientStop(Parse("#D63B28"), .44),
                new GradientStop(Parse("#801F1A"), 1),
            }
        };
    }
}

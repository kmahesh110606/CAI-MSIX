using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Cai.WidgetDock;

sealed class ListeningStrip : Grid
{
    const int BarCount = 15;
    readonly Border[] bars = new Border[BarCount];
    readonly Stopwatch phase = new();
    readonly DispatcherTimer animation = new() { Interval = TimeSpan.FromMilliseconds(33) };
    int level;
    double smoothedLevel;

    internal ListeningStrip(Button close)
    {
        Visibility = Visibility.Collapsed;
        Padding = new Thickness(8, 0, 4, 0);
        ColumnDefinitions.Add(new ColumnDefinition());
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var wave = new Grid { Height = 30, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 0, 6, 0) };
        AutomationProperties.SetName(wave, "CAI is listening");
        AutomationProperties.SetHelpText(close, "CAI is listening through the microphone.");
        for (int i = 0; i < bars.Length; i++)
        {
            wave.ColumnDefinitions.Add(new ColumnDefinition());
            double edge = Math.Abs(2d * i / (bars.Length - 1) - 1);
            var brush = i % 5 == 2 ? Color.FromArgb(255, 244, 82, 47)
                : Color.FromArgb((byte)(248 - 105 * edge), 232, 229, 238);
            var bar = new Border { Width = 2.5, Height = 4, CornerRadius = new CornerRadius(2),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(brush) };
            Grid.SetColumn(bar, i);
            bars[i] = bar;
            wave.Children.Add(bar);
        }
        Children.Add(wave);
        Grid.SetColumn(close, 1);
        Children.Add(close);
        animation.Tick += (_, _) => Render(phase.Elapsed.TotalSeconds);
    }

    internal void Show(bool visible, int audioLevel, bool animate)
    {
        level = Math.Clamp(audioLevel, 0, 100);
        if (visible != (Visibility == Visibility.Visible))
        {
            Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            smoothedLevel = 0;
            if (visible) { phase.Restart(); Render(0); }
            else phase.Stop();
        }
        if (visible && animate)
        {
            if (!animation.IsEnabled) animation.Start();
        }
        else if (animation.IsEnabled)
        {
            animation.Stop();
            if (visible) Render(0);
        }
    }

    void Render(double time)
    {
        smoothedLevel += (Math.Sqrt(level / 100d) - smoothedLevel) * .25;
        for (int i = 0; i < bars.Length; i++)
        {
            double envelope = Math.Sin(Math.PI * (i + 1) / (bars.Length + 1));
            double ripple = .32 + .68 * Math.Abs(Math.Sin(time * 6 - i * .55) * Math.Cos(time * 3 + i * .23));
            bars[i].Height = 3 + envelope * ripple * (12 + 15 * smoothedLevel);
        }
    }
}

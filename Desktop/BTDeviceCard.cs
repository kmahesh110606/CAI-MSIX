using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace CaiDesktop
{
    public partial class Desk
    {
        internal static UIElement DeviceCard(string name, string category, int? battery)
        {
            var description = string.IsNullOrWhiteSpace(category) ? "Bluetooth device" : category.Trim();
            string title = string.IsNullOrWhiteSpace(name) ? description : name.Trim();
            bool measured = battery.HasValue && battery.Value >= 0 && battery.Value <= 100;
            var silver = new LinearGradientBrush(Color.FromRgb(252,248,250),Color.FromRgb(135,139,148),80);
            var dial = new Grid { Width = 44, Height = 44, Margin = new Thickness(0,0,13,0) };
            dial.Children.Add(new Ellipse { Margin = new Thickness(3), Fill = Brush("Surface") });
            if (measured)
            {
                dial.Children.Add(new Ellipse { Margin = new Thickness(1), Stroke = Brush("BorderSubtle"), StrokeThickness = 2 });
                var stroke = battery.Value <= 20 ? Brush("TextAccent") : silver as Brush;
                if (battery.Value == 100)
                    dial.Children.Add(new Ellipse { Margin = new Thickness(1), Stroke = stroke, StrokeThickness = 2 });
                else if (battery.Value > 0)
                {
                    double angle = 2 * Math.PI * battery.Value / 100d;
                    var end = new Point(22 + 20 * Math.Sin(angle),22 - 20 * Math.Cos(angle));
                    var segment = new ArcSegment(end,new Size(20,20),0,battery.Value > 50,SweepDirection.Clockwise,true);
                    var figure = new PathFigure(new Point(22,2),new[] { segment },false);
                    dial.Children.Add(new Path { Data = new PathGeometry(new[] { figure }), Stroke = stroke,
                        StrokeThickness = 2.3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
                }
            }
            var icon = FluentIcons.Create(BluetoothIcon(description + " " + title), 18, silver);
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            icon.VerticalAlignment = VerticalAlignment.Center;
            dial.Children.Add(icon);
            string percent = measured ? battery.Value + "% battery" : "Battery unavailable";
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis,
                FontWeight = FontWeights.SemiBold, Foreground = Brush("TextPrimary"), FontSize = 14 });
            text.Children.Add(new TextBlock { Text = description + "   ·   " + percent,
                TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = Brush("TextSecondary"), Margin = new Thickness(0,2,0,0) });
            var row = new DockPanel();
            DockPanel.SetDock(dial,Dock.Left); row.Children.Add(dial); row.Children.Add(text);
            var card = new Border { Child = row, Padding = new Thickness(12,9,15,9), Margin = new Thickness(0,3,0,3),
                CornerRadius = new CornerRadius(12), Background = Desk.Brush("Surface") };
            AutomationProperties.SetName(card,title + ", " + description + ", " + percent);
            return card;
        }

        static string BluetoothIcon(string value)
        {
            string text = value.ToLowerInvariant();
            if (text.Contains("head") || text.Contains("ear") || text.Contains("buds") || text.Contains("airpods")) return "Headphones";
            if (text.Contains("keyboard")) return "Keyboard";
            if (text.Contains("mouse") || text.Contains("pointer")) return "Mouse";
            if (text.Contains("speaker") || text.Contains("audio")) return "Speaker";
            if (text.Contains("phone") || text.Contains("mobile")) return "Phone";
            if (text.Contains("controller") || text.Contains("gamepad")) return "GameController";
            if (text.Contains("computer") || text.Contains("laptop")) return "Laptop";
            return "Bluetooth";
        }
    }
}

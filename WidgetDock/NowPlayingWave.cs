using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.UI;

namespace Cai.WidgetDock;

sealed class NowPlayingWave : StackPanel
{
    static readonly Color DefaultColor = Color.FromArgb(255, 220, 147, 58);
    readonly Border[] bars = new Border[9];
    readonly SolidColorBrush ink = new(DefaultColor);
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    readonly Stopwatch phase = new();
    double? progress;

    internal NowPlayingWave()
    {
        Width = 32;
        Height = 24;
        IsHitTestVisible = false;
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;
        HorizontalAlignment = HorizontalAlignment.Center;
        Padding = new Thickness(1, 0, 1, 0);
        Spacing = 1.5;
        Visibility = Visibility.Collapsed;
        for (int i = 0; i < bars.Length; i++)
        {
            var bar = new Border
            {
                Width = 2, Height = 3, CornerRadius = new CornerRadius(1),
                VerticalAlignment = VerticalAlignment.Center, Background = ink
            };
            bars[i] = bar;
            Children.Add(bar);
        }
        timer.Tick += (_, _) => Render();
    }

    internal void Show(bool visible, bool animate, double? position, Color? artwork, bool light)
    {
        progress = position;
        var color = artwork ?? DefaultColor;
        var contrast = light ? (byte)18 : (byte)247;
        var blend = light ? .30 : .36;
        byte channel(byte value) => (byte)Math.Round(value * (1 - blend) + contrast * blend);
        ink.Color = Color.FromArgb(255, channel(color.R), channel(color.G), channel(color.B));
        Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (visible && animate)
        {
            phase.Start();
            if (!timer.IsEnabled) timer.Start();
        }
        else
        {
            timer.Stop();
            phase.Stop();
            if (!visible) phase.Reset();
        }
        if (visible) Render();
    }

    void Render()
    {
        var elapsed = phase.Elapsed.TotalSeconds;
        for (int i = 0; i < bars.Length; i++)
        {
            double x = (i + .5) / bars.Length;
            double envelope = .34 + .66 * Math.Sin(Math.PI * x);
            double motion = .28 + .72 * Math.Abs(Math.Sin(elapsed * 5.4 - i * .65) * Math.Cos(elapsed * 2.8 + i * .46));
            bars[i].Height = 3 + 17 * envelope * motion;
            double contrast = .48 + .47 * Math.Abs(2 * x - 1);
            bars[i].Opacity = contrast * (progress is null || x <= progress ? 1 : .80);
        }
    }

    internal static async Task<Color?> ReadArtworkColor(IRandomAccessStreamReference? artwork)
    {
        if (artwork == null) return null;
        try
        {
            using var stream = await artwork.OpenReadAsync();
            if (stream.Size == 0 || stream.Size > 12 * 1024 * 1024) return null;
            var bitmap = await BitmapDecoder.CreateAsync(stream);
            var transform = new BitmapTransform
            {
                ScaledWidth = Math.Min(bitmap.PixelWidth, 28),
                ScaledHeight = Math.Min(bitmap.PixelHeight, 28)
            };
            var pixels = await bitmap.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, transform,
                ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.ColorManageToSRgb);
            return RepresentativeColor(pixels.DetachPixelData());
        }
        catch (Exception error) when (error is COMException or IOException or ArgumentException) { return null; }
    }

    static Color? RepresentativeColor(byte[] pixels)
    {
        const int bucketCount = 12;
        var buckets = new (double weight, double red, double green, double blue)[bucketCount];
        for (int i = 0; i + 3 < pixels.Length; i += 4)
        {
            if (pixels[i + 3] < 160) continue;
            int blue = pixels[i], green = pixels[i + 1], red = pixels[i + 2];
            int high = Math.Max(red, Math.Max(green, blue)), low = Math.Min(red, Math.Min(green, blue));
            if (high < 42 || high - low < 24) continue;
            double range = high - low;
            var hue = high == red ? (green - blue) / range : high == green ? (blue - red) / range + 2 : (red - green) / range + 4;
            int index = (int)Math.Round((hue + 6) * bucketCount / 6) % bucketCount;
            var weight = range * (.4 + high / 255d);
            ref var bucket = ref buckets[index];
            bucket.weight += weight;
            bucket.red += red * weight;
            bucket.green += green * weight;
            bucket.blue += blue * weight;
        }
        var peak = buckets.MaxBy(bucket => bucket.weight);
        return peak.weight == 0 ? null : Color.FromArgb(255,
            (byte)(peak.red / peak.weight), (byte)(peak.green / peak.weight), (byte)(peak.blue / peak.weight));
    }
}

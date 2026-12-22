using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace CaiDesktop
{
    /// <summary>The original CAI lettering over six independently animated waveform bars.</summary>
    public sealed class BrandMark : Viewbox
    {
        public static readonly DependencyProperty IsBusyProperty = DependencyProperty.Register(
            nameof(IsBusy), typeof(bool), typeof(BrandMark),
            new PropertyMetadata(false, (sender, args) => ((BrandMark)sender).RefreshWave()));

        private static readonly double[] Heights = { 60, 146, 88, 176, 118, 70 };
        private static readonly double[] Delays = { 1.31, .34, .98, 1.72, .67, 1.12 };
        private static readonly Brush IdleInk = new SolidColorBrush(Color.FromRgb(98, 97, 102));
        private static readonly Brush LiveInk = new SolidColorBrush(Color.FromRgb(157, 151, 149));
        private static readonly Brush Ruby = new SolidColorBrush(Color.FromRgb(196, 48, 33));
        private static readonly BitmapSource Lettering = LoadLettering();
        private readonly Rectangle[] bars = new Rectangle[Heights.Length];

        public bool IsBusy
        {
            get => (bool)GetValue(IsBusyProperty);
            set => SetValue(IsBusyProperty, value);
        }

        public BrandMark()
        {
            var drawing = new Canvas { Width = 292, Height = 202 };
            for (int i = 0; i < bars.Length; i++)
            {
                var bar = new Rectangle
                {
                    Width = 16, Height = Heights[i], RadiusX = 8, RadiusY = 8,
                    Fill = IdleInk, RenderTransformOrigin = new Point(.5, .5),
                    RenderTransform = new ScaleTransform()
                };
                Canvas.SetLeft(bar, 65 + 23 * i);
                Canvas.SetTop(bar, 101 - Heights[i] / 2);
                drawing.Children.Add(bar);
                bars[i] = bar;
            }
            var letters = new Rectangle
            {
                Width = 480,
                Height = 240,
                Fill = ThemePalette.Brush("LogoInk"),
                OpacityMask = new ImageBrush(Lettering)
            };
            RenderOptions.SetBitmapScalingMode(letters, BitmapScalingMode.HighQuality);
            Canvas.SetLeft(letters, -94);
            Canvas.SetTop(letters, -19);
            drawing.Children.Add(letters);
            Child = drawing;
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
            IsVisibleChanged += (sender, args) => RefreshWave();
            System.Windows.Automation.AutomationProperties.SetName(this, "CAI");
        }

        private void OnLoaded(object sender, RoutedEventArgs args)
        {
            SystemParameters.StaticPropertyChanged += OnPreferencesChanged;
            RefreshWave();
        }

        private void OnUnloaded(object sender, RoutedEventArgs args)
        {
            SystemParameters.StaticPropertyChanged -= OnPreferencesChanged;
            RefreshWave(false);
        }

        private void OnPreferencesChanged(object sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(SystemParameters.ClientAreaAnimation))
                RefreshWave();
        }

        private void RefreshWave(bool allowMotion = true)
        {
            bool animate = allowMotion && IsLoaded && IsVisible && SystemParameters.ClientAreaAnimation;
            for (int i = 0; i < bars.Length; i++)
            {
                Rectangle bar = bars[i];
                if (bar == null) continue;
                bar.Fill = IsBusy ? (i == 3 ? Ruby : LiveInk) : IdleInk;
                var scale = (ScaleTransform)bar.RenderTransform;
                if (!animate)
                {
                    scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                    continue;
                }
                var duration = TimeSpan.FromSeconds(IsBusy ? .51 + i * .065 : 2 + i * .19);
                var pulse = new DoubleAnimation(.43, 1, duration)
                {
                    AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
                    BeginTime = -TimeSpan.FromSeconds(Delays[i]),
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                };
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);
            }
        }

        private static BitmapSource LoadLettering()
        {
            var source = new BitmapImage(new Uri("pack://application:,,,/Assets/brand.png", UriKind.Absolute));
            var pixels = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            int stride = pixels.PixelWidth * 4;
            var bytes = new byte[stride * pixels.PixelHeight];
            pixels.CopyPixels(bytes, stride, 0);
            for (int i = 0; i < bytes.Length; i += 4)
            {
                // The graphite bars in the source are neutral gray (88); the lettering is white.
                bytes[i + 3] = (byte)Math.Round(bytes[i + 3] * Math.Max(0, bytes[i] - 88) / 167.0);
                bytes[i] = bytes[i + 1] = bytes[i + 2] = 255;
            }
            var lettering = BitmapSource.Create(pixels.PixelWidth, pixels.PixelHeight, 96, 96,
                PixelFormats.Bgra32, null, bytes, stride);
            lettering.Freeze();
            return lettering;
        }
    }
}


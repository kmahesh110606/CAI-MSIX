using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Cai.WidgetDock;

sealed class DockAcrylic : SystemBackdrop
{
    DesktopAcrylicController? controller;
    SystemBackdropConfiguration? configuration;
    bool light;

    internal static bool Supported => DesktopAcrylicController.IsSupported();

    internal static Color SurfaceColor(bool light) =>
        light ? Color.FromArgb(255, 247, 244, 240) : Color.FromArgb(255, 32, 30, 34);

    internal void SetTheme(bool isLight)
    {
        light = isLight;
        if (controller is not { } acrylic || configuration is not { } policy) return;
        policy.Theme = light ? SystemBackdropTheme.Light : SystemBackdropTheme.Dark;
        acrylic.TintColor = SurfaceColor(light);
        acrylic.FallbackColor = SurfaceColor(light);
        acrylic.TintOpacity = light ? .30f : .37f;
        acrylic.LuminosityOpacity = light ? .72f : .65f;
    }

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot root)
    {
        base.OnTargetConnected(target, root);
        configuration = new SystemBackdropConfiguration { IsInputActive = true };
        controller = new DesktopAcrylicController();
        SetTheme(light);
        controller.SetSystemBackdropConfiguration(configuration);
        controller.AddSystemBackdropTarget(target);
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
    {
        controller?.Dispose();
        controller = null;
        configuration = null;
        base.OnTargetDisconnected(target);
    }
}

using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using System;

namespace CAI
{
    public sealed partial class VoiceWindow : Window
    {
        public VoiceWindow()
        {
            this.InitializeComponent();

            // Remove standard window borders and make it a pure overlay
            if (AppWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.SetBorderAndTitleBar(false, false);
                presenter.IsMaximizable = false;
                presenter.IsMinimizable = false;
                presenter.IsResizable = false;
            }

            // Host the AssistantOverlay
            OverlayFrame.Navigate(typeof(UI.AssistantOverlay));

            // Position window
            PositionWindow();
        }

        private void PositionWindow()
        {
            var displayArea = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
            if (displayArea == null) return;

            // Make it take full width and taskbar height (approx 48px on Win11)
            int width = displayArea.OuterBounds.Width;
            int height = 52; // slightly taller to look nice
            
            int x = displayArea.OuterBounds.X;
            int y = displayArea.OuterBounds.Y + displayArea.OuterBounds.Height - height;

            AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(x, y, width, height));
            
            // Ensure always on top
            if (AppWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.IsAlwaysOnTop = true;
            }
        }
    }
}

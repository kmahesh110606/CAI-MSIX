using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;

namespace CaiDesktop
{
    public partial class CaiDialog : Window
    {
        CaiDialog(Window owner, string title, string message, string icon, string action, bool confirmation, bool destructive)
        {
            InitializeComponent();
            if (owner?.IsVisible == true)
            {
                Owner = owner;
                WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            else WindowStartupLocation = WindowStartupLocation.CenterScreen;

            Title = Heading.Text = title;
            Message.Text = message;
            bool warning = destructive || icon == "ErrorCircle";
            StatusBadge.Background = ThemePalette.Brush(warning ? "SurfaceTint" : "SurfaceRaised");
            StatusBadge.Child = FluentIcons.Create(icon, 20, ThemePalette.Brush(warning ? "TextAccent" : "IconNeutral"));
            CloseButton.Content = FluentIcons.Create("Dismiss", 12);
            AcceptButton.Foreground = ThemePalette.Brush(destructive ? "OnAccent" : "TextPrimary");
            AcceptButton.Content = FluentIcons.Labeled(confirmation ? icon : "Checkmark", action, fill: AcceptButton.Foreground);
            AutomationProperties.SetName(AcceptButton, action);
            AcceptButton.Background = ThemePalette.Brush(destructive ? "AccentSolid" : "SurfaceSelected");
            AcceptButton.IsDefault = !confirmation;
            AcceptButton.IsCancel = !confirmation;
            CancelButton.Visibility = confirmation ? Visibility.Visible : Visibility.Collapsed;
            var first = confirmation ? CancelButton : AcceptButton;
            ContentRendered += (s, e) => Keyboard.Focus(first);
        }

        internal static bool Confirm(Window owner, string title, string message, string action, string icon, bool destructive = false) =>
            new CaiDialog(owner, title, message, icon, action, true, destructive).ShowDialog() == true;

        internal static void Notify(Window owner, string title, string message, bool error = false) =>
            new CaiDialog(owner, title, message, error ? "ErrorCircle" : "Info", "OK", false, false).ShowDialog();

        void Accept(object sender, RoutedEventArgs e) => DialogResult = true;
        void Dismiss(object sender, RoutedEventArgs e) => DialogResult = false;
    }
}

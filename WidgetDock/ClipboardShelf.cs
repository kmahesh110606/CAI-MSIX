using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.Storage;
using Windows.System;
using Windows.UI;

namespace Cai.WidgetDock;

sealed record ClipItem(string Path, bool Folder)
{
    internal string Name => System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(Path)) is { Length: > 0 } name
        ? name : Path;

    internal (string Glyph, Color Color) Icon => Folder ? ("\uE8B7", Color.FromArgb(255, 255, 200, 104))
        : System.IO.Path.GetExtension(Path).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" or ".png" or ".webp" or ".gif" or ".bmp" => ("\uEB9F", Color.FromArgb(255, 222, 164, 255)),
            ".xlsx" or ".xls" or ".csv" => ("\uE80A", Color.FromArgb(255, 104, 222, 161)),
            ".zip" or ".7z" or ".rar" => ("\uF012", Color.FromArgb(255, 255, 186, 111)),
            ".pdf" => ("\uEA90", Color.FromArgb(255, 255, 146, 157)),
            ".mp4" or ".mov" or ".mkv" => ("\uE8B2", Color.FromArgb(255, 191, 164, 255)),
            _ => ("\uE8A5", Color.FromArgb(255, 144, 199, 255))
        };
}

sealed class ClipboardShelf : Window
{
    readonly StackPanel rows = new() { Spacing = 4 };
    readonly StackPanel empty;
    readonly FontIcon emptyIcon;
    bool lightTheme;
    readonly TextBlock description;
    readonly Button clear, copy, attach;
    readonly Border drag;
    readonly TextBlock dragLabel;
    readonly HashSet<string> selection = new(StringComparer.OrdinalIgnoreCase);
    IReadOnlyList<ClipItem> items = [];
    readonly IntPtr hwnd;
    readonly Grid frame;
    readonly DockAcrylic? acrylic;

    internal ClipboardShelf(RectInt32 bounds, Action<ClipItem> remove, Action clearAll, Action<string[]> attachFiles, Func<int, int, bool> isShelfToggleAt)
    {
        Title = "CAI Clipboard shelf";
        hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        AppWindow.IsShownInSwitchers = false;
        var presenter = (OverlappedPresenter)AppWindow.Presenter;
        presenter.SetBorderAndTitleBar(false, false);
        presenter.IsResizable = presenter.IsMaximizable = presenter.IsMinimizable = false;
        presenter.IsAlwaysOnTop = true;
        Native.StyleCorners(hwnd, 2);
        if (DockAcrylic.Supported) SystemBackdrop = acrylic = new DockAcrylic();

        var close = IconButton("\uE711", "Close clipboard shelf", Dismiss);
        clear = new Button { Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6,
            Children = { Glyph("\uE74D", 14), new TextBlock { Text = "Clear all" } } }, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(clear, "Clear all");
        clear.Click += (_, _) => clearAll();
        var heading = new Grid { ColumnSpacing = 8 };
        heading.ColumnDefinitions.Add(new ColumnDefinition());
        heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = new TextBlock { Text = "Clipboard shelf", FontSize = 22, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetHeadingLevel(title, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level1);
        heading.Children.Add(title);
        Grid.SetColumn(clear, 1);
        heading.Children.Add(clear);
        Grid.SetColumn(close, 2);
        heading.Children.Add(close);
        description = new TextBlock { Opacity = .72, TextWrapping = TextWrapping.Wrap };
        var header = new StackPanel { Spacing = 8, Children = { heading, description } };

        emptyIcon = Glyph("\uE77F", 32);
        empty = new StackPanel { Spacing = 10, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            Children = { emptyIcon, new TextBlock { Text = "No files or folders yet", FontSize = 17 } } };
        var scroller = new ScrollViewer
        {
            Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollMode = ScrollMode.Enabled, HorizontalScrollMode = ScrollMode.Disabled
        };
        var body = new Grid { Children = { scroller, empty } };

        dragLabel = new TextBlock { Text = "Drag selected", VerticalAlignment = VerticalAlignment.Center };
        drag = new Border
        {
            CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 8, 10, 8),
            Background = new SolidColorBrush(Color.FromArgb(24, 113, 102, 106)),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { Glyph("\uE76F", 14), dragLabel } }
        };
        AutomationProperties.SetName(drag, "Drag selected files and folders");
        ToolTipService.SetToolTip(drag, "Drag selected items to an app");
        MakeDraggable(drag, Selected);

        copy = IconButton("\uE8C8", "Copy selected to Windows clipboard", CopySelection);
        attach = IconButton("\uE723", "Attach selected files to CAI chat", () =>
        {
            var paths = Selected().Where(item => !item.Folder).Select(item => item.Path).ToArray();
            if (paths.Length == 0) return;
            attachFiles(paths);
            Dismiss();
        });
        var footer = new Grid { ColumnSpacing = 6 };
        footer.ColumnDefinitions.Add(new ColumnDefinition());
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.Children.Add(drag);
        Grid.SetColumn(copy, 1);
        footer.Children.Add(copy);
        Grid.SetColumn(attach, 2);
        footer.Children.Add(attach);

        frame = new Grid { Padding = new Thickness(16), RowSpacing = 14 };
        frame.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        frame.RowDefinitions.Add(new RowDefinition());
        frame.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        frame.Children.Add(header);
        Grid.SetRow(body, 1);
        frame.Children.Add(body);
        Grid.SetRow(footer, 2);
        frame.Children.Add(footer);
        frame.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Escape) { e.Handled = true; Dismiss(); }
            else if (e.Key == VirtualKey.C &&
                (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control) &
                    Windows.UI.Core.CoreVirtualKeyStates.Down) != 0)
            {
                e.Handled = true;
                CopySelection();
            }
        };
        Remove = remove;
        Content = frame;
        SetTheme(false);
        AppWindow.MoveAndResize(bounds);
        bool closed = false, queued = false;
        var outside = Native.WatchOutsideClick(hwnd, isShelfToggleAt, () =>
        {
            if (queued) return;
            queued = DispatcherQueue.TryEnqueue(() => { if (!closed) Dismiss(); });
        });
        if (outside == null)
            Activated += (_, args) =>
            {
                if (!closed && args.WindowActivationState == WindowActivationState.Deactivated) Dismiss();
            };
        Closed += (_, _) => { closed = true; outside?.Dispose(); };
    }

    bool dismissing;

    internal void Dismiss()
    {
        if (dismissing) return;
        dismissing = true;
        SystemBackdrop = null;
        Close();
    }

    internal void SetTheme(bool light)
    {
        bool changed = lightTheme != light;
        lightTheme = light;
        frame.RequestedTheme = light ? ElementTheme.Light : ElementTheme.Dark;
        emptyIcon.Foreground = ClipInk(Color.FromArgb(255, 147, 200, 255));
        acrylic?.SetTheme(light);
        frame.Background = new SolidColorBrush(acrylic == null ? DockAcrylic.SurfaceColor(light) : Microsoft.UI.Colors.Transparent);
        if (changed && items.Count != 0) Update(items);
    }

    Action<ClipItem> Remove { get; }

    internal void Update(IReadOnlyList<ClipItem> entries)
    {
        items = entries;
        selection.IntersectWith(entries.Select(item => item.Path));
        rows.Children.Clear();
        empty.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var item in entries) rows.Children.Add(CreateRow(item));
        description.Text = entries.Count == 0
            ? "Copy or drag files and folders from File Explorer."
            : "Select items to drag, copy, or attach to a chat.";
        clear.IsEnabled = entries.Count != 0;
        UpdateSelection();
    }

    SolidColorBrush ClipInk(Color color)
    {
        if (lightTheme) color = Color.FromArgb(255, (byte)(color.R * .41), (byte)(color.G * .41), (byte)(color.B * .41));
        return new SolidColorBrush(color);
    }

    Grid CreateRow(ClipItem item)
    {
        var (glyph, color) = item.Icon;
        var icon = Glyph(glyph, 21);
        icon.Foreground = ClipInk(color);
        var check = new CheckBox { MinWidth = 32, Padding = new Thickness(0), IsChecked = selection.Contains(item.Path), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(check, "Select " + item.Name);
        var title = new TextBlock { Text = item.Name, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
        var location = new TextBlock { Text = System.IO.Path.GetDirectoryName(item.Path) ?? (item.Folder ? "Folder" : "File"),
            TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 11, Opacity = .7 };
        var label = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center, Children = { title, location } };
        var target = new Grid { Padding = new Thickness(0, 6, 0, 6), ColumnSpacing = 10,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        target.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(25) });
        target.ColumnDefinitions.Add(new ColumnDefinition());
        target.Children.Add(icon);
        Grid.SetColumn(label, 1);
        target.Children.Add(label);
        ToolTipService.SetToolTip(target, item.Path);
        MakeDraggable(target, () => selection.Contains(item.Path) ? Selected() : [item],
            () => check.IsChecked = check.IsChecked != true);
        var dismiss = IconButton("\uE711", "Remove " + item.Name, () => Remove(item));
        var row = new Grid { CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 0, 4, 0), ColumnSpacing = 3 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(check);
        Grid.SetColumn(target, 1);
        row.Children.Add(target);
        Grid.SetColumn(dismiss, 2);
        row.Children.Add(dismiss);

        void ColorRow(bool hover) =>
            row.Background = new SolidColorBrush(selection.Contains(item.Path) ? Color.FromArgb(48, 127, 178, 255)
                : Color.FromArgb(hover ? (byte)37 : (byte)17, 122, 110, 114));
        check.Checked += (_, _) => { selection.Add(item.Path); ColorRow(false); UpdateSelection(); };
        check.Unchecked += (_, _) => { selection.Remove(item.Path); ColorRow(false); UpdateSelection(); };
        row.PointerEntered += (_, _) => ColorRow(true);
        row.PointerExited += (_, _) => ColorRow(false);
        ColorRow(false);
        return row;
    }

    ClipItem[] Selected() => items.Where(item => selection.Contains(item.Path)).ToArray();

    void UpdateSelection()
    {
        copy.IsEnabled = selection.Count != 0;
        drag.Opacity = copy.IsEnabled ? 1 : .45;
        attach.IsEnabled = Selected().Any(item => !item.Folder);
        dragLabel.Text = selection.Count > 0 ? $"Drag {selection.Count} selected" : "Drag selected";
    }

    void CopySelection()
    {
        var paths = Selected().Select(item => item.Path).ToArray();
        if (paths.Length == 0) return;
        description.Text = FileClipboard.TryCopy(hwnd, paths) ? $"Copied {paths.Length} to the Windows clipboard."
            : "The Windows clipboard is busy. Try copying again.";
    }

    static void MakeDraggable(FrameworkElement element, Func<ClipItem[]> entries, Action? tap = null)
    {
        element.CanDrag = true;
        if (tap != null) element.Tapped += (_, _) => tap();
        element.DragStarting += async (_, e) =>
        {
            var selected = entries();
            if (selected.Length == 0) { e.Cancel = true; return; }
            var deferral = e.GetDeferral();
            try
            {
                var items = new List<IStorageItem>();
                foreach (var entry in selected)
                {
                    try
                    {
                        IStorageItem item = entry.Folder
                            ? await StorageFolder.GetFolderFromPathAsync(entry.Path)
                            : await StorageFile.GetFileFromPathAsync(entry.Path);
                        items.Add(item);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
                        or System.Runtime.InteropServices.COMException) { }
                }
                if (items.Count == 0) e.Cancel = true;
                else
                {
                    e.Data.RequestedOperation = DataPackageOperation.Copy;
                    e.Data.SetStorageItems(items, true);
                }
            }
            finally { deferral.Complete(); }
        };
    }

    static FontIcon Glyph(string glyph, double size) => new() { FontFamily = new FontFamily("Segoe Fluent Icons"), Glyph = glyph, FontSize = size };

    static Button IconButton(string glyph, string name, Action action)
    {
        var button = new Button { Content = Glyph(glyph, 14), Width = 34, Height = 32,
            Padding = new Thickness(0), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(0),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
        AutomationProperties.SetName(button, name);
        ToolTipService.SetToolTip(button, name);
        button.Click += (_, _) => action();
        return button;
    }
}

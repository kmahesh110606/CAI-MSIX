using System.Runtime.InteropServices;
using System.Text.Json;
using System.Numerics;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.Media.Control;
using Windows.UI;

namespace Cai.WidgetDock;

sealed class DockWindow : Window
{
    readonly StackPanel strip = new() { Orientation = Orientation.Horizontal, Spacing = 3, Padding = new Thickness(3), VerticalAlignment = VerticalAlignment.Center };
    readonly Button search, chat, shelf, play, previous, next, closeVoice;
    readonly ListeningStrip listening;
    readonly NowPlayingWave nowPlaying = new();
    readonly Grid surface;
    readonly DockAcrylic? acrylic;
    Flyout? explorerSearch;
    readonly List<ClipItem> files = new();
    readonly Windows.UI.ViewManagement.UISettings visualSettings = new();
    ClipboardShelf? openShelf;
    uint? clipboardSequence;
    int shelfRequest;
    bool readingClipboard;
    static readonly (Color, Color, Color) SearchColor = Colors(0xB6F1FF, 0x43B7F8, 0x1454B7);
    static readonly (Color, Color, Color) ChatColor = Colors(0xDDC8FF, 0xAC79FF, 0x693AB6);
    static readonly (Color, Color, Color) VoiceColor = Colors(0xFFB181, 0xEC4D31, 0xA7241B);
    static readonly (Color, Color, Color) ShelfColor = Colors(0xC6FFE4, 0x44DAB0, 0x0C7764);
    static readonly (Color, Color, Color) MediaColor = Colors(0xFFF0B9, 0xF7AA46, 0x9A4E05);
    static (Color, Color, Color) Colors(int highlight, int mid, int shade) =>
        (Rgb(highlight), Rgb(mid), Rgb(shade));

    static Color Rgb(int rgb) => Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    readonly DispatcherTimer hoverTimer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    Button? hoveredAction;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(240) };
    readonly IntPtr hwnd;
    DockPermissions permissions = new(false, false, false, false, false);
    GlobalSystemMediaTransportControlsSessionManager? media;
    GlobalSystemMediaTransportControlsSession? session;
    bool isExplorer, isSettings, isBrowser, refreshingMedia, mediaPlaying;
    string? artworkKey, mediaLabel;
    Color? artworkColor;
    double? mediaProgress;
    IntPtr explorerWindow;
    string context = "";
    int ticks;
    RectInt32? placement;

    internal DockWindow()
    {
        Title = "CAI taskbar launcher";
        hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        AppWindow.IsShownInSwitchers = false;
        var presenter = (OverlappedPresenter)AppWindow.Presenter;
        presenter.SetBorderAndTitleBar(false, false);
        presenter.IsResizable = presenter.IsMaximizable = presenter.IsMinimizable = false;
        presenter.IsAlwaysOnTop = true;
        Native.DisableActivation(hwnd);
        if (DockAcrylic.Supported) SystemBackdrop = acrylic = new DockAcrylic();
        surface = new Grid
        {
            RequestedTheme = ElementTheme.Dark,
            Background = new SolidColorBrush(acrylic == null ? DockAcrylic.SurfaceColor(false) : Microsoft.UI.Colors.Transparent),
            Children = { strip }
        };
        Content = surface;

        search = IconButton("Search with CAI", Search, SearchColor, "search");
        chat = IconButton("Open CAI chat", () => Send("chat"), ChatColor, "chat");
        shelf = IconButton("Clipboard shelf", () =>
        {
            if (openShelf != null) openShelf.Dismiss();
            else ShowShelf();
        }, ShelfColor, "clipboard");
        previous = IconButton("Previous track", () => _ = Transport("previous"), MediaColor, "previous");
        play = IconButton("Play or pause", () => _ = Transport("play"), MediaColor, "play", nowPlaying);
        next = IconButton("Next track", () => _ = Transport("next"), MediaColor, "next");
        closeVoice = IconButton("Stop listening", () => Send("voice-stop"), VoiceColor, "dismiss");
        listening = new ListeningStrip(closeVoice);
        surface.Children.Add(listening);
        foreach (var action in new[] { search, chat, shelf, previous, play, next }) strip.Children.Add(action);
        strip.AllowDrop = true;
        strip.DragOver += DragOver;
        strip.Drop += DropFiles;
        shelf.AllowDrop=true;
        timer.Tick += (_, _) => Tick();
        hoverTimer.Tick += (_, _) => UpdatePointerHover();
        Closed += (_, _) =>
        {
            timer.Stop();
            hoverTimer.Stop();
            listening.Show(false, 0, false);
            nowPlaying.Show(false, false, null, null, permissions.Light);
            openShelf?.Dismiss();
        };
    }

    internal void ShutDown()
    {
        openShelf?.Dismiss();
        SystemBackdrop = null;
        Close();
    }

    static void Send(string action, string[]? paths = null, long window = 0, string? text = null)
    {
        Console.WriteLine(JsonSerializer.Serialize(new { action, paths, window, text }));
        Console.Out.Flush();
    }

    internal void SetPermissions(DockPermissions current)
    {
        var previousState = permissions;
        permissions = current;
        if (current.Light != previousState.Light)
        {
            surface.RequestedTheme = current.Light ? ElementTheme.Light : ElementTheme.Dark;
            acrylic?.SetTheme(current.Light);
            if (acrylic == null) surface.Background = new SolidColorBrush(DockAcrylic.SurfaceColor(current.Light));
            foreach (var action in new[] { search, chat, shelf, previous, play, next, closeVoice })
                Icon(action).SetTheme(current.Light);
            openShelf?.SetTheme(current.Light);
        }
        search.IsEnabled = current.Search;
        shelf.IsEnabled = current.Documents;
        if (!current.Documents)
        {
            files.Clear();
            clipboardSequence = null;
            openShelf?.Dismiss();
        }
        if (current.VoiceActive && !previousState.VoiceActive) explorerSearch?.Hide();
        Tick();
        if (current.SearchActive && !previousState.SearchActive) Animate(search);
        if (current.ChatActive && !previousState.ChatActive) Animate(chat);
        if (current.OpenShelf != shelfRequest)
        {
            shelfRequest = current.OpenShelf;
            ShowShelf();
        }
        UpdateActionLabels();
        if (!timer.IsEnabled) timer.Start();
    }

    static LauncherIcon Icon(Button button) => (LauncherIcon)button.Content;

    Button IconButton(string name, Action click, (Color, Color, Color) accent, string shape, FrameworkElement? backdrop = null)
    {
        var icon = new LauncherIcon(shape, accent, backdrop);
        var button = new Button { Content = icon, Template = (ControlTemplate)Application.Current.Resources["TransparentLauncherButton"], Width = 34, Height = 32,
            Padding = new Thickness(0), BorderThickness = new Thickness(0), UseSystemFocusVisuals = true,
            VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(button, name);
        ToolTipService.SetToolTip(button, name);
        button.IsEnabledChanged += (_, _) => button.Opacity = button.IsEnabled ? 1 : .4;
        button.Click += (_, _) => { Animate(button); click(); };
        return button;
    }

    void UpdatePointerHover()
    {
        Button? action = null;
        if (AppWindow.IsVisible && surface.XamlRoot is { } root && Native.PointerInWindow(hwnd, out int x, out int y))
        {
            var point = new Windows.Foundation.Point(x / root.RasterizationScale, y / root.RasterizationScale);
            if (listening.Visibility == Visibility.Visible)
            {
                if (ContainsPointer(closeVoice, point)) action = closeVoice;
            }
            else
            {
                foreach (var child in strip.Children)
                {
                    if (child is Button button && ContainsPointer(button, point)) { action = button; break; }
                }
            }
        }
        if (action == hoveredAction) return;
        if (hoveredAction != null) Icon(hoveredAction).Hover(false);
        hoveredAction = action;
        if (action != null) Icon(action).Hover(true);
    }

    bool ContainsPointer(Button button, Windows.Foundation.Point pointer)
    {
        if (button.Visibility != Visibility.Visible || !button.IsEnabled || button.ActualWidth <= 0) return false;
        var origin = button.TransformToVisual(surface).TransformPoint(new Windows.Foundation.Point());
        return pointer.X >= origin.X && pointer.X < origin.X + button.ActualWidth &&
            pointer.Y >= origin.Y && pointer.Y < origin.Y + button.ActualHeight;
    }

    void Animate(Button button)
    {
        if (!visualSettings.AnimationsEnabled || button.Content is not LauncherIcon icon || icon.ActualWidth == 0) return;
        var visual = ElementCompositionPreview.GetElementVisual(icon);
        visual.CenterPoint = new Vector3((float)icon.ActualWidth / 2, (float)icon.ActualHeight / 2, 0);
        var animation = visual.Compositor.CreateVector3KeyFrameAnimation();
        animation.InsertKeyFrame(0, Vector3.One);
        animation.InsertKeyFrame(.35f, new Vector3(1.28f, 1.28f, 1));
        animation.InsertKeyFrame(.68f, new Vector3(.94f, .94f, 1));
        animation.InsertKeyFrame(1, Vector3.One);
        animation.Duration = TimeSpan.FromMilliseconds(340);
        visual.StartAnimation("Scale", animation);
    }

    void Search()
    {
        if (!permissions.Search) return;
        if (isBrowser) { Send("web"); return; }
        if (!isExplorer || explorerWindow == IntPtr.Zero) { Send("search"); return; }
        var selectedWindow = explorerWindow.ToInt64();
        var query = new TextBox { PlaceholderText = "Search this Explorer folder", MinWidth = 226 };
        AutomationProperties.SetName(query, "Search this Explorer folder");
        var open = new Button { Content = "Search" };
        var content = new StackPanel { Spacing = 8, Children = { query, open } };
        var flyout = new Flyout { ShouldConstrainToRootBounds = false, Content = content, Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.Top };
        void Submit()
        {
            if (string.IsNullOrWhiteSpace(query.Text)) return;
            Send("folder-search", window: selectedWindow, text: query.Text.Trim());
            flyout.Hide();
        }
        open.Click += (_, _) => Submit();
        query.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Enter) { e.Handled = true; Submit(); } };
        flyout.Opened += (_, _) => { Animate(search); query.Focus(FocusState.Programmatic); };
        flyout.Closed += (_, _) => { explorerSearch = null; };
        explorerSearch = flyout;
        ShowInteractiveFlyout(flyout,search);
    }

    void DragOver(object sender, DragEventArgs e)
    {
        if (!permissions.Documents || !e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.Handled = true;
        e.DragUIOverride.Caption = "Keep in CAI Clipboard shelf";
    }

    async void DropFiles(object sender, DragEventArgs e)
    {
        if (!permissions.Documents || !e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        e.Handled = true;
        var deferral = e.GetDeferral();
        try
        {
            var items = await e.DataView.GetStorageItemsAsync();
            if (permissions.Documents)
                AddItems(items.Select(item => new ClipItem(item.Path, item.IsOfType(Windows.Storage.StorageItemTypes.Folder))));
        }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException) { }
        finally { deferral.Complete(); }
    }

    async void SyncClipboard()
    {
        if (!permissions.Documents) return;
        var sequence = FileClipboard.GetClipboardSequenceNumber();
        if (readingClipboard || clipboardSequence == sequence) return;
        readingClipboard = true;
        try
        {
            var entries = await Task.Run(ReadClipboardItems);
            if (entries == null || !permissions.Documents || clipboardSequence == sequence ||
                FileClipboard.GetClipboardSequenceNumber() != sequence) return;
            clipboardSequence = sequence;
            AddItems(entries);
        }
        finally { readingClipboard = false; }
    }

    static List<ClipItem>? ReadClipboardItems()
    {
        if (!FileClipboard.TryRead(out var paths)) return null;
        var entries = new List<ClipItem>();
        foreach (var path in paths)
        {
            try { entries.Add(new ClipItem(path, (File.GetAttributes(path) & FileAttributes.Directory) != 0)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            { entries.Add(new ClipItem(path, false)); }
        }
        return entries;
    }

    void AddItems(IEnumerable<ClipItem> items)
    {
        bool changed = false;
        foreach (var item in items.Reverse())
        {
            if (string.IsNullOrWhiteSpace(item.Path) || files.Any(existing =>
                string.Equals(existing.Path, item.Path, StringComparison.OrdinalIgnoreCase))) continue;
            files.Insert(0, item);
            if (files.Count > FileClipboard.Capacity) files.RemoveAt(files.Count - 1);
            changed = true;
        }
        if (changed)
        {
            UpdateShelf();
            Animate(shelf);
        }
    }

    void UpdateShelf()
    {
        openShelf?.Update(files.ToArray());
        UpdateActionLabels();
    }

    void ShowShelf()
    {
        if (!permissions.Documents) return;
        SyncClipboard();
        if (openShelf != null) { openShelf.Activate(); return; }
        var window = new ClipboardShelf(Native.ShelfBounds(placement),
            item => { files.Remove(item); UpdateShelf(); },
            () => { files.Clear(); clipboardSequence = FileClipboard.GetClipboardSequenceNumber(); UpdateShelf(); },
            paths => { if (permissions.Documents) Send("attach", paths); }, IsShelfToggleAt);
        window.SetTheme(permissions.Light);
        openShelf = window;
        window.Closed += (_, _) => { openShelf = null; UpdateActionLabels(); };
        window.Update(files.ToArray());
        window.Activate();
        UpdateActionLabels();
        Animate(shelf);
    }

    bool IsShelfToggleAt(int x, int y)
    {
        if (placement == null || strip.Visibility != Visibility.Visible || !shelf.IsEnabled) return false;
        var origin = shelf.TransformToVisual(surface).TransformPoint(new Windows.Foundation.Point());
        double scale = surface.XamlRoot?.RasterizationScale ?? 1;
        var bounds = placement.Value;
        double left = bounds.X + origin.X * scale, top = bounds.Y + origin.Y * scale;
        return x >= left && x < left + shelf.ActualWidth * scale && y >= top && y < top + shelf.ActualHeight * scale;
    }

    void ShowInteractiveFlyout(Flyout flyout,Button anchor)
    {
        Native.SetPassive(hwnd,false);
        Activate();
        flyout.Closed+=(_,_)=>Native.SetPassive(hwnd,true);
        flyout.ShowAt(anchor);
    }

    void UpdateActionLabels()
    {
        Icon(search).SetSymbol(isBrowser ? "globe" : "search");
        ToolTipService.SetToolTip(search, isExplorer ? "Search this Explorer folder" : isBrowser ? "Search the web in CAI" : "Search with CAI");
        var chatLabel = permissions.ChatActive ? "Close CAI chat pane" : isSettings ? "Ask CAI about Windows settings" : "Open CAI chat";
        AutomationProperties.SetName(chat, chatLabel);
        ToolTipService.SetToolTip(chat, chatLabel);
        var label = files.Count == 0 ? "Clipboard shelf" : $"Clipboard shelf ({files.Count} items)";
        AutomationProperties.SetName(shelf, label);
        ToolTipService.SetToolTip(shelf, label);
    }

    void Tick()
    {
        SyncClipboard();
        bool voiceActive = permissions.Voice && permissions.VoiceActive;
        if (voiceActive || !permissions.ShowStrip) strip.Visibility = Visibility.Collapsed;
        if (!permissions.ShowStrip && !voiceActive)
        {
            listening.Show(false, 0, false);
            nowPlaying.Show(false, false, null, null, permissions.Light);
            if (AppWindow.IsVisible) AppWindow.Hide();
            hoverTimer.Stop();
            UpdatePointerHover();
            placement = null;
            return;
        }
        var foreground = Native.Foreground();
        var kind = openShelf != null && foreground == WinRT.Interop.WindowNative.GetWindowHandle(openShelf)
            ? null : Native.Context(foreground, hwnd);
        if (kind != null && (context != kind || kind == "Explorer" && explorerWindow != foreground))
        {
            context = kind;
            isExplorer = kind == "Explorer";
            isSettings = kind == "Settings";
            isBrowser = kind == "Browser";
            explorerWindow = isExplorer ? foreground : IntPtr.Zero;
            UpdateActionLabels();
        }
        if (permissions.ShowStrip && permissions.Controls && ++ticks % 5 == 1) _ = RefreshMedia();
        var mediaVisible = permissions.ShowStrip && permissions.Controls && session != null;
        foreach (var control in new[] { previous, play, next }) control.Visibility = mediaVisible ? Visibility.Visible : Visibility.Collapsed;
        var width = (mediaVisible ? 6 : 3) * 37 + 3;
        if (!Native.TryTaskbar(foreground, width, out var bounds))
        {
            listening.Show(false, 0, false);
            nowPlaying.Show(false, false, null, null, permissions.Light);
            if (AppWindow.IsVisible) AppWindow.Hide();
            hoverTimer.Stop();
            UpdatePointerHover();
            placement = null;
            return;
        }

        if (placement != bounds)
        {
            AppWindow.MoveAndResize(bounds);
            placement = bounds;
        }
        listening.Show(voiceActive, permissions.VoiceLevel, visualSettings.AnimationsEnabled);
        nowPlaying.Show(mediaVisible && !voiceActive, mediaPlaying && visualSettings.AnimationsEnabled, mediaProgress, artworkColor, permissions.Light);
        if (!voiceActive) strip.Visibility = Visibility.Visible;
        bool show=!AppWindow.IsVisible;
        if (show) AppWindow.Show(false);
        Native.KeepAboveTaskbar(hwnd,bounds,show);
        if (!hoverTimer.IsEnabled) hoverTimer.Start();
    }

    async Task RefreshMedia()
    {
        if (refreshingMedia || !permissions.Controls) return;
        refreshingMedia = true;
        try
        {
            media ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (!permissions.Controls || !permissions.ShowStrip) return;
            var current = media.GetCurrentSession();
            var status = current?.GetPlaybackInfo().PlaybackStatus;
            mediaPlaying = status == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            session = mediaPlaying || status == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused ? current : null;
            Icon(play).SetSymbol(mediaPlaying ? "pause" : "play");
            var playLabel = mediaPlaying ? "Pause" : "Play";
            AutomationProperties.SetName(play, playLabel);
            if (session == null)
            {
                artworkKey = null;
                mediaLabel = null;
                artworkColor = null;
                mediaProgress = null;
                return;
            }
            var timeline = session.GetTimelineProperties();
            var duration = timeline.EndTime - timeline.StartTime;
            var elapsed = timeline.Position - timeline.StartTime;
            if (mediaPlaying) elapsed += DateTimeOffset.UtcNow - timeline.LastUpdatedTime;
            mediaProgress = duration > TimeSpan.Zero ? Math.Clamp(elapsed.TotalSeconds / duration.TotalSeconds, 0, 1) : null;
            var track = await session.TryGetMediaPropertiesAsync();
            if (!permissions.Controls || !permissions.ShowStrip) return;
            var key = string.Join("\u001F", session.SourceAppUserModelId, track.Title, track.Artist, track.AlbumTitle, track.TrackNumber);
            if (artworkKey != key)
            {
                artworkKey = key;
                artworkColor = null;
                artworkColor = await NowPlayingWave.ReadArtworkColor(track.Thumbnail);
                mediaLabel = string.Join(" · ", new[] { track.Title, track.Artist }.Where(text => !string.IsNullOrWhiteSpace(text)));
            }
            ToolTipService.SetToolTip(play, string.IsNullOrEmpty(mediaLabel) ? playLabel : $"{playLabel} · {mediaLabel}");
            AutomationProperties.SetHelpText(play, mediaLabel ?? "");
        }
        catch (COMException)
        {
            session = null;
            mediaPlaying = false;
            artworkKey = null;
            mediaLabel = null;
            artworkColor = null;
            mediaProgress = null;
        }
        finally { refreshingMedia = false; }
    }

    async Task Transport(string action)
    {
        var target = session;
        if (!permissions.Controls || target == null) return;
        try
        {
            if (action == "previous") await target.TrySkipPreviousAsync();
            else if (action == "next") await target.TrySkipNextAsync();
            else await target.TryTogglePlayPauseAsync();
            await RefreshMedia();
        }
        catch (COMException) { }
    }
}

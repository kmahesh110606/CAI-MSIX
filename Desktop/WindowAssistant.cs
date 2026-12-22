using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Automation;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace CaiDesktop
{
    internal static class WindowAssistant
    {
        internal sealed class AppWindow
        {
            internal IntPtr Handle;
            internal string App, Title;
        }

        delegate bool WindowCallback(IntPtr window, IntPtr data);
        [DllImport("user32.dll")] static extern bool EnumWindows(WindowCallback callback, IntPtr data);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr window, int command);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr window, StringBuilder value, int count);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
        [StructLayout(LayoutKind.Sequential)] struct Bounds { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Bounds box);
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr window, IntPtr context, uint options);
        [DllImport("user32.dll")] static extern bool GetWindowDisplayAffinity(IntPtr window, out uint affinity);

        internal static List<AppWindow> List()
        {
            var result = new List<AppWindow>();
            int ownPid;
            using (var self = Process.GetCurrentProcess()) ownPid = self.Id;
            EnumWindows((window, _) =>
            {
                if (!IsWindowVisible(window) || (DwmGetWindowAttribute(window, 14, out int cloaked, 4) == 0 && cloaked != 0)) return true;
                GetWindowThreadProcessId(window, out var pid);
                if (pid == ownPid || pid == 0) return true;
                var title = new StringBuilder(360);
                if (GetWindowText(window, title, title.Capacity) == 0 || title.ToString() == "Program Manager") return true;
                try
                {
                    using (var process = Process.GetProcessById(pid))
                        result.Add(new AppWindow { Handle = window, Title = title.ToString(), App = process.ProcessName });
                }
                catch (ArgumentException) { }
                return result.Count < 40;
            }, IntPtr.Zero);
            return result;
        }

        internal static bool Navigate(AppWindow window, string action)
        {
            if (!IsWindowVisible(window.Handle)) return false;
            if (action == "minimize") return ShowWindowAsync(window.Handle, 6);
            if (action == "maximize") ShowWindowAsync(window.Handle, 3);
            else if (action == "restore" || IsIconic(window.Handle)) ShowWindowAsync(window.Handle, 9);
            return SetForegroundWindow(window.Handle);
        }

        internal static string Read(AppWindow window, int limit, bool editorOutput = false)
        {
            var excerpts = new HashSet<string>(StringComparer.Ordinal);
            int size = 0;
            void Add(string value)
            {
                if (string.IsNullOrWhiteSpace(value) || size >= limit) return;
                value = Regex.Replace(value.Trim(), @"[\t ]+", " ");
                if (value.Length > limit - size) value = value.Substring(0, limit - size);
                if (excerpts.Add(value)) size += value.Length + 1;
            }
            try
            {
                var root = AutomationElement.FromHandle(window.Handle);
                var walker = TreeWalker.ControlViewWalker;
                var queue = new Queue<(AutomationElement item, bool inOutput)>();
                queue.Enqueue((root, false));
                var elapsed = Stopwatch.StartNew();
                for (int scanned = 0; queue.Count > 0 && size < limit && scanned < 330 && elapsed.ElapsedMilliseconds < 1500; scanned++)
                {
                    var (item, inOutput) = queue.Dequeue();
                    var current = item.Current;
                    if (current.IsPassword || current.IsOffscreen) continue;
                    var name = current.Name ?? "";
                    var type = current.ControlType;
                    if (editorOutput)
                    {
                        inOutput |= type != ControlType.Window && Regex.IsMatch(name,
                            @"^(?:integrated )?(?:terminal|output|debug console|chat|agent|copilot)(?:\b|$)", RegexOptions.IgnoreCase);
                        if (inOutput)
                        {
                            if (type != ControlType.Edit) Add(name);
                            if (size < limit && item.TryGetCurrentPattern(TextPattern.Pattern, out object panel))
                                foreach (var visible in ((TextPattern)panel).GetVisibleRanges())
                                {
                                    if (size >= limit) break;
                                    Add(visible.GetText(limit - size));
                                }
                        }
                    }
                    else if (type != ControlType.Edit && type != ControlType.MenuItem)
                    {
                        Add(name);
                        if (type == ControlType.Document && size < limit && item.TryGetCurrentPattern(TextPattern.Pattern, out object text))
                            Add(((TextPattern)text).DocumentRange.GetText(limit - size));
                    }
                    for (var child = walker.GetFirstChild(item); child != null && queue.Count < 180; child = walker.GetNextSibling(child))
                        queue.Enqueue((child, inOutput));
                }
            }
            catch (ElementNotAvailableException) { }
            catch (COMException) { }
            catch (InvalidOperationException) { }
            catch (UnauthorizedAccessException) { }
            return string.Join("\n", excerpts);
        }

        internal static async Task<string> ReadScreen(AppWindow window, int limit)
        {
            var exposed = Read(window, limit);
            if (exposed.Length >= 100 || IsIconic(window.Handle) ||
                (GetWindowDisplayAffinity(window.Handle, out var affinity) && affinity != 0)) return exposed;
            try
            {
                var engine = OcrEngine.TryCreateFromUserProfileLanguages();
                if (engine == null || !GetWindowRect(window.Handle, out var box)) return exposed;
                int width = box.Right - box.Left, height = box.Bottom - box.Top;
                if (width < 32 || height < 24 || width > 7680 || height > 4320) return exposed;
                using (var image = new Bitmap(width, height, PixelFormat.Format24bppRgb))
                using (var graphics = Graphics.FromImage(image))
                {
                    var context = graphics.GetHdc();
                    bool rendered;
                    try { rendered = PrintWindow(window.Handle, context, 2); }
                    finally { graphics.ReleaseHdc(context); }
                    if (!rendered) return exposed;
                    double scale = Math.Min(1, OcrEngine.MaxImageDimension / (double)Math.Max(width, height));
                    using (var resized = new Bitmap(image, (int)(width * scale), (int)(height * scale)))
                    using (var encoded = new MemoryStream())
                    using (var stream = new InMemoryRandomAccessStream())
                    {
                        resized.Save(encoded, ImageFormat.Png);
                        using (var writer = new DataWriter(stream))
                        {
                            writer.WriteBytes(encoded.ToArray());
                            await writer.StoreAsync();
                            writer.DetachStream();
                        }
                        stream.Seek(0);
                        var decoder = await BitmapDecoder.CreateAsync(stream);
                        using (var pixels = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore))
                        {
                            var text = (await engine.RecognizeAsync(pixels)).Text;
                            if (string.IsNullOrWhiteSpace(text)) return exposed;
                            var result = string.IsNullOrWhiteSpace(exposed) ? text : exposed + "\n" + text;
                            return result.Length > limit ? result.Substring(0, limit) : result;
                        }
                    }
                }
            }
            catch (Exception error) when (error is COMException || error is ArgumentException || error is IOException || error is InvalidOperationException)
            { return exposed; }
        }

        internal static bool IsEditor(AppWindow window) => window.App.Equals("Code", StringComparison.OrdinalIgnoreCase) ||
            window.App.Equals("Code - Insiders", StringComparison.OrdinalIgnoreCase) ||
            window.App.Equals("VSCodium", StringComparison.OrdinalIgnoreCase);
    }

    public partial class Desk
    {
        IntPtr lastNavigatedWindow;
        string recentWindowEvidence;
        async Task<bool> WindowRequest(string input)
        {
            const RegexOptions options = RegexOptions.IgnoreCase;
            input = Regex.Replace(input.TrimEnd('.', '!', '?'), @"\s+(?:that(?:'s| is| are)|which (?:is|are)) open$", "", options);
            var move = Regex.Match(input, @"^(?<action>switch to|focus|activate|go to|bring (?:up|to front)|minimize|maximize|restore)\s+(?:the\s+)?(?<target>.+?)(?:\s+window)?$", options);
            bool listing = Regex.IsMatch(input, @"^(?:(?:list|show|what are) (?:me )?(?:the |my |all )?(?:open windows|running apps)|what windows are open)$", options);
            var describe = Regex.Match(input, @"^(?:(?:describe|summarize|explain|read|check)\s+(?:what(?:'?s| is) (?:in|on)\s+)?(?:(?:each|every|all|the|my|this|current|active|open)\s+)*(?<target>screen|windows?|.+? window)|what(?:'?s| is) (?:on|in) (?:my|the|this) (?<target>screen|windows?))$", options);
            if (!move.Success && !listing && !describe.Success) return false;
            RequireControls();
            privateChat = true;
            var windows = WindowAssistant.List();
            if (windows.Count == 0) { Note("CAI", "Windows has no accessible app windows open."); return true; }
            string target = move.Success ? move.Groups["target"].Value : describe.Groups["target"].Value;
            if (move.Success)
            {
                var cycle = target.Equals("next", StringComparison.OrdinalIgnoreCase) ? 1 : target.Equals("previous", StringComparison.OrdinalIgnoreCase) ? -1 : 0;
                WindowAssistant.AppWindow[] matches;
                if (cycle != 0)
                {
                    var order = windows.OrderBy(window => window.App).ThenBy(window => window.Title).ToList();
                    int position = order.FindIndex(window => window.Handle == lastNavigatedWindow);
                    if (position < 0) position = order.IndexOf(windows[0]);
                    matches = new[] { order[(position + cycle + order.Count) % order.Count] };
                }
                else matches = windows.Where(window => MatchesWindow(window, target)).ToArray();
                if (matches.Length == 0 && move.Groups["action"].Value.Equals("go to", StringComparison.OrdinalIgnoreCase)) return false;
                if (matches.Length != 1)
                {
                    Note("CAI", matches.Length == 0 ? "No open window matches " + target + "." :
                        "Several windows match. Use a more specific title.\n\n" + string.Join("\n", matches.Select(window => "- " + window.Title)));
                    return true;
                }
                var selected = matches[0];
                var action = move.Groups["action"].Value.ToLowerInvariant();
                var changed = WindowAssistant.Navigate(selected, action);
                if (changed) lastNavigatedWindow = selected.Handle;
                Note("CAI", changed ? "Sent the window action to **" + selected.Title + "**." : "Windows did not grant focus to **" + selected.Title + "**.");
                return true;
            }
            if (listing)
            {
                Note("CAI", "### Open windows\n" + string.Join("\n", windows.Select(window => "- " + window.Title + " · " + window.App)));
                return true;
            }
            var selectedWindows = target.Equals("windows", StringComparison.OrdinalIgnoreCase) || Regex.IsMatch(input, @"\b(each|every|all)\b", options)
                ? windows : target.Equals("screen", StringComparison.OrdinalIgnoreCase) || target.Equals("window", StringComparison.OrdinalIgnoreCase)
                    ? windows.Take(1).ToList() : windows.Where(window => MatchesWindow(window, target.Substring(0, target.Length - 7))).ToList();
            if (selectedWindows.Count == 0) { Note("CAI", "No open window matched that title."); return true; }
            await WaitForModelDiscovery();
            var provider = Network.Effective(state, input, localOnly: true);
            var observed = new List<(WindowAssistant.AppWindow window, string excerpt)>();
            foreach (var window in selectedWindows)
            {
                var capture = Task.Run(() => WindowAssistant.ReadScreen(window, 850));
                observed.Add((window, await Task.WhenAny(capture, Task.Delay(2200)) == capture ? await capture : ""));
            }
            string Evidence(IEnumerable<(WindowAssistant.AppWindow window, string excerpt)> items) => string.Join("\n\n", items.Select(item =>
                item.window.Title + " (" + item.window.App + ")\n" +
                (string.IsNullOrWhiteSpace(item.excerpt) ? "Only the window title is available." : item.excerpt)));
            recentWindowEvidence = Evidence(observed.Take(4));
            if (provider == "Local")
            {
                Note("CAI", string.Join("\n\n", observed.Select(item => "**" + item.window.Title + "** · " + item.window.App + "\n\n" +
                    (string.IsNullOrWhiteSpace(item.excerpt) ? "Windows exposed the title only." : item.excerpt))));
                return true;
            }
            for (int index = 0; index < observed.Count; index += 4)
            {
                string evidence = Evidence(observed.Skip(index).Take(4));
                await ReplyWithModel(new List<(string role, string text)> { ("user", input) }, provider, deviceContext: evidence);
            }
            return true;
        }

        static bool MatchesWindow(WindowAssistant.AppWindow window, string target) =>
            window.Title.IndexOf(target, StringComparison.OrdinalIgnoreCase) >= 0 ||
            window.App.IndexOf(target, StringComparison.OrdinalIgnoreCase) >= 0 ||
            Regex.IsMatch(target, @"^vs\s*code$", RegexOptions.IgnoreCase) && WindowAssistant.IsEditor(window);
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using Newtonsoft.Json.Linq;

namespace CaiDesktop
{
    internal static class CompressionSize
    {
        const string SizePattern = @"(?<number>\d+(?:\.\d+)?)\s*(?<unit>bytes?|[kmgt]i?b|b)";
        static readonly Regex Reply = new Regex(@"^(?:(?:to|under|below|at most|max(?:imum)?)\s+)?" + SizePattern + @"\s*(?:please)?[.!]?$", RegexOptions.IgnoreCase);
        static readonly Regex Inline = new Regex(@"\b(?:to|under|below|at most|max(?:imum)?)\s+" + SizePattern + @"(?=\s*(?:please)?[.!]?\s*$)", RegexOptions.IgnoreCase);

        internal static bool TryParse(string text, out long bytes) => TryParse(Reply.Match(text.Trim()), out bytes);

        internal static long TakeInlineTarget(ref string input)
        {
            var speech = Regex.Replace(input, @"""[^""]*""", match => new string(' ', match.Length));
            var match = Inline.Match(speech);
            if (!TryParse(match, out var bytes)) return 0;
            input = input.Remove(match.Index, match.Length).Trim();
            return bytes;
        }

        static bool TryParse(Match match, out long bytes)
        {
            bytes = 0;
            if (!match.Success || !decimal.TryParse(match.Groups["number"].Value, NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out var number) || number <= 0) return false;
            var unit = match.Groups["unit"].Value.ToLowerInvariant();
            var power = unit == "b" || unit.StartsWith("byte", StringComparison.Ordinal) ? 0 : "kmgt".IndexOf(unit[0]) + 1;
            decimal multiplier = 1;
            for (int i = 0; i < power; i++) multiplier *= unit.Contains("i") ? 1024 : 1000;
            if (number > long.MaxValue / multiplier) return false;
            bytes = (long)(number * multiplier);
            return bytes > 0;
        }

        internal static string Display(long bytes)
        {
            if (bytes < 1000) return bytes.ToString("N0") + " B";
            if (bytes < 1000000) return (bytes / 1000d).ToString("0.##") + " KB";
            if (bytes < 1000000000) return (bytes / 1000000d).ToString("0.##") + " MB";
            return (bytes / 1000000000d).ToString("0.##") + " GB";
        }
    }

    public partial class Desk
    {
        sealed class CompressionRequest
        {
            internal string[] Extensions;
            internal List<string> Files;
            internal FrameworkElement Card;
            internal TextBlock Status;
        }

        CompressionRequest compression;
        string ExportRoot => Path.Combine(DataDir, "Exports", Hash(state.Email ?? ""));

        async Task AskForCompression(string input, bool pdf, bool image)
        {
            RequireDocuments();
            var target = CompressionSize.TakeInlineTarget(ref input);
            var types = pdf && !image ? Pdfs : image && !pdf ? Images : Pdfs.Concat(Images).ToArray();
            var files = SelectDocumentInputs(input, "Choose PDFs or images", types, chooseMissing:false);
            ClearCompression();
            var request = new CompressionRequest { Extensions = types, Files = files };
            compression = request;
            if (target > 0 && files.Count > 0)
            {
                await CompleteCompression(request, target);
                return;
            }

            Note("CAI", "What target size should I use for each file?");
            var choices = new StackPanel();
            var names = new TextBlock { Foreground = Brush("TextSecondary"), Margin = new Thickness(0, 0, 0, 6),
                TextWrapping = TextWrapping.Wrap };
            void UpdateFiles() => names.Text = request.Files.Count == 0 ? "Choose a PDF or image to compress."
                : string.Join(", ", request.Files.Select(Path.GetFileName));
            UpdateFiles();
            choices.Children.Add(names);
            var field = Field("Target size", target > 0 ? target.ToString(CultureInfo.InvariantCulture) + " B" : "");
            InputHints.SetPlaceholder(field, "e.g. 500 KB or 2 MB");
            field.MaxLength = 36;
            choices.Children.Add(field);
            request.Status = new TextBlock { Foreground = Brush("TextAccent"), Margin = new Thickness(0, 3, 0, 0),
                TextWrapping = TextWrapping.Wrap };
            choices.Children.Add(request.Status);
            var buttons = new WrapPanel();
            var pick = new Button { Content = "Choose files" };
            var generate = new Button { Content = "Compress to target" };
            var cancel = new Button { Content = "Cancel compression" };
            pick.Click += (_, __) =>
            {
                if (busy || compression != request || !state.AllowDocuments) return;
                var selected = PickDocumentPaths("Choose PDFs or images", request.Extensions);
                if (selected.Count == 0) return;
                request.Files = selected;
                request.Status.Text = "";
                UpdateFiles();
                field.Focus();
            };
            async Task Submit()
            {
                if (busy || compression != request) return;
                if (!CompressionSize.TryParse(field.Text, out _))
                {
                    request.Status.Text = "Enter a positive size with a unit, like 500 KB or 2 MB.";
                    return;
                }
                await Run(field.Text.Trim());
            }
            generate.Click += async (_, __) => await Submit();
            field.KeyDown += async (_, args) =>
            {
                if (args.Key == Key.Enter) { args.Handled = true; await Submit(); }
            };
            cancel.Click += (_, __) => { if (!busy && compression == request) ClearCompression(); };
            buttons.Children.Add(pick);
            buttons.Children.Add(generate);
            buttons.Children.Add(cancel);
            choices.Children.Add(buttons);
            request.Card = new Border { Child = choices, Background = Brush("Surface"), CornerRadius = new CornerRadius(12),
                MaxWidth = 460, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(14),
                Margin = new Thickness(12, 2, 12, 12) };
            Transcript.Children.Add(request.Card);
            Scroll.ScrollToEnd();
            _ = Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new Action(() =>
            {
                if (compression == request && page == "Chat") field.Focus();
            }));
        }

        void ClearCompression()
        {
            if (compression?.Card != null) Transcript.Children.Remove(compression.Card);
            compression = null;
        }

        async Task CompleteCompression(CompressionRequest request, long target)
        {
            RequireDocuments();
            if (request.Files.Count == 0)
                request.Files = attached.Where(path => HasExtension(path, request.Extensions)).ToList();
            if (request.Files.Count == 0)
            {
                if (request.Status != null) request.Status.Text = "Choose or attach the files first.";
                return;
            }

            var originalFiles = request.Files;
            var output = Path.Combine(ExportRoot, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(output);
            try
            {
                var response = await DocumentTask("compress_target", originalFiles, targetBytes:target, exportFolder:output);
                var results = new JArray();
                foreach (var export in response["exports"] as JArray ?? new JArray())
                {
                    var file = (string)export["path"];
                    if (!ExportFile(file)) continue;
                    long size = (long)export["size_bytes"];
                    bool met = (bool)export["met_target"];
                    var detail = CompressionSize.Display(size) + (met ? " · Within target" : " · Above target · Smallest available copy");
                    results.Add(new JObject { ["kind"] = "download", ["name"] = Path.GetFileName(file), ["path"] = file, ["detail"] = detail });
                }
                var failures = (response["failures"] as JArray ?? new JArray()).Select(failure =>
                    (string)failure["name"] + " — " + (string)failure["error"]).ToArray();
                var message = results.Count == 0 ? "No compressed copies were generated."
                    : "### Compressed files\nTarget: **" + CompressionSize.Display(target) + "** per file.";
                if (failures.Length > 0) message += "\n\n" + string.Join("\n\n", failures);
                Note("CAI", message, results);
                ClearCompression();
                if (results.Count > 0)
                {
                    attached.RemoveAll(path => originalFiles.Contains(path, StringComparer.OrdinalIgnoreCase));
                    RenderAttachments();
                }
            }
            finally
            {
                if (Directory.Exists(output) && !Directory.EnumerateFileSystemEntries(output).Any()) Directory.Delete(output);
            }
        }

        bool ExportFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path)) return false;
            try
            {
                return Path.GetFullPath(path).StartsWith(ExportRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
                    File.Exists(path);
            }
            catch (ArgumentException) { return false; }
        }

        void RenderDownload(JObject item)
        {
            var file = (string)item["path"];
            bool available = ExportFile(file);
            var name = available ? Path.GetFileName(file) : (string)item["name"];
            if (string.IsNullOrWhiteSpace(name)) return;
            var row = new DockPanel { Margin = new Thickness(12, 3, 12, 8) };
            var download = new Button { Content = "Download", IsEnabled = state.AllowDocuments && available };
            AutomationProperties.SetName(download, "Download " + name);
            download.Click += async (_, __) =>
            {
                try
                {
                    RequireDocuments();
                    if (!ExportFile(file)) throw new FileNotFoundException("This export is no longer available.");
                    var suffix = Path.GetExtension(file);
                    var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                    var picker = new SaveFileDialog { FileName = name, DefaultExt = suffix, Filter = $"Output files|*{suffix}",
                        InitialDirectory = Directory.Exists(downloads) ? downloads : "", OverwritePrompt = true };
                    if (picker.ShowDialog(this) != true) return;
                    if (string.Equals(Path.GetFullPath(picker.FileName), Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase)) return;
                    download.IsEnabled = false;
                    await Task.Run(() => SaveExport(file, picker.FileName));
                    download.Content = "Downloaded";
                }
                catch (Exception error) { CaiDialog.Notify(this, "Download", error.GetBaseException().Message, error: true); }
                finally { download.IsEnabled = state.AllowDocuments && ExportFile(file); }
            };
            DockPanel.SetDock(download, Dock.Right);
            row.Children.Add(download);
            row.Children.Add(new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis },
                    new TextBlock { Text = (string)item["detail"], Foreground = Brush("TextSecondary"), FontSize = 12 }
                }
            });
            Transcript.Children.Add(row);
        }

        static void SaveExport(string source, string destination)
        {
            var temp = Path.Combine(Path.GetDirectoryName(destination), ".cai-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.Copy(source, temp);
                if (File.Exists(destination)) File.Replace(temp, destination, null);
                else File.Move(temp, destination);
            }
            finally { File.Delete(temp); }
        }
    }
}

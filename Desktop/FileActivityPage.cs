using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Forms = System.Windows.Forms;

namespace CaiDesktop
{
    internal sealed class ActionScratch : IDisposable
    {
        readonly string root;
        internal string Path { get; }

        internal ActionScratch(string baseFolder)
        {
            root = System.IO.Path.GetFullPath(baseFolder);
            Path = System.IO.Path.Combine(root, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public void Dispose()
        {
            if (!string.Equals(System.IO.Path.GetDirectoryName(Path), root, StringComparison.OrdinalIgnoreCase)) return;
            try { Directory.Delete(Path, true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public partial class Desk
    {
        bool fileActionRunning;
        static readonly string[] BatchTextExtensions = { ".txt", ".md", ".csv", ".tsv", ".json", ".xml", ".rst", ".log", ".ini" };
        FileActivity Activity => new FileActivity(Path.Combine(DataDir, "File activity", Hash(state.Email ?? "")));
        ActionScratch MakeActionScratch() => new ActionScratch(Path.Combine(DataDir, "Action staging"));

        static string FileLeaf(string name)
        {
            name = name.Trim();
            if (name.Length == 0 || name == "." || name == ".." || name.EndsWith(".", StringComparison.Ordinal) ||
                name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                Regex.IsMatch(name, @"^(?:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)", RegexOptions.IgnoreCase))
                throw new ArgumentException("Enter a valid Windows filename.");
            return name;
        }

        async Task<FileActivityEntry> ReviewFileChanges(string title, string summary, WorkspaceData owner, string scope,
            List<FileChange> changes, bool preview = true)
        {
            RequireDocuments();
            if (state.Space != owner) throw new InvalidOperationException("The account changed during this action.");
            if (changes.Count == 0) return null;
            if (preview)
            {
                var paths = string.Join("\n\n", changes.Select(change => change.Kind == FileChangeKind.Edit
                    ? "Edit in place\n" + change.Target
                    : (change.Source == null ? "Create\n" : change.Source + "\n→ ") + change.Target));
                if (!CaiDialog.Confirm(this, title, summary + "\n\n" + paths, "Apply changes", "Checkmark")) return null;
                RequireDocuments();
                if (state.Space != owner) return null;
            }
            var journal = Activity;
            return await Task.Run(() => journal.Apply(title, scope, changes));
        }

        List<string> PickActionFiles(string title, string filter = "All files|*.*")
        {
            var picker = new Microsoft.Win32.OpenFileDialog { Title = title, Multiselect = true, Filter = filter, CheckFileExists = true };
            return picker.ShowDialog(this) == true ? picker.FileNames.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
                : new List<string>();
        }

        bool TryOpenBatchAction(string text)
        {
            var input = text.Trim().ToLowerInvariant();
            string action = input == "bulk rename" || input == "rename files" || input == "rename selected files" ? "Rename files"
                : input == "bulk move" || input == "move files" || input == "move selected files" ? "Move files"
                : input == "bulk edit" || input == "replace text in files" ? "Replace text" : null;
            if (action == null) return false;
            RequireDocuments();
            Page("File actions");
            RenderBatchForm(action);
            return true;
        }

        void RenderFileUndo(string id, Panel container)
        {
            if (!state.AllowDocuments || !Guid.TryParse(id, out _)) return;
            var owner = state.Space;
            var journal = Activity;
            FrameworkElement undo = null;
            undo = WorkspaceAction("History", "Undo file changes", async () =>
            {
                if (fileActionRunning || busy || state.Space != owner || !state.AllowDocuments) return;
                fileActionRunning = true;
                try
                {
                    var entry = await Task.Run(() => journal.List().FirstOrDefault(item => item.Id == id));
                    if (entry == null || !FileActivity.CanUndo(entry)) { container.Children.Remove(undo); return; }
                    if (state.Space != owner || !CaiDialog.Confirm(this, "Undo file action", "Reverse “" + entry.Title + "”?", "Undo", "History")) return;
                    await Task.Run(() => journal.Undo(entry));
                    container.Children.Remove(undo);
                }
                catch (Exception error) { CaiDialog.Notify(this, "Undo file action", error.GetBaseException().Message, error: true); }
                finally { fileActionRunning = false; }
            });
            container.Children.Add(undo);
        }

        void RenderBatchForm(string action)
        {
            bool rename = action == "Rename files", move = action == "Move files";
            var files = attached.Where(File.Exists).ToList();
            var owner = state.Space;
            var scope = CurrentSubject?.Id ?? "";
            var form = new StackPanel();
            form.Children.Add(WorkspaceSectionTitle(action));
            var selection = new TextBlock { Foreground = Brush("TextSecondary"), TextWrapping = TextWrapping.Wrap };
            void UpdateSelection() => selection.Text = files.Count == 0 ? "Choose the files to change."
                : string.Join("\n", files.Select(Path.GetFileName));
            UpdateSelection();
            var fileChoices = WorkspaceAction("Folder", "Choose files", () =>
            {
                var filter = rename || move ? "All files|*.*" : "Text and Word documents|" +
                    string.Join(";", BatchTextExtensions.Concat(WordDocs).Select(ext => "*" + ext));
                var chosen = PickActionFiles(action, filter);
                if (chosen.Count == 0) return;
                files = chosen;
                UpdateSelection();
            });
            form.Children.Add(fileChoices);
            form.Children.Add(selection);
            var first = Field(rename ? "Name pattern" : move ? "Destination folder" : "Text to find",
                rename ? "{name}-{n}" : "");
            first.MaxLength = 512;
            form.Children.Add(first);
            if (rename) form.Children.Add(new TextBlock { Text = "Use {name} for the original name and {n} for the item number. Extensions are kept.",
                Foreground = Brush("TextSecondary"), TextWrapping = TextWrapping.Wrap });
            if (move) form.Children.Add(WorkspaceAction("Folder", "Choose destination folder", () =>
            {
                using (var picker = new Forms.FolderBrowserDialog { Description = "Choose the destination folder" })
                    if (picker.ShowDialog() == Forms.DialogResult.OK) first.Text = picker.SelectedPath;
            }));
            var replacement = Field("Replacement text");
            replacement.MaxLength = 2048;
            if (!rename && !move) form.Children.Add(replacement);
            var status = new TextBlock { Foreground = Brush("TextAccent"), TextWrapping = TextWrapping.Wrap };
            form.Children.Add(WorkspaceAction("Checkmark", "Preview changes", async () =>
            {
                if (fileActionRunning || busy) return;
                fileActionRunning = true;
                try
                {
                    RequireDocuments();
                    if (files.Count == 0) throw new ArgumentException("Choose at least one file.");
                    var inputs = files.ToArray();
                    var value = first.Text;
                    var replace = replacement.Text;
                    using (var scratch = MakeActionScratch())
                    {
                        status.Text = "Preparing the preview…";
                        var changes = await BuildBatch(action, inputs, value, replace, scratch.Path);
                        if (page != "File actions" || state.Space != owner) return;
                        if (changes.Count == 0) { status.Text = "No files would change."; return; }
                        var description = !rename && !move ? "Replace “" + value + "” with “" + replace + "” in these files."
                            : move ? "Move each file to the destination shown." : "Rename each file as shown.";
                        var entry = await ReviewFileChanges(action, description, owner, scope, changes);
                        status.Text = entry == null ? "" : $"Updated {changes.Count} files.";
                        if (entry != null) RenderFileUndo(entry.Id, form);
                    }
                }
                catch (Exception error) { status.Text = error.GetBaseException().Message; }
                finally { fileActionRunning = false; }
            }));
            form.Children.Add(status);
            var card = WorkspaceCard(form);
            card.Margin = new Thickness(0, 0, 0, 12);
            SettingsFields.Children.Add(card);
        }

        async Task ReviewEditedCopies(List<string> paths, string action, string find = null, string replacement = null)
        {
            if (fileActionRunning) { Note("CAI", "Finish the current file action first."); return; }
            var owner = state.Space;
            var scope = chatSubjectId;
            bool rotate = action == "rotate_pdf";
            string label = rotate ? "Rotate PDFs" : "Replace text in Word";
            fileActionRunning = true;
            try
            {
                using (var scratch = MakeActionScratch())
                {
                    var changes = new List<FileChange>();
                    var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < paths.Count; i++)
                    {
                        var source = paths[i];
                        var before = await Task.Run(() => FileActivity.Fingerprint(source));
                        var input = Path.Combine(scratch.Path, i + Path.GetExtension(source));
                        await Task.Run(() => File.Copy(source, input));
                        var result = await DocumentTask(action, new List<string> { input }, find, replacement);
                        var output = (string)(result["paths"] as Newtonsoft.Json.Linq.JArray)?.FirstOrDefault();
                        if (output == null) continue;
                        var modified = Path.GetFileNameWithoutExtension(source) + (rotate ? " - rotated" : " - edited") + Path.GetExtension(source);
                        var target = FileActivity.Available(Path.Combine(Path.GetDirectoryName(source), modified), reserved);
                        changes.Add(new FileChange { Kind = FileChangeKind.Create, Source = source, Target = target, Before = before, Prepared = output });
                    }
                    if (changes.Count == 0) { Note("CAI", "No matching text was found in the selected documents."); return; }
                    var summary = rotate ? "Create copies with every page rotated 90 degrees clockwise."
                        : "Create copies with “" + find + "” replaced by “" + replacement + "”.";
                    var entry = await ReviewFileChanges(label, summary, owner, scope, changes);
                    if (entry == null) { Note("CAI", "File action cancelled."); return; }
                    ShowDocumentOutput(new Newtonsoft.Json.Linq.JObject
                    {
                        ["text"] = "Saved " + changes.Count + " edited " + (changes.Count == 1 ? "copy." : "copies."),
                        ["undo"] = entry.Id,
                        ["paths"] = new Newtonsoft.Json.Linq.JArray(changes.Select(change => change.Target))
                    }, paths);
                }
            }
            finally { fileActionRunning = false; }
        }

        async Task<List<FileChange>> BuildBatch(string action, string[] files, string value, string replacement, string scratch)
        {
            var changes = new List<FileChange>();
            bool rename = action == "Rename files", move = action == "Move files";
            if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("Fill in the action details.");
            var folder = move ? Device.Resolve(value) : null;
            if (move && !Directory.Exists(folder)) throw new DirectoryNotFoundException("Choose an existing destination folder.");
            for (int i = 0; i < files.Length; i++)
            {
                string source = files[i], target = source;
                if (rename) target = Path.Combine(Path.GetDirectoryName(source), FileLeaf(Regex.Replace(value, @"\{(name|n)\}", match =>
                    match.Groups[1].Value == "name" ? Path.GetFileNameWithoutExtension(source) : (i + 1).ToString()) + Path.GetExtension(source)));
                if (move) target = Path.Combine(folder, Path.GetFileName(source));
                if (rename || move)
                {
                    if (!source.Equals(target, StringComparison.OrdinalIgnoreCase))
                        changes.Add(new FileChange { Kind = FileChangeKind.Move, Source = source, Target = target,
                            Before = await Task.Run(() => FileActivity.Fingerprint(source)) });
                    continue;
                }
                var before = await Task.Run(() => FileActivity.Fingerprint(source));
                var staged = Path.Combine(scratch, i + Path.GetExtension(source));
                if (HasExtension(source, WordDocs))
                {
                    await Task.Run(() => File.Copy(source, staged));
                    var result = await DocumentTask("replace_word", new List<string> { staged }, value, replacement);
                    staged = (string)(result["paths"] as Newtonsoft.Json.Linq.JArray)?.FirstOrDefault();
                }
                else if (HasExtension(source, BatchTextExtensions))
                {
                    staged = await Task.Run(() =>
                    {
                        using (var reader = new StreamReader(source, new UTF8Encoding(false, true), true))
                        {
                            var content = reader.ReadToEnd();
                            var changed = content.Replace(value, replacement);
                            if (content == changed) return null;
                            File.WriteAllText(staged, changed, reader.CurrentEncoding);
                            return staged;
                        }
                    });
                }
                else throw new ArgumentException("Replace text supports text files and Word documents: " + source);
                if (staged != null)
                    changes.Add(new FileChange { Kind = FileChangeKind.Edit, Source = source, Target = source, Before = before, Prepared = staged });
            }
            return changes;
        }
    }
}

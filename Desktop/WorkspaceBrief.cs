using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace CaiDesktop
{
    internal sealed class BriefFile
    {
        public string RelativePath;
        public DateTime UpdatedUtc;
        public long Length;
    }

    internal sealed class WorkspaceAgentRun
    {
        public string SubjectId, Name, Status, ReportPath;
        public DateTime CompletedUtc;
        public bool Failed;
    }

    public partial class Desk
    {
        string briefVisitId;
        DateTime briefSinceUtc;
        Dictionary<string, BriefFile> briefBaseline;

        void StartBriefVisit(Subject subject)
        {
            if (subject == null) { briefVisitId = null; return; }
            if (page == "Workspaces" && briefVisitId == subject.Id) return;
            briefVisitId = subject.Id;
            briefSinceUtc = subject.LastVisitUtc;
            briefBaseline = subject.BriefFiles.ToDictionary(file => file.RelativePath, StringComparer.OrdinalIgnoreCase);
            subject.LastVisitUtc = DateTime.UtcNow;
            if (state.AllowDocuments && TryScanBriefFiles(SubjectPath(state, subject), out var files))
                subject.BriefFiles = files;
            state.Save();
        }

        static bool TryScanBriefFiles(string root, out List<BriefFile> files)
        {
            files = new List<BriefFile>();
            var folders = new Queue<string>();
            foreach (var area in new[] { "files", "references", "reports" })
            {
                var folder = Path.Combine(root, area);
                if (Directory.Exists(folder)) folders.Enqueue(folder);
            }
            try
            {
                var instructions = Path.Combine(root, "instructions.md");
                if (File.Exists(instructions))
                {
                    var info = new FileInfo(instructions);
                    files.Add(new BriefFile { RelativePath = info.Name, UpdatedUtc = info.LastWriteTimeUtc, Length = info.Length });
                }
                while (folders.Count > 0)
                {
                    var directory = folders.Dequeue();
                    if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) continue;
                    foreach (var item in new DirectoryInfo(directory).EnumerateFileSystemInfos())
                    {
                        if ((item.Attributes & FileAttributes.Directory) != 0) folders.Enqueue(item.FullName);
                        else
                        {
                            var file = (FileInfo)item;
                            files.Add(new BriefFile { RelativePath = file.FullName.Substring(root.Length + 1),
                                UpdatedUtc = file.LastWriteTimeUtc, Length = file.Length });
                        }
                    }
                }
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        Conversation WorkspaceResume(Subject subject)
        {
            var conversations = state.Space.History.Where(chat => chat.SubjectId == subject.Id);
            return conversations.FirstOrDefault(chat => chat.Id == subject.LastChatId)
                ?? conversations.OrderByDescending(chat => chat.Updated).FirstOrDefault();
        }

        void RememberWorkspaceChat(Conversation chat)
        {
            var owner = FindSubject(state, chat.SubjectId);
            if (owner == null || chat.Id == owner.LastChatId) return;
            owner.LastChatId = chat.Id;
            state.Save();
        }

        Border RenderWorkspaceBrief(Subject subject)
        {
            var root = SubjectPath(state, subject);
            var since = briefSinceUtc;
            var overview = new StackPanel();
            overview.Children.Add(WorkspaceSectionTitle("Workspace brief"));
            var time = since == DateTime.MinValue ? "First visit" : "Since " + since.ToLocalTime().ToString("g");
            overview.Children.Add(new TextBlock { Text = time, Foreground = Brush("TextMuted"), Margin = new Thickness(4, 0, 0, 7) });
            var resume = WorkspaceResume(subject);
            if (resume != null)
                overview.Children.Add(DashboardRow("Continue " + resume.Title, resume.Updated.ToString("g"), "Chat", () => OpenConversation(resume)));
            else overview.Children.Add(new TextBlock { Text = "Start a conversation below to return to it here.", Foreground = Brush("TextSecondary"),
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 4, 0, 6) });

            var changes = new StackPanel();
            var sinceChat = state.Space.History.Where(chat => chat.SubjectId == subject.Id && chat.Updated.ToUniversalTime() > since &&
                (resume == null || chat.Id != resume.Id)).OrderByDescending(chat => chat.Updated).ToArray();
            foreach (var chat in sinceChat)
                changes.Children.Add(DashboardRow(chat.Title, "Conversation updated · " + chat.Updated.ToString("g"), "Chat", () => OpenConversation(chat)));

            if (state.AllowDocuments && TryScanBriefFiles(root, out var files))
            {
                var baseline = briefBaseline ?? new Dictionary<string, BriefFile>(StringComparer.OrdinalIgnoreCase);
                var current = files.ToDictionary(file => file.RelativePath, StringComparer.OrdinalIgnoreCase);
                foreach (var file in files.Where(file => file.UpdatedUtc > since || !baseline.TryGetValue(file.RelativePath, out var previous) ||
                    previous.Length != file.Length || previous.UpdatedUtc != file.UpdatedUtc).OrderByDescending(file => file.UpdatedUtc))
                {
                    var path = Path.Combine(root, file.RelativePath);
                    var status = baseline.ContainsKey(file.RelativePath) ? "Modified" : "Added";
                    changes.Children.Add(DashboardRow(Path.GetFileName(path), status + " · " + file.RelativePath, "Document", () => OpenBriefFile(path)));
                }
                foreach (var removed in baseline.Keys.Where(path => !current.ContainsKey(path)).OrderBy(path => path))
                    changes.Children.Add(new TextBlock { Text = "Removed · " + removed, Foreground = Brush("TextSecondary"), TextWrapping = TextWrapping.Wrap });
            }
            if (changes.Children.Count == 0)
                changes.Children.Add(new TextBlock { Text = "No new file or chat activity.", Foreground = Brush("TextSecondary"),
                    Margin = new Thickness(4, 4, 0, 5) });
            var changeList = new Expander { Header = "Changes", IsExpanded = true, Content = changes, Foreground = Brush("TextPrimary"),
                Margin = new Thickness(0, 7, 0, 4) };
            overview.Children.Add(changeList);

            var completion = new StackPanel();
            foreach (var run in state.Space.AgentRuns.Where(job => job.SubjectId == subject.Id && job.CompletedUtc > since)
                .OrderByDescending(job => job.CompletedUtc))
            {
                var hasReport = state.AllowDocuments && !string.IsNullOrEmpty(run.ReportPath) && File.Exists(run.ReportPath);
                Action open = AgentPage;
                if (hasReport) open = () => OpenBriefFile(run.ReportPath);
                completion.Children.Add(DashboardRow(run.Name, (run.Failed ? "Failed · " : "") + run.Status + " · " +
                    run.CompletedUtc.ToLocalTime().ToString("g"), "Agents", open));
            }
            if (completion.Children.Count == 0) completion.Children.Add(new TextBlock { Text = "No agent runs since your last visit.",
                Foreground = Brush("TextSecondary"), Margin = new Thickness(4, 4, 0, 4) });
            overview.Children.Add(new Expander { Header = "Agent activity", IsExpanded = true, Content = completion, Foreground = Brush("TextPrimary"),
                Margin = new Thickness(0, 6, 0, 0) });
            var card = WorkspaceCard(overview);
            card.Margin = new Thickness(0, 0, 0, 14);
            return card;
        }

        void OpenBriefFile(string path)
        {
            try
            {
                RequireDocuments();
                if (!File.Exists(path)) throw new FileNotFoundException("The file is no longer in this workspace.");
                Device.Launch(path);
            }
            catch (Exception error) { CaiDialog.Notify(this, "Open workspace file", error.GetBaseException().Message, error: true); }
        }
    }
}

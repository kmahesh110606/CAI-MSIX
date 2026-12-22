using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Newtonsoft.Json;

namespace CaiDesktop
{
    internal enum FileChangeKind { Move, Edit, Create }

    internal sealed class FileChange
    {
        public FileChangeKind Kind;
        public string Source, Target, Before, After;
        internal string Prepared;
    }

    internal sealed class FileActivityEntry
    {
        public string Id = Guid.NewGuid().ToString("N"), Title, SubjectId, Phase, Error;
        public DateTime AtUtc = DateTime.UtcNow;
        public List<FileChange> Changes = new List<FileChange>();
    }

    internal sealed class FileActivity
    {
        static readonly object Gate = new object();
        static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
        readonly string root;

        internal FileActivity(string root) => this.root = Path.GetFullPath(root);

        string Folder(FileActivityEntry entry) => Path.Combine(root, Guid.Parse(entry.Id).ToString("N"));
        string Manifest(FileActivityEntry entry) => Path.Combine(Folder(entry), "activity.json");
        static string Backup(string folder, int index) => Path.Combine(folder, index + ".before");
        static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

        internal static string Fingerprint(string path)
        {
            var attributes = File.GetAttributes(path);
            // Cloud placeholders stay dehydrated when preparing an action.
            if ((attributes & (FileAttributes.Directory | FileAttributes.Offline | (FileAttributes)0x440000)) != 0)
                throw new IOException("Choose a locally available file: " + path);
            using (var input = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var sha = SHA256.Create())
                return Convert.ToBase64String(sha.ComputeHash(input));
        }

        static bool Matches(string path, string hash) => hash != null && File.Exists(path) && Fingerprint(path) == hash;

        internal FileActivityEntry[] List()
        {
            lock (Gate)
            {
                if (!Directory.Exists(root)) return Array.Empty<FileActivityEntry>();
                return Directory.EnumerateDirectories(root).Select(path => Path.Combine(path, "activity.json"))
                    .Where(File.Exists).Select(path => JsonConvert.DeserializeObject<FileActivityEntry>(File.ReadAllText(path)))
                    .Where(entry => entry != null).OrderByDescending(entry => entry.AtUtc).ToArray();
            }
        }

        void Save(FileActivityEntry entry) => Desk.AtomicText(Manifest(entry), JsonConvert.SerializeObject(entry));

        void CheckTarget(string path)
        {
            var full = Path.GetFullPath(path);
            if (full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || Paths.Equals(full, root))
                throw new IOException("CAI’s activity storage cannot be changed by a file action.");
            var directory = Path.GetDirectoryName(full);
            if (directory == null || !Directory.Exists(directory))
                throw new DirectoryNotFoundException("The folder is unavailable: " + directory);
        }

        internal static string Available(string path, ISet<string> reserved = null)
        {
            var folder = Path.GetDirectoryName(path);
            var stem = Path.GetFileNameWithoutExtension(path);
            var extension = Path.GetExtension(path);
            for (int n = 1; n <= 10000; n++)
            {
                var candidate = n == 1 ? path : Path.Combine(folder, stem + " (" + n + ")" + extension);
                if (!Exists(candidate) && (reserved == null || reserved.Add(candidate))) return candidate;
            }
            throw new IOException("No available output name for " + path);
        }

        void CheckPlan(List<FileChange> changes)
        {
            var sources = new HashSet<string>(Paths);
            var targets = new HashSet<string>(Paths);
            foreach (var change in changes)
            {
                CheckTarget(change.Target);
                if (!targets.Add(change.Target)) throw new IOException("Duplicate output: " + change.Target);
                if (change.Source != null)
                {
                    CheckTarget(change.Source);
                    if (!Matches(change.Source, change.Before)) throw new IOException("The source changed after review: " + change.Source);
                    if (change.Kind != FileChangeKind.Create && !sources.Add(change.Source))
                        throw new IOException("Duplicate input: " + change.Source);
                }
                if (change.Kind == FileChangeKind.Edit)
                {
                    if (!Paths.Equals(change.Source, change.Target)) throw new IOException("The edit target differs from its input.");
                }
                else if (Exists(change.Target)) throw new IOException("A file or folder already exists: " + change.Target);
                if (change.Kind == FileChangeKind.Move) change.After = change.Before;
                else
                {
                    if (!File.Exists(change.Prepared)) throw new IOException("The prepared file is unavailable.");
                    change.After = Fingerprint(change.Prepared);
                }
            }
        }

        internal FileActivityEntry Apply(string title, string subjectId, List<FileChange> changes)
        {
            if (changes.Count == 0) throw new ArgumentException("There are no changes to apply.");
            lock (Gate)
            {
                CheckPlan(changes);
                var entry = new FileActivityEntry { Title = title, SubjectId = subjectId, Phase = "Applying", Changes = changes };
                var folder = Folder(entry);
                Directory.CreateDirectory(folder);
                for (int i = 0; i < changes.Count; i++)
                {
                    var change = changes[i];
                    if (change.Kind != FileChangeKind.Edit) continue;
                    File.Copy(change.Source, Backup(folder, i));
                    if (!Matches(Backup(folder, i), change.Before))
                        throw new IOException("The file changed while preparing its backup: " + change.Source);
                }
                Save(entry);
                int completed = 0;
                try
                {
                    foreach (var change in changes)
                    {
                        if (change.Source != null && !Matches(change.Source, change.Before))
                            throw new IOException("The source changed after review: " + change.Source);
                        if (change.Kind == FileChangeKind.Move) File.Move(change.Source, change.Target);
                        else Publish(change.Prepared, change.Target, change.Kind == FileChangeKind.Edit ? change.Before : null);
                        completed++;
                    }
                    entry.Phase = "Applied";
                    Save(entry);
                    return entry;
                }
                catch (Exception error)
                {
                    entry.Error = error.GetBaseException().Message;
                    try { Revert(entry, completed); entry.Phase = "Rolled back"; }
                    catch (Exception rollback)
                    {
                        entry.Phase = "Undo incomplete";
                        entry.Error += " " + rollback.GetBaseException().Message;
                    }
                    Save(entry);
                    throw new IOException(entry.Error, error);
                }
            }
        }

        static void Publish(string prepared, string destination, string replaceHash)
        {
            var temporary = Path.Combine(Path.GetDirectoryName(destination), ".cai-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.Copy(prepared, temporary);
                if (replaceHash == null) File.Move(temporary, destination);
                else
                {
                    if (!Matches(destination, replaceHash)) throw new IOException("The file was changed: " + destination);
                    File.Replace(temporary, destination, null);
                }
            }
            finally { File.Delete(temporary); }
        }

        internal static bool CanUndo(FileActivityEntry entry) =>
            entry.Phase == "Applied" || entry.Phase == "Applying" || entry.Phase == "Undoing" || entry.Phase == "Undo incomplete";

        internal void Undo(FileActivityEntry original)
        {
            lock (Gate)
            {
                var entry = JsonConvert.DeserializeObject<FileActivityEntry>(File.ReadAllText(Manifest(original)));
                if (entry == null || !CanUndo(entry)) return;
                PreflightUndo(entry);
                entry.Phase = "Undoing";
                Save(entry);
                try { Revert(entry); entry.Phase = "Undone"; entry.Error = null; Save(entry); }
                catch (Exception error)
                {
                    entry.Phase = "Undo incomplete"; entry.Error = error.GetBaseException().Message; Save(entry);
                    throw;
                }
            }
        }

        bool NeedsUndo(FileChange change)
        {
            if (change.Kind == FileChangeKind.Move)
            {
                if (!Exists(change.Target) && Matches(change.Source, change.Before)) return false;
                if (!Exists(change.Source) && Matches(change.Target, change.After)) return true;
            }
            else if (change.Kind == FileChangeKind.Create)
            {
                if (!Exists(change.Target)) return false;
                if (Matches(change.Target, change.After)) return true;
            }
            else
            {
                if (Matches(change.Target, change.Before)) return false;
                if (Matches(change.Target, change.After)) return true;
            }
            throw new IOException("A file changed or a destination is occupied. Review it before undoing: " + change.Target);
        }

        void PreflightUndo(FileActivityEntry entry)
        {
            for (int i = 0; i < entry.Changes.Count; i++)
            {
                var change = entry.Changes[i];
                if (!NeedsUndo(change)) continue;
                if (change.Kind == FileChangeKind.Move) CheckTarget(change.Source);
                if (change.Kind == FileChangeKind.Edit && !Matches(Backup(Folder(entry), i), change.Before))
                    throw new IOException("The backup is unavailable for " + change.Target);
            }
        }

        void Revert(FileActivityEntry entry, int? applied = null)
        {
            var failures = new List<string>();
            for (int i = (applied ?? entry.Changes.Count) - 1; i >= 0; i--)
            {
                var change = entry.Changes[i];
                try
                {
                    if (!NeedsUndo(change)) continue;
                    switch (change.Kind)
                    {
                        case FileChangeKind.Move: File.Move(change.Target, change.Source); break;
                        case FileChangeKind.Edit: Publish(Backup(Folder(entry), i), change.Target, change.After); break;
                        case FileChangeKind.Create: File.Delete(change.Target); break;
                    }
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                { failures.Add(error.Message); }
            }
            if (failures.Count > 0) throw new IOException(string.Join(" ", failures));
        }
    }
}

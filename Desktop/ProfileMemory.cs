using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CaiDesktop
{
    internal static class ProfileMemory
    {
        internal const int EditorLimit = 12000;
        static readonly Regex DeclaredPreference = new Regex(
            @"^(?:i (?:prefer|like|enjoy|usually|am learning|am studying)|(?:my favorite|call me|please call me))\s+\S[^?\r\n]*$",
            RegexOptions.IgnoreCase);
        static readonly Regex PrivateMaterial = new Regex(
            @"(?:[A-Z]:\\|\\\\|https?://|\b(?:password|passphrase|access token|api key|one[- ]time code|otp|credit card|social security)\b|\b\d{5,}\b|\S+@\S+)",
            RegexOptions.IgnoreCase);

        static string Location(string profile) => Path.Combine(Desk.DataDir, "Profiles", Desk.Hash(profile ?? ""), "About me.md");
        internal static string Location(State state) => Location(state.Email);

        internal static void Migrate(State state)
        {
            bool changed = false;
            foreach (var pair in state.Workspaces)
            {
                if (pair.Value == null || string.IsNullOrWhiteSpace(pair.Value.About)) continue;
                try
                {
                    var path = Location(pair.Key);
                    if (!File.Exists(path)) Write(path, "# About me\n\n" + pair.Value.About.Trim() + "\n");
                    pair.Value.About = null;
                    changed = true;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            if (changed)
            {
                try { state.Save(); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        internal static string Read(State state)
        {
            try
            {
                using (var file = new StreamReader(Location(state), Encoding.UTF8))
                    return file.ReadToEnd();
            }
            catch (FileNotFoundException) { return state.Space.About ?? ""; }
            catch (DirectoryNotFoundException) { return state.Space.About ?? ""; }
        }

        internal static string ForModel(State state)
        {
            try
            {
                var file = Location(state);
                using (var stream = new StreamReader(file, Encoding.UTF8))
                {
                    var buffer = new char[4000];
                    var length = stream.ReadBlock(buffer, 0, buffer.Length);
                    return new string(buffer, 0, length);
                }
            }
            catch (FileNotFoundException) { return state.Space.About ?? ""; }
            catch (DirectoryNotFoundException) { return state.Space.About ?? ""; }
            catch (IOException) { return ""; }
            catch (UnauthorizedAccessException) { return ""; }
        }

        internal static void Save(State state, string text)
        {
            if (text.Length > EditorLimit) throw new ArgumentException("About me is too long to save in CAI.");
            var path = Location(state);
            if (string.IsNullOrWhiteSpace(text)) { if (File.Exists(path)) File.Delete(path); }
            else Write(path, text.TrimEnd() + "\n");
            ClearLegacy(state);
        }

        internal static void Delete(State state)
        {
            var path = Location(state);
            if (File.Exists(path)) File.Delete(path);
            ClearLegacy(state);
        }

        static void ClearLegacy(State state)
        {
            if (state.Space.About == null) return;
            state.Space.About = null;
            state.Save();
        }

        internal static bool Remember(State state, string text)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > 500) return false;
            var entry = text.Trim().Replace("\r", "").Replace("\n", " ");
            var previous = Read(state).TrimEnd();
            if (previous.Split('\n').Any(line => line.Trim().TrimStart('-', '*', ' ').Equals(entry, StringComparison.OrdinalIgnoreCase)))
                return true;
            var updated = (previous.Length == 0 ? "# About me" : previous) + "\n\n- " + entry;
            if (updated.Length > EditorLimit) return false;
            Save(state, updated);
            return true;
        }

        internal static void Track(State state, string text)
        {
            text = text.Trim();
            if (!state.Space.TrackAboutMe || text.Length > 200 || text.EndsWith("?", StringComparison.Ordinal) ||
                !DeclaredPreference.IsMatch(text) || PrivateMaterial.IsMatch(text)) return;
            try { Remember(state, text); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        static void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            Desk.AtomicText(path, text);
        }
    }
}

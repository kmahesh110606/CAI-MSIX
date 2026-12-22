using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace CaiDesktop {
    internal static class EditorTargets {
        internal const string DefaultEditor = "Windows default";

        static readonly string LocalPrograms = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");
        static readonly string[] ProgramRoots = new[] {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetEnvironmentVariable("ProgramW6432")
        }.Where(root => !string.IsNullOrWhiteSpace(root)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        static readonly (string Name, string Executable, string Folder)[] Editors = {
            ("VS Code", "Code.exe", "Microsoft VS Code"),
            ("VS Code Insiders", "Code - Insiders.exe", "Microsoft VS Code Insiders"),
            ("VSCodium", "VSCodium.exe", "VSCodium"),
            ("Visual Studio", "devenv.exe", "Microsoft Visual Studio"),
            ("Notepad++", "notepad++.exe", "Notepad++"),
            ("Sublime Text", "sublime_text.exe", "Sublime Text"),
            ("IntelliJ IDEA", "idea64.exe", "IntelliJ"),
            ("PyCharm", "pycharm64.exe", "PyCharm"),
            ("WebStorm", "webstorm64.exe", "WebStorm"),
            ("Rider", "rider64.exe", "Rider"),
            ("CLion", "clion64.exe", "CLion"),
            ("GoLand", "goland64.exe", "GoLand"),
            ("PhpStorm", "phpstorm64.exe", "PhpStorm"),
            ("RubyMine", "rubymine64.exe", "RubyMine"),
            ("RustRover", "rustrover64.exe", "RustRover"),
            ("DataGrip", "datagrip64.exe", "DataGrip"),
            ("DataSpell", "dataspell64.exe", "DataSpell"),
            ("Android Studio", "studio64.exe", "Android Studio"),
            ("Notepad", "notepad.exe", null)
        };

        static readonly HashSet<string> CommandHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "cmd", "powershell", "powershell_ise", "pwsh", "wscript", "cscript", "mshta", "rundll32", "regsvr32",
            "bash", "sh", "wsl", "wt", "windowsterminal", "python", "pythonw", "python3", "py",
            "node", "deno", "bun", "java", "javaw", "ruby", "perl", "php", "dotnet", "msiexec"
        };

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        static extern int AssocQueryString(uint flags, uint type, string association, string verb,
            StringBuilder result, ref uint capacity);

        internal static string[] AvailableEditors() => new[] { DefaultEditor }
            .Concat(Editors.Where(entry => FindEditor(entry) != null).Select(entry => entry.Name)).ToArray();

        // An executable path here must come from the user's editor picker.
        internal static void Open(string path, string editor) {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Select a generated file first.", nameof(path));
            string file = Path.GetFullPath(path);
            if (!File.Exists(file)) throw new FileNotFoundException("The file to edit is missing.", file);

            string executable;
            if (string.IsNullOrWhiteSpace(editor) || editor.Equals(DefaultEditor, StringComparison.OrdinalIgnoreCase)) {
                executable = AssociatedEditor(file) ?? FindEditor(Editors[Editors.Length - 1]);
            } else if (IsAbsolutePath(editor)) {
                executable = ExistingExe(editor);
            } else {
                var entry = Editors.FirstOrDefault(candidate => candidate.Name.Equals(editor, StringComparison.OrdinalIgnoreCase));
                executable = entry.Name == null ? null : FindEditor(entry);
            }
            if (executable == null) throw new FileNotFoundException("The selected editor executable could not be found.");

            string executableName = Path.GetFileName(executable);
            if (CommandHosts.Contains(Path.GetFileNameWithoutExtension(executable)))
                throw new InvalidOperationException("Choose a text or code editor for this file.");

            string arguments = executableName.Equals("devenv.exe", StringComparison.OrdinalIgnoreCase) ? "/Edit " :
                executableName.Equals("Code.exe", StringComparison.OrdinalIgnoreCase) ||
                executableName.Equals("Code - Insiders.exe", StringComparison.OrdinalIgnoreCase) ? "--reuse-window " : "";
            Process.Start(new ProcessStartInfo(executable, arguments + "\"" + file + "\"") {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(executable)
            })?.Dispose();
        }

        static string FindEditor((string Name, string Executable, string Folder) entry) {
            string registered = AppPath(entry.Executable);
            if (registered != null) return registered;
            if (entry.Name == "Notepad")
                return ExistingExe(Path.Combine(Environment.SystemDirectory, entry.Executable));

            if (entry.Name == "Visual Studio") {
                var visualStudio = ProgramRoots.Select(root => Path.Combine(root, entry.Folder))
                    .SelectMany(ChildDirectories).SelectMany(ChildDirectories)
                    .Select(directory => Path.Combine(directory, @"Common7\IDE", entry.Executable));
                var found = visualStudio.Select(ExistingExe).FirstOrDefault(candidate => candidate != null);
                if (found != null) return found;
            }
            foreach (var root in new[] { LocalPrograms }.Concat(ProgramRoots)) {
                string direct = ExistingExe(Path.Combine(root, entry.Folder, entry.Executable))
                    ?? ExistingExe(Path.Combine(root, entry.Folder, "bin", entry.Executable));
                if (direct != null) return direct;
                foreach (var folder in ChildDirectories(root).Concat(ChildDirectories(Path.Combine(root, "JetBrains")))) {
                    if (!Path.GetFileName(folder).StartsWith(entry.Folder, StringComparison.OrdinalIgnoreCase)) continue;
                    string nested = ExistingExe(Path.Combine(folder, "bin", entry.Executable))
                        ?? ExistingExe(Path.Combine(folder, entry.Executable));
                    if (nested != null) return nested;
                }
            }

            return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
                .Select(folder => folder.Trim().Trim('"')).Where(IsAbsolutePath)
                .Select(folder => ExistingExe(Path.Combine(folder, entry.Executable))).FirstOrDefault(file => file != null);
        }

        static IEnumerable<string> ChildDirectories(string path) {
            try { return Directory.Exists(path) ? Directory.GetDirectories(path) : Array.Empty<string>(); }
            catch (IOException) { return Array.Empty<string>(); }
            catch (UnauthorizedAccessException) { return Array.Empty<string>(); }
        }

        static string AppPath(string executable) {
            foreach (var hive in new[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine }) {
                foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 }) {
                    try {
                        using (var root = RegistryKey.OpenBaseKey(hive, view))
                        using (var key = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\" + executable)) {
                            string path = ExistingExe(key?.GetValue(null) as string);
                            if (path != null && Path.GetFileName(path).Equals(executable, StringComparison.OrdinalIgnoreCase))
                                return path;
                        }
                    } catch (UnauthorizedAccessException) { }
                    catch (System.Security.SecurityException) { }
                }
            }
            return null;
        }

        static string AssociatedEditor(string file) {
            string extension = Path.GetExtension(file);
            if (extension.Length == 0) return null;
            foreach (var verb in new[] { "edit", "open" }) {
                uint capacity = 32768;
                var path = new StringBuilder((int)capacity);
                if (AssocQueryString(0, 2, extension, verb, path, ref capacity) != 0) continue;
                string executable = ExistingExe(path.ToString());
                // A shell association can resolve to a script host or browser rather than an editor.
                if (executable != null && Editors.Any(entry => entry.Executable.Equals(Path.GetFileName(executable), StringComparison.OrdinalIgnoreCase)))
                    return executable;
            }
            return null;
        }

        static string ExistingExe(string value) {
            if (string.IsNullOrWhiteSpace(value)) return null;
            string path = Environment.ExpandEnvironmentVariables(value.Trim().Trim('"'));
            if (!IsAbsolutePath(path) || !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
                return null;
            return Path.GetFullPath(path);
        }

        static bool IsAbsolutePath(string value) => !string.IsNullOrEmpty(value) &&
            (value.StartsWith(@"\\", StringComparison.Ordinal) ||
                value.Length >= 3 && char.IsLetter(value[0]) && value[1] == ':' && (value[2] == '\\' || value[2] == '/'));
    }
}

using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Windows.System;

namespace CAI.Services
{
    public static class CommandExecutor
    {
        public static async Task<string?> ExecuteCommandAsync(string commandText)
        {
            try
            {
                var lowerCmd = commandText.ToLowerInvariant().Trim();

                if (lowerCmd.StartsWith("open word") || lowerCmd.StartsWith("launch word"))
                {
                    Process.Start(new ProcessStartInfo("winword") { UseShellExecute = true });
                    return "Opened Microsoft Word.";
                }
                else if (lowerCmd.StartsWith("open excel") || lowerCmd.StartsWith("launch excel"))
                {
                    Process.Start(new ProcessStartInfo("excel") { UseShellExecute = true });
                    return "Opened Microsoft Excel.";
                }
                else if (lowerCmd.StartsWith("open notepad"))
                {
                    Process.Start(new ProcessStartInfo("notepad") { UseShellExecute = true });
                    return "Opened Notepad.";
                }
                else if (lowerCmd.StartsWith("search for "))
                {
                    var query = commandText.Substring("search for ".Length).Trim();
                    var uri = new Uri($"search-ms:query={Uri.EscapeDataString(query)}");
                    await Launcher.LaunchUriAsync(uri);
                    return $"Searching for '{query}' in Windows Explorer.";
                }
                else if (lowerCmd.StartsWith("open browser") || lowerCmd.StartsWith("search web for "))
                {
                    var query = commandText.Replace("search web for ", "").Replace("open browser", "").Trim();
                    var url = string.IsNullOrEmpty(query) ? "https://www.google.com" : $"https://www.google.com/search?q={Uri.EscapeDataString(query)}";
                    Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                    return "Opened Web Browser.";
                }

                return null; // Not a local command
            }
            catch (Exception ex)
            {
                return $"Failed to execute local command: {ex.Message}";
            }
        }
    }
}

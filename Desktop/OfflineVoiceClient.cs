using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Threading;
using Newtonsoft.Json.Linq;

namespace CaiDesktop
{
    internal sealed class OfflineVoiceClient : IDisposable
    {
        readonly Process process;
        readonly string scratch;
        volatile bool disposed;

        public OfflineVoiceClient(Dispatcher dispatcher, Action<string, string, int> report,string language="Auto",bool accurate=false)
        {
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "VoiceWorker", "CAI.VoiceWorker.exe");
            if (!File.Exists(path)) throw new FileNotFoundException("The offline speech component is missing.", path);
            scratch = Path.Combine(Path.GetTempPath(), "CAI Voice", Guid.NewGuid().ToString("N"));
            process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = path,
                    Arguments = "--session-dir \"" + scratch + "\" --quality " + (accurate ? "accurate" : "standard") +
                        (System.Text.RegularExpressions.Regex.IsMatch(language??"", "^[a-z]{2}$") ? " --language " + language : ""),
                    WorkingDirectory = Path.GetDirectoryName(path),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8
                }
            };
            // The final stdout notification follows the worker's error event.
            process.OutputDataReceived += (sender, e) =>
            {
                if (disposed) return;
                if (e.Data == null)
                {
                    dispatcher.BeginInvoke(new Action(() => { if (!disposed) report("closed", null, 0); }));
                    return;
                }
                if (!e.Data.StartsWith("{", StringComparison.Ordinal)) return;
                try
                {
                    var item = JObject.Parse(e.Data);
                    var kind = (string)item["kind"];
                    var message = (string)item["text"];
                    var level = (int?)item["level"] ?? 0;
                    dispatcher.BeginInvoke(new Action(() => { if (!disposed) report(kind, message, level); }));
                }
                catch (Newtonsoft.Json.JsonException) {}
            };
            try
            {
                process.Start();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public bool Listen()
        {
            if (disposed) return false;
            try
            {
                process.StandardInput.WriteLine("listen");
                process.StandardInput.Flush();
                return true;
            }
            catch (IOException) { return false; }
            catch (InvalidOperationException) { return false; }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try
            {
                if (!process.HasExited)
                {
                    process.Kill();
                    process.WaitForExit(350);
                }
            }
            catch (InvalidOperationException) {}
            catch (System.ComponentModel.Win32Exception) {}
            finally { process.Dispose(); }
            try
            {
                File.Delete(Path.Combine(scratch, "utterance.wav"));
                if (Directory.Exists(scratch)) Directory.Delete(scratch);
            }
            catch (IOException) {}
            catch (UnauthorizedAccessException) {}
        }
    }
}

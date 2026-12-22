using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace CaiDesktop
{
    internal static class LocalRuntime
    {
        const string Release = "v0.24.0";
        const long WindowsX64Start = 2010853671, WindowsX64End = 2043942242;
        internal const string DefaultModel = "gemma3:1b";
        internal const string Native = "http://127.0.0.1:11434/api/";
        internal const string Docker = "http://127.0.0.1:11435/api/";
        internal static readonly HttpClient Client = new HttpClient(new HttpClientHandler
            { UseProxy = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(4) };
        static readonly SemaphoreSlim Gate = new SemaphoreSlim(1);
        static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CAI Desktop", "Runtime");
        static readonly string Architecture = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture ==
            System.Runtime.InteropServices.Architecture.Arm64 ? "arm64" : "amd64";
        static string InstalledRuntime => Path.Combine(Root, Release + "-" + Architecture);
        internal static string ModelRoot => Environment.GetEnvironmentVariable("CAI_MODEL_DIR")
            ?? Environment.GetEnvironmentVariable("OLLAMA_MODELS")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ollama", "models");
        static string managed;
        static Process worker;
        static volatile bool stopped;
        static Dictionary<string, string> endpoints = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        static HashSet<string> onDisk = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal static string DownloadEndpoint { get; private set; }
        internal static string EndpointFor(string model) => endpoints.TryGetValue(model, out var endpoint) ? endpoint : null;

        static string Executable() => new[] {
            Path.Combine(InstalledRuntime, "ollama.exe"),
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Runtime", "ollama.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Ollama", "ollama.exe")
        }.FirstOrDefault(File.Exists);

        static IEnumerable<string> LocalModels()
        {
            var root = Path.Combine(ModelRoot, "manifests");
            if (!Directory.Exists(root)) yield break;
            foreach (var path in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                var segments = path.Substring(root.Length + 1).Split(Path.DirectorySeparatorChar);
                if (segments.Length < 3) continue;
                var parts = segments.Take(segments.Length - 1).ToList();
                if (parts[0].Equals("registry.ollama.ai", StringComparison.OrdinalIgnoreCase))
                {
                    parts.RemoveAt(0);
                    if (parts[0].Equals("library", StringComparison.OrdinalIgnoreCase)) parts.RemoveAt(0);
                }
                if (parts.Count > 0) yield return string.Join("/", parts) + ":" + segments.Last();
            }
        }

        static async Task<JArray> Tags(string endpoint, CancellationToken cancellation)
        {
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(2));
                try { return (await Network.SendJson(Client, endpoint + "tags", null, cancellation: timeout.Token))["models"] as JArray; }
                catch (Exception error) when (!cancellation.IsCancellationRequested && (error is HttpRequestException ||
                    error is OperationCanceledException || error is InvalidOperationException || error is Newtonsoft.Json.JsonException)) { return null; }
            }
        }

        static async Task RefreshLocked(bool start, CancellationToken cancellation)
        {
            try { onDisk = await Task.Run(() => new HashSet<string>(LocalModels(), StringComparer.OrdinalIgnoreCase), cancellation); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            var native = Tags(Native, cancellation);
            var docker = Tags(Docker, cancellation);
            if (start && (onDisk.Count > 0 || managed != null) && await native == null && Executable() != null)
                try { await StartLocked(cancellation); }
                catch (InvalidOperationException error) { Trace.TraceWarning("CAI local runtime: {0}", error.Message); }
            var candidates = new List<(string endpoint, JArray tags)>();
            if (managed != null) candidates.Add((managed, await Tags(managed, cancellation)));
            candidates.Add((Native, await native));
            candidates.Add((Docker, await docker));

            var updated = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var candidate in candidates.Where(item => item.tags != null))
            foreach (var tag in candidate.tags)
            {
                var name = (string)tag["name"] ?? (string)tag["model"];
                if (!string.IsNullOrWhiteSpace(name) && !updated.ContainsKey(name)) updated.Add(name, candidate.endpoint);
            }
            endpoints = updated;
            DownloadEndpoint = candidates.FirstOrDefault(item => item.endpoint != Docker && item.tags != null).endpoint;
            Network.RuntimeAvailable = candidates.Any(item => item.tags != null);
            Network.Installed = updated.Keys.Concat(onDisk).Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray();
        }

        internal static async Task Refresh(CancellationToken cancellation = default)
        {
            await Gate.WaitAsync(cancellation);
            try { await RefreshLocked(true, cancellation); }
            finally { Gate.Release(); }
        }

        internal static async Task<string> Ensure(string model, Action<string,long,long> progress, CancellationToken cancellation)
        {
            await Gate.WaitAsync(cancellation);
            try
            {
                await RefreshLocked(true, cancellation);
                var existing = model == null ? DownloadEndpoint : EndpointFor(model);
                if (existing != null) return existing;
                if (model != null && !onDisk.Contains(model)) throw new InvalidOperationException("Install " + model + " in Models first.");
                if (Executable() == null)
                {
                    if (progress == null) throw new InvalidOperationException("Open Models and set up the CAI local runtime first.");
                    await Install(progress, cancellation);
                }
                await StartLocked(cancellation);
                await RefreshLocked(false, cancellation);
                return (model == null ? DownloadEndpoint : EndpointFor(model)) ?? throw new InvalidOperationException("CAI could not open the local model runtime.");
            }
            finally { Gate.Release(); }
        }

        static async Task StartLocked(CancellationToken cancellation)
        {
            if (stopped) throw new OperationCanceledException();
            if (worker == null || worker.HasExited)
            {
                worker?.Dispose();
                int port;
                var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                try { port = ((IPEndPoint)listener.LocalEndpoint).Port; }
                finally { listener.Stop(); }
                var executable = Executable();
                var info = new ProcessStartInfo(executable, "serve") { UseShellExecute = false, CreateNoWindow = true,
                    WorkingDirectory = Path.GetDirectoryName(executable), RedirectStandardOutput = true, RedirectStandardError = true };
                info.EnvironmentVariables["OLLAMA_HOST"] = "127.0.0.1:" + port;
                info.EnvironmentVariables["OLLAMA_MODELS"] = Path.GetFullPath(ModelRoot);
                info.EnvironmentVariables["OLLAMA_NO_CLOUD"] = "1";
                info.EnvironmentVariables["OLLAMA_NUM_PARALLEL"] = "1";
                info.EnvironmentVariables["OLLAMA_MAX_LOADED_MODELS"] = "1";
                info.EnvironmentVariables["OLLAMA_ORIGINS"] = "";
                managed = "http://127.0.0.1:" + port + "/api/";
                worker = Process.Start(info);
                worker.BeginOutputReadLine();
                worker.BeginErrorReadLine();
            }
            for (int attempt = 0; attempt < 40; attempt++)
            {
                if (worker.HasExited) break;
                if (await Tags(managed, cancellation) != null) return;
                await Task.Delay(250, cancellation);
            }
            throw new InvalidOperationException("The CAI local runtime could not start. Check the model folder and retry from Models.");
        }

        static async Task Install(Action<string,long,long> progress, CancellationToken cancellation)
        {
            // The x64 release ZIP includes over 1.9 GB of optional NVIDIA libraries.
            // Install its separately verified CPU/Vulkan archive segment for standalone use.
            var hash = Architecture == "arm64" ? "f248475a81a7dcd841a32e1f6c06c83310c893c49c4bdf7da8c10f3eef27231a"
                : "0be1d56d547b544a174ede7ece73f5816ef239fb5f9a402da8e4fb755a9bcfe7";
            var x64 = Architecture == "amd64";
            var archive = Path.Combine(Root, "ollama-" + Release + "-" + Architecture + (x64 ? ".cpu.part" : ".zip.part"));
            var staging = Path.Combine(Root, Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            try
            {
                if (!File.Exists(archive))
                {
                    using (var client = new HttpClient { Timeout = TimeSpan.FromMinutes(10) })
                    using (var request = new HttpRequestMessage(HttpMethod.Get, "https://github.com/ollama/ollama/releases/download/" + Release +
                        "/ollama-windows-" + Architecture + ".zip"))
                    {
                        if (x64) request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(WindowsX64Start, WindowsX64End);
                        using (var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation))
                        {
                            response.EnsureSuccessStatusCode();
                            if (x64 && (response.StatusCode != HttpStatusCode.PartialContent ||
                                response.Content.Headers.ContentRange?.From != WindowsX64Start || response.Content.Headers.ContentRange?.To != WindowsX64End))
                                throw new InvalidDataException("The runtime download mirror did not return the required archive segment.");
                            using (var source = await response.Content.ReadAsStreamAsync())
                            using (var target = File.Create(archive))
                            {
                                var buffer = new byte[262144];
                                var total = response.Content.Headers.ContentLength ?? 0;
                                var clock = Stopwatch.StartNew();
                                int count;
                                while ((count = await source.ReadAsync(buffer, 0, buffer.Length, cancellation)) != 0)
                                {
                                    await target.WriteAsync(buffer, 0, count, cancellation);
                                    if (clock.ElapsedMilliseconds < 180) continue;
                                    progress("Downloading local runtime", target.Position, total);
                                    clock.Restart();
                                }
                            }
                        }
                    }
                }
                progress("Verifying and installing local runtime", 0, 0);
                await Task.Run(() =>
                {
                    using (var sha = SHA256.Create())
                    using (var source = File.OpenRead(archive))
                        if (!BitConverter.ToString(sha.ComputeHash(source)).Replace("-", "").Equals(hash, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("The runtime download failed verification. Retry setup to download a fresh copy.");
                    cancellation.ThrowIfCancellationRequested();
                    if (x64) ExtractWindowsX64(archive, staging, cancellation);
                    else ZipFile.ExtractToDirectory(archive, staging);
                    if (!File.Exists(Path.Combine(staging, "ollama.exe"))) throw new InvalidDataException("The Windows runtime executable is missing.");
                    cancellation.ThrowIfCancellationRequested();
                    if (!Directory.Exists(InstalledRuntime)) Directory.Move(staging, InstalledRuntime);
                }, cancellation);
            }
            finally
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
                File.Delete(archive);
            }
        }

        static void ExtractWindowsX64(string archive, string staging, CancellationToken cancellation)
        {
            var entries = new[] {
                (2010853671L, "lib/ollama/ggml-base.dll"), (2011272370L, "lib/ollama/ggml-cpu-alderlake.dll"),
                (2011716338L, "lib/ollama/ggml-cpu-haswell.dll"), (2012161870L, "lib/ollama/ggml-cpu-icelake.dll"),
                (2012669875L, "lib/ollama/ggml-cpu-sandybridge.dll"), (2013076151L, "lib/ollama/ggml-cpu-skylakex.dll"),
                (2013581812L, "lib/ollama/ggml-cpu-sse42.dll"), (2013929734L, "lib/ollama/ggml-cpu-x64.dll"),
                (2014274537L, "lib/ollama/vulkan/ggml-vulkan.dll"), (2028480231L, "lib/ollama/vulkan/vulkan-1.dll"),
                (2028896346L, "ollama.exe")
            };
            using (var source = File.OpenRead(archive))
            using (var reader = new BinaryReader(source))
            foreach (var entry in entries)
            {
                cancellation.ThrowIfCancellationRequested();
                source.Position = entry.Item1 - WindowsX64Start;
                if (reader.ReadUInt32() != 0x04034b50) throw new InvalidDataException("Invalid runtime archive entry.");
                source.Position += 4;
                if (reader.ReadUInt16() != 8) throw new InvalidDataException("Unsupported runtime compression method.");
                source.Position += 16;
                var nameLength = reader.ReadUInt16();
                var extraLength = reader.ReadUInt16();
                var name = System.Text.Encoding.UTF8.GetString(reader.ReadBytes(nameLength));
                if (name != entry.Item2) throw new InvalidDataException("Unexpected runtime archive entry.");
                source.Position += extraLength;
                var destination = Path.Combine(staging, entry.Item2.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                using (var target = File.Create(destination))
                using (var decompressed = new DeflateStream(source, CompressionMode.Decompress, leaveOpen: true))
                    decompressed.CopyTo(target);
            }
        }

        internal static void Stop()
        {
            stopped = true;
            try { if (worker != null && !worker.HasExited) worker.Kill(); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }
    }
}

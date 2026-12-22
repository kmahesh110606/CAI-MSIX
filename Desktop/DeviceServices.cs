using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows.Threading;
using Newtonsoft.Json.Linq;

namespace CaiDesktop
{
    public partial class Desk
    {
        const string HistoryPath = "/api/chats/device-sync/";
        const string RelayPath = "/api/devices/relay/";
        bool servicesRunning, deviceRegistered, relayInferenceRunning;
        DateTime nextHistorySync, nextRelayPoll;
        WorkspaceData registeredWorkspace;
        string deviceServiceStatus = "Waiting for a connection";

        void InitDeviceServices()
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            timer.Tick += async (sender, args) => await RunDeviceServices();
            Loaded += (sender, args) => { timer.Start(); _ = RunDeviceServices(true); };
            Closed += (sender, args) => timer.Stop();
        }

        async Task RunDeviceServices(bool forceHistory = false)
        {
            if (servicesRunning || closing || !HostedService.HasSession(state)) return;
            var owner = state.Space;
            if (owner != registeredWorkspace)
            {
                registeredWorkspace = owner;
                deviceRegistered = false;
                nextRelayPoll = nextHistorySync = DateTime.MinValue;
            }
            var now = DateTime.UtcNow;
            servicesRunning = true;
            try
            {
                bool relayEnabled = state.RemoteActions || state.RemoteInference;
                if (now >= nextRelayPoll && (relayEnabled || deviceRegistered || !string.IsNullOrEmpty(owner.DeviceId)))
                {
                    nextRelayPoll = now.AddSeconds(relayEnabled ? 5 : 30);
                    try { await PollDevice(owner); }
                    catch (Exception error) when (error is Network.RequestFailed || error is System.Net.Http.HttpRequestException || error is TaskCanceledException)
                    { Trace.TraceWarning("CAI device relay: {0}", error.Message); }
                }
                if (!closing && owner == state.Space && !busy && state.SyncHistory && state.KeepHistory && (forceHistory || now >= nextHistorySync))
                {
                    nextHistorySync = now.AddSeconds(30);
                    await SyncConversations(owner);
                    deviceServiceStatus = "Last synced at " + DateTime.Now.ToShortTimeString();
                }
            }
            catch (Exception error)
            {
                deviceServiceStatus = error is Network.RequestFailed failure && failure.Status == HttpStatusCode.Unauthorized
                    ? "Sign in again to keep syncing" : "Sync paused. CAI will retry when connected.";
                Trace.TraceWarning("CAI device services: {0}", error.GetBaseException().Message);
            }
            finally { servicesRunning = false; }
        }

        bool CurrentAccount(WorkspaceData owner) => !closing && owner == state.Space && HostedService.HasSession(state);
        bool CanSync(WorkspaceData owner) => CurrentAccount(owner) && state.SyncHistory && state.KeepHistory;

        async Task SyncConversations(WorkspaceData owner)
        {
            int requests = 0;
            foreach (var id in owner.DeletedChats.Distinct().ToArray())
            {
                if (!CanSync(owner) || requests++ >= 8) return;
                await HostedService.AccountRequest(state, HistoryPath + id + "/", new { delete = true });
                owner.DeletedChats.RemoveAll(item => item == id);
                state.Save();
            }

            foreach (var conversation in owner.History.Where(item => !item.LocalOnly && item.Messages != null &&
                item.Messages.Count > item.SyncedTurns && Guid.TryParse(item.Id, out _)).ToArray())
            {
                if (!CanSync(owner) || !owner.History.Contains(conversation) || requests++ >= 18) return;
                var id = conversation.Id;
                var messages = conversation.Messages;
                var sent = new List<object>();
                int length = 0;
                foreach (var entry in messages.Skip(conversation.SyncedTurns).Take(40))
                {
                    var content = (string)entry["content"] ?? "";
                    if (content.Length > 64000) content = content.Substring(0, 64000);
                    if (length + content.Length > 180000) break;
                    length += content.Length;
                    sent.Add(new { role = (string)entry["role"], content, model = (string)entry["model"] });
                }
                try
                {
                    var response = await HostedService.AccountRequest(state, HistoryPath + id + "/",
                        new { offset = conversation.SyncedTurns, title = conversation.Title, messages = sent });
                    if (!CanSync(owner)) return;
                    if (owner.History.Contains(conversation) && conversation.Id == id)
                        conversation.SyncedTurns = (int)response["offset"];
                }
                catch (Network.RequestFailed error) when (error.Status == HttpStatusCode.Conflict)
                {
                    if (!CanSync(owner) || !owner.History.Contains(conversation)) return;
                    conversation.Id = Guid.NewGuid().ToString();
                    conversation.SyncedTurns = 0;
                    if (chatId == id) chatId = conversation.Id;
                }
                state.Save();
            }

            string cursor = null;
            bool changed = false;
            do
            {
                if (!CanSync(owner)) return;
                var response = await HostedService.AccountRequest(state, HistoryPath + (cursor == null ? "" : "?cursor=" + cursor));
                foreach (var item in response["sessions"])
                {
                    if (!CanSync(owner)) return;
                    string id = (string)item["id"];
                    if (owner.DeletedChats.Contains(id)) continue;
                    var entry = owner.History.FirstOrDefault(chat => chat.Id == id);
                    if (entry?.LocalOnly == true || entry != null && (entry.Messages?.Count ?? 0) > entry.SyncedTurns) continue;
                    if ((bool)item["is_archived"])
                    {
                        if (entry != null && !(id == chatId && busy)) { RemoveLocalConversations(new[] { entry }, syncDelete: false); changed = true; }
                        continue;
                    }
                    if ((int)item["count"] <= (entry?.SyncedTurns ?? 0) || id == chatId && busy || requests >= 24) continue;
                    int offset = entry?.SyncedTurns ?? 0;
                    var updates = await HostedService.AccountRequest(state, HistoryPath + id + "/?offset=" + offset);
                    requests++;
                    if (!CanSync(owner) || owner.DeletedChats.Contains(id) || id == chatId && busy ||
                        entry != null && (!owner.History.Contains(entry) || entry.Id != id || entry.Messages.Count != offset)) continue;
                    var turnsToAppend = (JArray)updates["messages"];
                    if (turnsToAppend.Count == 0 || (bool)updates["is_archived"]) continue;
                    if (entry == null)
                    {
                        entry = new Conversation { Id = id, Title = (string)item["title"], Messages = new JArray() };
                        owner.History.Add(entry);
                    }
                    foreach (var turn in turnsToAppend)
                    {
                        entry.Messages.Add(turn.DeepClone());
                        if (chatId == id)
                        {
                            string role = (string)turn["role"], content = (string)turn["content"];
                            Note(role == "user" ? "You" : (string)turn["model"] ?? "CAI", content);
                            turns.Add((role, content));
                            if (turns.Count > 24) turns.RemoveAt(0);
                        }
                    }
                    entry.Updated = ((DateTimeOffset)item["updated_at"]).LocalDateTime;
                    entry.SyncedTurns = (int)updates["offset"];
                    changed = true;
                }
                cursor = (string)response["next"];
            } while (cursor != null && requests < 24);
            if (!changed) return;
            owner.History = owner.History.OrderByDescending(item => item.Updated).ToList();
            state.Save();
            RefreshPinnedChats();
        }

        static string NewDeviceSecret()
        {
            var buffer = new byte[32];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(buffer);
            return BitConverter.ToString(buffer).Replace("-", "").ToLowerInvariant();
        }

        async Task PollDevice(WorkspaceData owner)
        {
            if (!state.RemoteActions && !state.RemoteInference && string.IsNullOrEmpty(owner.DeviceId)) return;
            if (string.IsNullOrEmpty(owner.DeviceId) || string.IsNullOrEmpty(owner.DeviceKey))
            {
                owner.DeviceId = Guid.NewGuid().ToString();
                owner.DeviceKey = NewDeviceSecret();
                state.Save();
            }
            if (!deviceRegistered)
            {
                await HostedService.AccountRequest(state, RelayPath + "register/" + owner.DeviceId + "/",
                    new { name = Environment.MachineName, os = "windows", key = owner.DeviceKey });
                if (!CurrentAccount(owner)) return;
                deviceRegistered = true;
            }
            JObject response;
            try
            {
                response = await HostedService.AccountRequest(state, RelayPath + "poll/" + owner.DeviceId + "/",
                    new { enabled = state.RemoteActions && state.AllowControls, editor = state.RemoteEditor,
                          inference = state.RemoteInference && Network.Installed.Any(model => LocalRuntime.EndpointFor(model) != null),
                          busy = busy || relayInferenceRunning }, owner.DeviceKey);
            }
            catch (Network.RequestFailed error) when (error.Status == HttpStatusCode.NotFound)
            { deviceRegistered = false; return; }

            if (!(response["task"] is JObject task) || !CurrentAccount(owner)) return;
            var command = (string)task["command"];
            var expires = (DateTimeOffset)task["expires_at"];
            if (command == "local_reply") { _ = CompleteInference(owner, task, expires); return; }
            bool Allowed() => CurrentAccount(owner) && state.RemoteActions && state.AllowControls && expires > DateTimeOffset.UtcNow;
            string status = "failed", result;
            if (!Allowed()) result = "The request expired or remote actions are off.";
            else if (command == "vscode_status" && state.RemoteEditor)
            {
                var capture = Task.Run(() =>
                {
                    var window = WindowAssistant.List().FirstOrDefault(WindowAssistant.IsEditor);
                    if (window == null) return (false, "This PC has no open VS Code window.");
                    var output = WindowAssistant.Read(window, 4000, editorOutput: true);
                    return string.IsNullOrWhiteSpace(output)
                        ? (true, window.Title + "\nVS Code is open. Windows did not expose text from an output or chat panel.")
                        : (true, window.Title + "\n\n" + output);
                });
                var read = await Task.WhenAny(capture, Task.Delay(3500)) == capture ? await capture : (false, "VS Code did not respond to Windows accessibility.");
                status = read.Item1 && Allowed() && state.RemoteEditor ? "completed" : "failed";
                result = Allowed() && state.RemoteEditor ? read.Item2 : "VS Code sharing was turned off.";
            }
            else if (command == "shutdown")
            {
                status = "completed";
                result = "This PC accepted the request and is asking Windows to shut down.";
            }
            else result = "This command is disabled on the PC.";
            if (!CurrentAccount(owner)) return;
            var receipt = await HostedService.AccountRequest(state, RelayPath + "result/" + (string)task["id"] + "/",
                new { device = owner.DeviceId, status, result }, owner.DeviceKey);
            if (command == "shutdown" && status == "completed" && (string)receipt["status"] == "completed" && Allowed())
            {
                var executable = Path.Combine(Environment.SystemDirectory, "shutdown.exe");
                using (Process.Start(new ProcessStartInfo(executable, "/s /t 0") { UseShellExecute = false, CreateNoWindow = true })) { }
            }
        }

        async Task CompleteInference(WorkspaceData owner, JObject task, DateTimeOffset expires)
        {
            relayInferenceRunning = true;
            try
            {
                string status = "failed", result = "The PC’s local model is unavailable.", actualModel = "";
                var remaining = expires - DateTimeOffset.UtcNow - TimeSpan.FromSeconds(5);
                if (state.RemoteInference && remaining > TimeSpan.Zero && task["turns"] is JArray messages)
                {
                    var history = messages.Select(item => (role: (string)item["role"], text: (string)item["content"])).ToList();
                    var model = Network.Effective(state, history.LastOrDefault().text, localOnly: true);
                    if (LocalRuntime.EndpointFor(model) != null)
                    {
                        using (var timeout = new System.Threading.CancellationTokenSource(remaining))
                        try
                        {
                            result = await Network.Chat(state, history, cancellation: timeout.Token, provider: model, usePersonalization: false);
                            actualModel = model;
                            status = "completed";
                        }
                        catch (Exception error) when (error is System.Net.Http.HttpRequestException || error is IOException ||
                            error is InvalidOperationException || error is TaskCanceledException || error is ObjectDisposedException)
                        { result = "The PC’s model did not finish this request."; }
                    }
                }
                if (!CurrentAccount(owner) || !state.RemoteInference || expires <= DateTimeOffset.UtcNow) return;
                if (result.Length > 6000) result = result.Substring(0, 6000);
                await HostedService.AccountRequest(state, RelayPath + "result/" + (string)task["id"] + "/",
                    new { device = owner.DeviceId, status, result, model = actualModel }, owner.DeviceKey);
            }
            catch (Exception error) { Trace.TraceWarning("CAI model relay: {0}", error.GetBaseException().Message); }
            finally { relayInferenceRunning = false; }
        }
    }
}

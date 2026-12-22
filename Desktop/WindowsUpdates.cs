using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Win32;
using Newtonsoft.Json.Linq;

namespace CaiDesktop
{
    internal static class WindowsUpdates
    {
        const int Successful = 2;
        const int Partial = 3;
        const int Installation = 1;
        const int PendingLimit = 15;
        const int HistoryLimit = 5;
        const string Source = "Windows Update Agent local cache";
        const string ReleaseIndex = "https://learn.microsoft.com/en-us/windows/release-health/windows11-release-information";
        const string FlightIndex = "https://learn.microsoft.com/en-us/windows-insider/flight-hub/";
        static readonly HttpClient Web = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(6),
            MaxResponseContentBufferSize = 2 * 1024 * 1024
        };

        public static Task<JArray> Collect() => Collect(false);

        public static async Task<JArray> Collect(bool allowWeb, string requestedBuild = null)
        {
            var local = Task.Run(ReadReport);
            var build = CurrentBuild();
            JObject buildRow = null;
            if (build != "" || IsBuild(requestedBuild))
            {
                var target = IsBuild(requestedBuild) ? requestedBuild : build;
                buildRow = Row("update", "Windows build " + target, target == build ? "Installed Windows build" : "Requested Windows build", target == build ? "installed" : "reference");
                buildRow["build"] = target;
            }
            if (buildRow != null && allowWeb) await AddBuildNotes(buildRow).ConfigureAwait(false);
            else if (buildRow != null)
                buildRow["notes_status"] = "Online release notes are disabled.";

            var rows = await local.ConfigureAwait(false);
            if (buildRow != null) rows.Insert(1, buildRow);
            if (allowWeb)
            {
                var pendingOsUpdates = rows.OfType<JObject>().Where(row =>
                    ((string)row["status"] == "pending" || (string)row["status"] == "downloaded") &&
                    row["kb"] != null && Regex.IsMatch((string)row["name"], @"\bWindows\s+1[01]\b", RegexOptions.IgnoreCase)
                ).Take(3);
                await Task.WhenAll(pendingOsUpdates.Select(AddPendingNotes)).ConfigureAwait(false);
            }
            return rows;
        }

        static JArray ReadReport()
        {
            var rows = new JArray();
            var status = Row("status", "Windows Update", "", "cached");
            status["source"] = Source;
            rows.Add(status);

            var details = new List<string>();
            var errors = new List<string>();
            using (var com = new UpdateObjects())
            {
                TryRead(() =>
                {
                    object automaticUpdates = com.Create("Microsoft.Update.AutoUpdate");
                    object results = com.Get(automaticUpdates, "Results");
                    var lastScan = (DateTime)com.Get(results, "LastSearchSuccessDate");
                    if (lastScan.Year >= 2000)
                    {
                        status["last_scan_utc"] = DateTime.SpecifyKind(lastScan, DateTimeKind.Utc).ToString("o");
                        details.Add("Last automatic scan " + LocalTime(lastScan) + ".");
                    }
                    else details.Add("Windows has no recorded automatic scan.");
                }, errors, "Automatic scan date");

                TryRead(() =>
                {
                    object system = com.Create("Microsoft.Update.SystemInfo");
                    bool restart = (bool)com.Get(system, "RebootRequired");
                    status["restart_required"] = restart;
                    if (restart) details.Add("Windows requires a restart to finish updating.");
                }, errors, "Restart state");

                object searcher = null;
                TryRead(() =>
                {
                    object session = com.Create("Microsoft.Update.Session");
                    searcher = com.Call(session, "CreateUpdateSearcher");
                    com.Set(searcher, "CanAutomaticallyUpgradeService", false);
                    com.Set(searcher, "Online", false);
                    ReadPending(com, searcher, rows, status, details);
                }, errors, "Pending updates");

                // Local history stays useful when the cached applicability search is unavailable.
                if (searcher != null)
                    TryRead(() => ReadHistory(com, searcher, rows), errors, "Update history");
            }
            if (errors.Count != 0)
            {
                status["status"] = status["pending_count"] == null ? "unavailable" : "partial";
                status["error"] = string.Join(" · ", errors);
                details.Add("Some Windows Update information is unavailable.");
            }
            details.Add("Based on the Windows Update information already on this PC.");
            status["detail"] = string.Join(" ", details);
            return rows;
        }

        static void ReadPending(UpdateObjects com, object searcher, JArray rows, JObject status, List<string> details)
        {
            object search = com.Call(searcher, "Search", "IsInstalled=0 and IsHidden=0");
            int result = Number(com.Get(search, "ResultCode"));
            if (result != Successful && result != Partial)
            {
                status["status"] = "unavailable";
                status["error"] = "Windows Update search result " + result;
                details.Add("Windows did not return its cached list of pending updates.");
                return;
            }

            object updates = com.Get(search, "Updates");
            int count = Number(com.Get(updates, "Count"));
            status["pending_count"] = count;
            if (result == Partial)
            {
                status["status"] = "partial";
                details.Add("Windows returned a partial result with " + count + " pending updates.");
            }
            else
            {
                string message = count == 0 ? "No pending updates in the local cache." :
                    count == 1 ? "1 pending update in the local cache." :
                    count + " pending updates in the local cache.";
                details.Add(message);
            }
            if (count > PendingLimit)
                details.Add("Showing the first " + PendingLimit + ".");

            for (int index = 0; index < Math.Min(count, PendingLimit); index++)
            {
                object update = com.Get(updates, "Item", index);
                string title = Display(com.Get(update, "Title"), 250);
                string kb = FindKb(com, update, title);
                bool downloaded = (bool)com.Get(update, "IsDownloaded");
                var detail = new List<string> { downloaded ? "Downloaded" : "Pending download" };
                string severity = Display(com.Optional(update, "MsrcSeverity"), 40);
                if (severity.Length != 0) detail.Add(severity);
                string description = Display(com.Optional(update, "Description"), 310);
                if (description.Length != 0) detail.Add(description);

                var row = Row("update", title, string.Join(" · ", detail), downloaded ? "downloaded" : "pending");
                AddKbLink(row, kb, com.Optional(update, "SupportUrl") as string);
                string notes = Display(com.Optional(update, "ReleaseNotes"), 440);
                if (notes.Length != 0 && notes != description)
                    row["release_notes"] = notes;
                rows.Add(row);
            }
        }

        static void ReadHistory(UpdateObjects com, object searcher, JArray rows)
        {
            int count = Math.Min(35, Number(com.Call(searcher, "GetTotalHistoryCount")));
            if (count == 0) return;
            object history = com.Call(searcher, "QueryHistory", 0, count);
            var titles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int added = 0;
            for (int index = 0; index < count && added < HistoryLimit; index++)
            {
                object entry = com.Get(history, "Item", index);
                if (Number(com.Get(entry, "Operation")) != Installation ||
                    Number(com.Get(entry, "ResultCode")) != Successful) continue;
                string title = Display(com.Get(entry, "Title"), 250);
                if (!titles.Add(title)) continue;
                string kb = FindKbInTitle(title);
                var installed = (DateTime)com.Get(entry, "Date");
                var row = Row("update", title, "Installed " + LocalTime(installed), "installed");
                AddKbLink(row, kb, com.Optional(entry, "SupportUrl") as string);
                rows.Add(row);
                added++;
            }
        }

        static JObject Row(string kind, string name, string detail, string status) => new JObject
        {
            ["kind"] = kind,
            ["name"] = name,
            ["detail"] = detail,
            ["status"] = status
        };

        static string FindKb(UpdateObjects com, object update, string title)
        {
            object ids = com.Optional(update, "KBArticleIDs");
            if (ids != null && Number(com.Get(ids, "Count")) > 0)
            {
                string kb = Convert.ToString(com.Get(ids, "Item", 0), CultureInfo.InvariantCulture);
                if (Regex.IsMatch(kb, @"^[0-9]{5,10}$")) return "KB" + kb;
            }
            return FindKbInTitle(title);
        }

        static string FindKbInTitle(string title) =>
            Regex.Match(title, @"\bKB[0-9]{5,10}\b", RegexOptions.IgnoreCase).Value.ToUpperInvariant();

        static void AddKbLink(JObject row, string kb, string url)
        {
            if (kb.Length != 0) row["kb"] = kb;
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
                IsMicrosoftArticle(uri) && uri.AbsolutePath.TrimEnd('/') != "/select")
            {
                row["link"] = uri.AbsoluteUri;
            }
            else if (kb.Length != 0)
            {
                row["link"] = "https://support.microsoft.com/help/" + kb.Substring(2);
            }
        }

        static string CurrentBuild()
        {
            try
            {
                using (var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var system = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    string build = (system?.GetValue("CurrentBuildNumber") as string ?? "") + "." + system?.GetValue("UBR");
                    return IsBuild(build) ? build : "";
                }
            }
            catch (System.Security.SecurityException) { return ""; }
            catch (UnauthorizedAccessException) { return ""; }
        }

        static bool IsBuild(string text) => text != null && Regex.IsMatch(text, @"^[0-9]{5}\.[0-9]{1,6}$");

        static bool IsMicrosoftArticle(Uri url) => url.Scheme == Uri.UriSchemeHttps &&
            url.IsDefaultPort && url.UserInfo.Length == 0 &&
            new[] { "support.microsoft.com", "learn.microsoft.com", "blogs.windows.com", "catalog.update.microsoft.com", "www.catalog.update.microsoft.com" }
                .Contains(url.Host, StringComparer.OrdinalIgnoreCase);

        static async Task<(Uri Address, string Html)> Fetch(Uri address)
        {
            for (int hop = 0; hop < 4 && IsMicrosoftArticle(address); hop++)
            {
                try
                {
                    using (var request = new HttpRequestMessage(HttpMethod.Get, address))
                    {
                        request.Headers.UserAgent.ParseAdd("CAIDesktop/1.0");
                        using (var response = await Web.SendAsync(request).ConfigureAwait(false))
                        {
                            if ((int)response.StatusCode >= 300 && (int)response.StatusCode < 400 && response.Headers.Location != null)
                            {
                                address = new Uri(address, response.Headers.Location);
                                continue;
                            }
                            if (!response.IsSuccessStatusCode) return (null, "");
                            return (address, await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                        }
                    }
                }
                catch (HttpRequestException) { return (null, ""); }
                catch (TaskCanceledException) { return (null, ""); }
            }
            return (null, "");
        }

        static async Task AddBuildNotes(JObject item)
        {
            string build = (string)item["build"];
            var release = Fetch(new Uri(ReleaseIndex));
            var flight = Fetch(new Uri(FlightIndex));
            await Task.WhenAll(release, flight).ConfigureAwait(false);
            var index = release.Result;
            var link = FindBuildLink(index.Address, index.Html, build, out var kb);
            if (link == null)
            {
                index = flight.Result;
                link = FindBuildLink(index.Address, index.Html, build, out kb);
            }
            if (link == null)
            {
                item["notes_status"] = "An exact build article could not be verified in Microsoft’s release index or Flight Hub.";
                return;
            }

            item["link"] = link.AbsoluteUri; // The trusted index explicitly mapped this full build to the page.
            if (kb != "") item["kb"] = kb;
            await ReadArticle(item, link, build, kb).ConfigureAwait(false);
        }

        static async Task AddPendingNotes(JObject item)
        {
            string kb = (string)item["kb"];
            var link = new Uri("https://support.microsoft.com/help/" + kb.Substring(2));
            await ReadArticle(item, link, "", kb).ConfigureAwait(false);
        }

        static async Task ReadArticle(JObject item, Uri link, string build, string kb)
        {
            var article = await Fetch(link).ConfigureAwait(false);
            if (article.Address == null)
            {
                item["notes_status"] = "Microsoft’s release notes could not be loaded.";
                return;
            }
            var headings = Regex.Matches(article.Html, @"<h1\b[^>]*>(.*?)</h1>", RegexOptions.IgnoreCase | RegexOptions.Singleline)
                .Cast<Match>().Select(heading => HtmlText(heading.Groups[1].Value)).ToArray();
            string exact = headings.FirstOrDefault(title => build != "" && ContainsBuild(title, build) ||
                kb != "" && Regex.IsMatch(title, @"\b" + Regex.Escape(kb) + @"\b", RegexOptions.IgnoreCase));
            if (exact == null)
            {
                item["notes_status"] = "Microsoft’s article did not confirm the requested build or KB.";
                return;
            }

            item["link"] = article.Address.AbsoluteUri;
            item["release_title"] = exact;
            if (kb == "")
            {
                kb = FindKbInTitle(exact);
                if (kb != "") item["kb"] = kb;
            }
            string notes = Highlights(article.Html);
            if (notes.Length != 0) item["release_notes"] = notes;
            else item["notes_status"] = "Open Microsoft’s release notes for the full details.";
        }

        static bool ContainsBuild(string value, string build) =>
            Regex.IsMatch(value, @"(?<![\d.])" + Regex.Escape(build) + @"(?![\d.])");

        static Uri FindBuildLink(Uri index, string html, string build, out string kb)
        {
            kb = "";
            if (index == null) return null;
            foreach (Match row in Regex.Matches(html, @"<tr\b[^>]*>(.*?)</tr>", RegexOptions.IgnoreCase | RegexOptions.Singleline))
            {
                var cells = Regex.Matches(row.Groups[1].Value, @"<td\b[^>]*>(.*?)</td>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
                if (!cells.Cast<Match>().Any(cell => HtmlText(cell.Groups[1].Value).TrimEnd('*') == build)) continue;
                foreach (Match anchor in Regex.Matches(row.Value, @"<a\b[^>]*href=""([^""]+)""[^>]*>(.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline))
                {
                    if (!Uri.TryCreate(index, WebUtility.HtmlDecode(anchor.Groups[1].Value), out var target) ||
                        !IsMicrosoftArticle(target)) continue;
                    string key = FindKbInTitle(HtmlText(anchor.Groups[2].Value));
                    if (key == "" && target.Host != "blogs.windows.com" &&
                        !target.AbsolutePath.Contains("/windows-insider/release-notes/")) continue;
                    kb = key;
                    return target;
                }
            }
            return null;
        }

        static string Highlights(string html)
        {
            var heading = Regex.Match(html,
                @"<h[23]\b[^>]*>\s*(?:<[^>]+>\s*)*(?:Improvements|Highlights|Gradual rollout|Changes and improvements[^<]*)\s*(?:</[^>]+>\s*)*</h[23]>",
                RegexOptions.IgnoreCase | RegexOptions.Singleline);
            if (!heading.Success) return "";
            string section = html.Substring(heading.Index + heading.Length);
            var end = Regex.Match(section, @"<h2\b", RegexOptions.IgnoreCase);
            if (end.Success) section = section.Substring(0, end.Index);
            var bullets = Regex.Matches(section, @"<li\b[^>]*>(.*?)</li>", RegexOptions.IgnoreCase | RegexOptions.Singleline)
                .Cast<Match>().Select(bullet => HtmlText(bullet.Groups[1].Value))
                .Where(line => line.Length > 30 && !Regex.IsMatch(line, @"^(Windows 11,|(?:January|February|March|April|May|June|July|August|September|October|November|December)\s+\d+)", RegexOptions.IgnoreCase))
                .Distinct().Take(5).Select(line => Display(line, 180)).ToArray();
            return string.Join("\n", bullets.Select(line => "• " + line));
        }

        static string HtmlText(string html) => Display(WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", " ")), 1800);

        static string LocalTime(DateTime utc) =>
            DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime().ToString("d MMM yyyy, HH:mm");

        static int Number(object value) => Convert.ToInt32(value, CultureInfo.InvariantCulture);

        static string Display(object value, int limit)
        {
            string text = Regex.Replace(value as string ?? "", @"\s+", " ").Trim();
            return text.Length <= limit ? text : text.Substring(0, limit - 1).TrimEnd() + "…";
        }

        static void TryRead(Action action, List<string> errors, string label)
        {
            try { action(); }
            catch (Exception error) when (error is COMException || error is TargetInvocationException || error is InvalidOperationException)
            {
                errors.Add(label + " (0x" + error.GetBaseException().HResult.ToString("X8") + ")");
            }
        }

        sealed class UpdateObjects : IDisposable
        {
            readonly Stack<object> handles = new Stack<object>();

            public object Create(string progId)
            {
                var type = Type.GetTypeFromProgID(progId);
                if (type == null) throw new InvalidOperationException("Windows Update Agent is unavailable.");
                return Track(Activator.CreateInstance(type));
            }

            public object Get(object target, string member, params object[] args) =>
                Invoke(target, member, BindingFlags.GetProperty, args);

            public object Call(object target, string member, params object[] args) =>
                Invoke(target, member, BindingFlags.InvokeMethod, args);

            public void Set(object target, string member, object value) =>
                Invoke(target, member, BindingFlags.SetProperty, new[] { value });

            public object Optional(object target, string member)
            {
                try { return Get(target, member); }
                catch (COMException) { return null; }
                catch (TargetInvocationException) { return null; }
            }

            object Invoke(object target, string member, BindingFlags operation, object[] args) =>
                Track(target.GetType().InvokeMember(member, operation, null, target, args, CultureInfo.InvariantCulture));

            object Track(object result)
            {
                if (result != null && Marshal.IsComObject(result)) handles.Push(result);
                return result;
            }

            public void Dispose()
            {
                foreach (object handle in handles) Marshal.ReleaseComObject(handle);
            }
        }
    }
}

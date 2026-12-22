using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace CaiDesktop
{
    public partial class Desk
    {
        static readonly Regex Freshness = new Regex(
            @"\b(?:latest|today(?:'s)?|yesterday(?:'s)?|right now|up.to.date|currently|this (?:week|month|year)|(?:current|live)\s+(?:price|score|version|release|news|weather|rate|president|ceo|status|results?)|recent (?:news|updates?|release|results?)|(?:news|headlines|weather|forecast)|who (?:is|runs|leads) (?:the )?(?:ceo|president|prime minister|governor|leader))\b",
            RegexOptions.IgnoreCase);
        static readonly Regex PrivateQuery = new Regex(
            @"(?:[A-Z]:\\|\\\\|\S+@\S+|\b(?:my|our)\b|\b(?:this (?:pc|computer|device|workspace)|attached|clipboard|password|api key|token|router)\b)",
            RegexOptions.IgnoreCase);

        internal static bool NeedsLiveWeb(string input) => input.Length >= 8 && input.Length <= 320
            && input.IndexOfAny(new[] { '\r', '\n', '\0' }) < 0 && Freshness.IsMatch(input) && !PrivateQuery.IsMatch(input)
            && !Regex.IsMatch(input, @"^(?:draft|write|create|make|rewrite|edit|imagine|generate|translate|(?:find|locate|search(?: for)?)\s+(?:files?|folders?))\b", RegexOptions.IgnoreCase);

        static readonly Regex SearchFiller = new Regex(
            @"\b(?:what|which|how|who|is|are|the|of|for|in|and|on|about|a|an|from|me|tell|show|latest|recent|current|currently|today|news|update|release|version)\b",
            RegexOptions.IgnoreCase);
        static string LookupTerms(string query) => Regex.Replace(query, @"^(?:what(?:'s| is)|who is|tell me(?: about)?|show me|give me)\s+(?:the\s+)?",
            "", RegexOptions.IgnoreCase).TrimEnd('?', '.', ' ');

        internal static JArray RelevantWebSources(JArray hits, string query)
        {
            var terms = Regex.Matches(SearchFiller.Replace(query, " "), @"[\p{L}\p{N}]+").Cast<Match>()
                .Select(match => match.Value)
                .Where(term => term.Length >= 2).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            return new JArray(hits.OfType<JObject>()
                .Where(hit => Uri.TryCreate((string)hit["path"], UriKind.Absolute, out var link)
                    && (link.Scheme == Uri.UriSchemeHttps || link.Scheme == Uri.UriSchemeHttp) && !link.IsLoopback)
                .Select(hit => new { Hit = hit, Count = terms.Count(term =>
                    Regex.IsMatch((string)hit["name"] + " " + (string)hit["excerpt"], @"(?<![\p{L}\p{N}])" +
                        Regex.Escape(term) + @"(?![\p{L}\p{N}])", RegexOptions.IgnoreCase)) })
                .Where(item => terms.Length == 0 || item.Count >= (terms.Length > 2 ? 2 : 1))
                .OrderByDescending(item => item.Count)
                .Select(item => item.Hit)
                .GroupBy(hit => (string)hit["name"], StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First()).Take(4));
        }

        bool CanUseWebForAnswer(string normalized) =>
            state.AllowWeb && state.WebForAnswers && attached.Count == 0 && NeedsLiveWeb(normalized);

        async Task AnswerFromWeb(string raw)
        {
            var engine = state.WebEngine ?? "Bing";
            var query = LookupTerms(Device.Normalize(raw));
            var sources = RelevantWebSources(await TextHits(engine, query), query);
            if (sources.Count == 0)
            {
                var news = await Task.WhenAll(NewsHits(query,false), NewsHits(query,true));
                var combined = new JArray(news.SelectMany(feed => feed).OrderByDescending(hit => (DateTimeOffset?)hit["date"]));
                sources = RelevantWebSources(combined, query);
            }
            if (sources.Count == 0)
            {
                Note("CAI", "Live sources are unavailable for this question. Try Browse or ask again when connected.");
                return;
            }

            string answer = "### Latest web results", label = "CAI";
            await WaitForModelDiscovery();
            var provider = Network.Effective(state, raw);
            if (provider != "Local")
            {
                try
                {
                    var request = turns.Concat(new[] { (role: "user", text: raw) }).ToList();
                    answer = await Network.Chat(state, request, webSources:sources, provider:provider);
                    label = Network.ModelName(state, provider);
                    turns.Add(("user", raw));
                    turns.Add(("assistant", answer));
                    if (turns.Count > 24) turns.RemoveRange(0, 2);
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is System.Net.Http.HttpRequestException ||
                    ex is OperationCanceledException || ex is Newtonsoft.Json.JsonException || ex is System.IO.IOException)
                {
                    answer = "### Latest web results\nThe model is unavailable. You can open the sources below.";
                }
            }

            for (int i = 0; i < sources.Count; i++)
                sources[i]["name"] = "[" + (i + 1) + "] " + (string)sources[i]["name"];
            Note(label, answer + "\n\n*Web sources*", sources);
        }
    }
}

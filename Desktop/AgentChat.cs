using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace CaiDesktop
{
    public partial class Desk
    {
        string pendingAgent;

        async Task<bool> HandleAgentChat(string input, string raw)
        {
            var description = Regex.Match(raw, @"^\s*(?:agent\s*:|ask (?:the )?agent to\s+)\s*(?<task>[\s\S]+)$", RegexOptions.IgnoreCase);
            if (description.Success)
            {
                pendingAgent = description.Groups["task"].Value.Trim();
                if (pendingAgent.Length == 0) { pendingAgent = null; return false; }
                Note("CAI Agent", "I’ll take this task:\n\n" + pendingAgent +
                    "\n\nChoose **Run task** or reply **Confirm**. To change it, send a new **Agent:** description.",
                    new JArray(new JObject { ["kind"] = "agent_confirmation" }));
                return true;
            }
            if (pendingAgent == null) return false;
            if (Regex.IsMatch(input, @"^(cancel(?: task)?|no)$", RegexOptions.IgnoreCase))
            {
                pendingAgent = null;
                Note("CAI Agent", "Task cancelled.");
                return true;
            }
            if (!Regex.IsMatch(input, @"^(confirm|confirm task|run task|go ahead)$", RegexOptions.IgnoreCase)) return false;

            var task = pendingAgent;
            pendingAgent = null;
            var normalized = Device.Normalize(task);
            if (await TryRunAction(normalized, OfflineIntent.Interpret(normalized))) return true;
            await WaitForModelDiscovery();
            var provider = Network.Effective(state, task, privateChat);
            if (provider == "Local")
                Note("CAI Agent", "This task needs a language model. Open Models and set up offline AI, then describe the task again.");
            else
                await ReplyWithModel(new List<(string role, string text)> { ("user", "Carry out this request in your reply using the information supplied. If it requires an action you cannot perform, explain what you can do.\n\n" + task) }, provider);
            return true;
        }

        void RenderAgentConfirmation()
        {
            if (pendingAgent == null) return;
            var task = pendingAgent;
            Transcript.Children.Add(AssistantCards.Build("Bot", "Task confirmation", "Review the description above.", new[] {
                ("Run task", (Action)(() => { if (pendingAgent == task) _ = Run("Confirm task"); })),
                ("Cancel", (Action)(() => { if (pendingAgent == task) _ = Run("Cancel task"); }))
            }));
        }
    }
}

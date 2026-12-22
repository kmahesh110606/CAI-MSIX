using System;
using System.Linq;
using System.Speech.Recognition;
using System.Speech.Synthesis;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using Newtonsoft.Json.Linq;

namespace CaiDesktop
{
    public partial class Desk
    {
        VoiceStage voiceStage;
        int voiceSession;
        SpeechSynthesizer voiceOutput;
        OfflineVoiceClient offlineVoice;
        bool offlineListening;
        int missedVoiceTurns;
        bool recordingVoiceReply;
        string voiceReply;

        bool VoiceInProgress => voiceStage != VoiceStage.Off;
        bool VoiceListening => offlineListening || speech != null;
        bool SameVoiceSession(int session) => !closing && state.AllowMicrophone && VoiceInProgress && session == voiceSession;

        void UpdateVoicePanel()
        {
            VoicePanel.Visibility = VoiceInProgress && page == "Chat" ? Visibility.Visible : Visibility.Collapsed;
        }

        void ShowVoiceStage(VoiceStage stage, string caption = "")
        {
            voiceStage = stage;
            var title = stage == VoiceStage.Preparing ? "Getting ready" :
                stage == VoiceStage.Listening ? "Listening" :
                stage == VoiceStage.Transcribing ? "Recognizing speech" :
                stage == VoiceStage.Thinking ? "Thinking" :
                stage == VoiceStage.Speaking ? "Speaking" :
                stage == VoiceStage.Unavailable ? "Voice unavailable" : "";
            var changed = VoiceStatus.Text != title;
            VoiceStatus.Text = title;
            VoiceCaption.Text = caption;
            VoiceAnimation.SetStage(stage);
            UpdateVoicePanel();
            if (changed && VoicePanel.IsVisible)
                UIElementAutomationPeer.CreatePeerForElement(VoiceStatus)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            UpdateVoiceButton();
        }

        void UpdateVoiceButton()
        {
            Mic.Content = FluentIcons.Create(VoiceInProgress ? "Stop" : "Mic", 16, Brush(VoiceInProgress ? "AccentSolid" : "IconNeutral"));
            var label = VoiceInProgress ? "End voice conversation" : "Voice";
            AutomationProperties.SetName(Mic, label);
            Mic.ToolTip = VoiceInProgress ? "End voice conversation" : "Start voice conversation";
        }

        void Listen(object sender, RoutedEventArgs e)
        {
            if (VoiceInProgress) StopVoice();
            else StartVoice();
        }

        void EndVoice(object sender, RoutedEventArgs e) => StopVoice();

        void StartVoice()
        {
            if (!state.AllowMicrophone)
            {
                Layout("Window");
                settingsSection = "Controls and permissions";
                OpenSettings();
                return;
            }
            if (closing || busy || modal || speech != null || VoiceInProgress) return;
            Disarm();
            DismissFinder();
            if (!IsVisible || WindowState == WindowState.Minimized)
                Layout(state.Mode == "Island" ? "Sidebar" : state.Mode);
            ChatPage();
            missedVoiceTurns = 0;
            var session = ++voiceSession;
            ShowVoiceStage(VoiceStage.Preparing, "Loading offline speech recognition…");
            try
            {
                offlineVoice = new OfflineVoiceClient(Dispatcher,
                    (kind, text, level) => ReceiveOfflineVoice(session, kind, text, level),state.SpeechLanguage,state.SpeechHighAccuracy);
            }
            catch (Exception error) { UseWindowsSpeech(session, error.Message); }
        }

        async void ReceiveOfflineVoice(int session, string kind, string text, int level)
        {
            if (!SameVoiceSession(session) || offlineVoice == null) return;
            switch (kind)
            {
                case "preparing":
                    ShowVoiceStage(VoiceStage.Preparing, text);
                    return;
                case "ready":
                    BeginVoiceTurn(session, text ?? "Go ahead. I’m listening.");
                    return;
                case "listening":
                    offlineListening = true;
                    ShowVoiceStage(VoiceStage.Listening, VoiceCaption.Text);
                    UpdateDocks(true);
                    return;
                case "level":
                    if (offlineListening) SetVoiceLevel(level);
                    return;
                case "transcribing":
                    StopOfflineMeter();
                    ShowVoiceStage(VoiceStage.Transcribing, "Recognizing speech on this PC…");
                    return;
                case "heard":
                    await RunVoiceTurn(session, text);
                    return;
                case "unclear":
                case "silence":
                    StopOfflineMeter();
                    await RecoverVoiceTurn(session, kind == "silence");
                    return;
                case "error":
                case "closed":
                    UseWindowsSpeech(session, text);
                    return;
            }
        }

        void SetVoiceLevel(int level)
        {
            dock.Level(level);
            VoiceAnimation.SetLevel(level);
        }

        void StopOfflineMeter()
        {
            if (!offlineListening) return;
            offlineListening = false;
            UpdateDocks(false);
        }

        void UseWindowsSpeech(int session, string reason)
        {
            StopOfflineMeter();
            offlineVoice?.Dispose();
            offlineVoice = null;
            if (!string.IsNullOrWhiteSpace(reason)) System.Diagnostics.Trace.TraceWarning("CAI offline speech: {0}", reason);
            BeginVoiceTurn(session, "Using Windows Speech Recognition. Go ahead.");
        }

        void BeginVoiceTurn(int session, string caption)
        {
            if (!SameVoiceSession(session) || busy || VoiceListening || voiceOutput != null) return;
            if (offlineVoice != null)
            {
                VoiceCaption.Text = caption;
                if (!offlineVoice.Listen()) UseWindowsSpeech(session, "The offline speech component stopped.");
                return;
            }
            StartWindowsSpeechTurn(session, caption);
        }

        void StartWindowsSpeechTurn(int session, string caption)
        {
            SpeechRecognitionEngine engine = null;
            try
            {
                engine = new SpeechRecognitionEngine();
                engine.LoadGrammar(new DictationGrammar());
                engine.InitialSilenceTimeout = TimeSpan.FromSeconds(12);
                engine.BabbleTimeout = TimeSpan.FromSeconds(10);
                engine.EndSilenceTimeout = TimeSpan.FromMilliseconds(1050);
                engine.EndSilenceTimeoutAmbiguous = TimeSpan.FromMilliseconds(1500);
                engine.SetInputToDefaultAudioDevice();
                var current = engine;
                engine.AudioLevelUpdated += (s, e) => Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (speech != current || !SameVoiceSession(session)) return;
                    SetVoiceLevel(e.AudioLevel);
                }));
                engine.SpeechHypothesized += (s, e) => Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (speech == current && SameVoiceSession(session)) VoiceCaption.Text = e.Result.Text;
                }));
                engine.RecognizeCompleted += (s, e) => Dispatcher.BeginInvoke(new Action(async () =>
                {
                    if (speech != current || closing) return;
                    ReleaseVoiceInput(current);
                    if (!SameVoiceSession(session)) { Arm(); return; }
                    if (e.Cancelled) { StopVoice(); return; }
                    if (e.Error != null) { await VoiceInputUnavailable(session); return; }
                    if (e.Result == null || e.Result.Confidence < .65f)
                    {
                        await RecoverVoiceTurn(session, e.InitialSilenceTimeout);
                        return;
                    }
                    await RunVoiceTurn(session, e.Result.Text);
                }));
                speech = engine;
                ShowVoiceStage(VoiceStage.Listening, caption);
                engine.RecognizeAsync(RecognizeMode.Single);
                UpdateDocks(true);
            }
            catch (Exception error)
            {
                if (speech == engine && engine != null) ReleaseVoiceInput(engine);
                else engine?.Dispose();
                System.Diagnostics.Trace.TraceWarning("CAI Windows speech: {0}", error.GetBaseException().Message);
                _ = VoiceInputUnavailable(session);
            }
        }

        void ReleaseVoiceInput(SpeechRecognitionEngine engine)
        {
            speech = null;
            engine.Dispose();
            if (!closing) UpdateDocks(false);
        }

        void StopVoice()
        {
            if (!VoiceInProgress) return;
            ++voiceSession;
            ShowVoiceStage(VoiceStage.Off);
            offlineVoice?.Dispose();
            offlineVoice = null;
            StopOfflineMeter();
            if (voiceOutput != null)
            {
                var output = voiceOutput;
                voiceOutput = null;
                try { output.SpeakAsyncCancelAll(); }
                catch (InvalidOperationException) {}
                finally { output.Dispose(); }
            }
            if (speech != null)
            {
                try { speech.RecognizeAsyncCancel(); }
                catch (InvalidOperationException) { ReleaseVoiceInput(speech); }
            }
            if (speech == null) Arm();
        }

        async Task RunVoiceTurn(int session, string text)
        {
            if (!SameVoiceSession(session) || busy) return;
            missedVoiceTurns = 0;
            if (Regex.IsMatch(text.Trim(), @"^(?:stop listening|end (?:the )?voice(?: conversation| mode)?|that(?:'s| is) all|goodbye)[.!]?$", RegexOptions.IgnoreCase))
            {
                StopVoice();
                return;
            }
            ShowVoiceStage(VoiceStage.Thinking, text);
            try { await Run(text, fromVoice: true); }
            catch (Exception)
            {
                if (SameVoiceSession(session))
                    await PromptVoice(session, "Something went wrong with that request.", "What else can I help with?");
                return;
            }
            if (!SameVoiceSession(session)) return;
            if (state.VoiceReplies && !string.IsNullOrWhiteSpace(voiceReply))
                SpeakVoiceReply(session, voiceReply);
            else await ContinueVoice(session);
        }

        async Task RecoverVoiceTurn(int session, bool silent)
        {
            var finish = ++missedVoiceTurns >= 3;
            var retry = silent ? "I didn’t hear anything. I’m still listening." : "I didn’t catch that. Could you say it again?";
            var ending = state.WakeEnabled ? "I’ll stop listening for now. Say Hey Kai when you’re ready." : "I’ll stop listening for now.";
            await PromptVoice(session, finish ? ending : retry, "Go ahead. I’m listening.", finish);
        }

        async Task VoiceInputUnavailable(int session)
        {
            const string message = "Windows couldn’t start the microphone. Check your microphone connection and privacy settings.";
            ShowVoiceStage(VoiceStage.Unavailable, message);
            if (state.VoiceReplies) SpeakVoiceReply(session, message, finish: true);
            else
            {
                await Task.Delay(5000);
                if (SameVoiceSession(session)) StopVoice();
            }
        }

        async Task PromptVoice(int session, string message, string nextCaption, bool finish = false)
        {
            if (!SameVoiceSession(session)) return;
            if (state.VoiceReplies) SpeakVoiceReply(session, message, nextCaption, finish);
            else if (finish) StopVoice();
            else await ContinueVoice(session, message);
        }

        void SpeakVoiceReply(int session, string reply, string nextCaption = "Go ahead with a follow-up.", bool finish = false)
        {
            SpeechSynthesizer output = null;
            try
            {
                output = new SpeechSynthesizer();
                output.SetOutputToDefaultAudioDevice();
                var current = output;
                output.SpeakCompleted += (s, e) => Dispatcher.BeginInvoke(new Action(async () =>
                {
                    if (voiceOutput != current) return;
                    voiceOutput = null;
                    current.Dispose();
                    if (!SameVoiceSession(session)) return;
                    if (finish) StopVoice();
                    else await ContinueVoice(session, nextCaption);
                }));
                voiceOutput = output;
                ShowVoiceStage(VoiceStage.Speaking, reply);
                output.SpeakAsync(reply);
            }
            catch (Exception)
            {
                voiceOutput = null;
                output?.Dispose();
                if (finish) StopVoice();
                else _ = ContinueVoice(session, nextCaption);
            }
        }

        async Task ContinueVoice(int session, string caption = "Go ahead with a follow-up.")
        {
            await Task.Delay(300);
            if (SameVoiceSession(session)) BeginVoiceTurn(session, caption);
        }

        internal static string SpokenResponse(string answer, JArray cards)
        {
            string Plain(string value)
            {
                value = Regex.Replace(value ?? "", @"(?is)```.*?(?:```|$)", " ");
                value = Regex.Replace(value, @"!?\[([^\[\]]+)\]\([^\r\n)]+\)", "$1");
                value = Regex.Replace(value, @"https?://\S+|\[\d+\]", " ");
                value = Regex.Replace(value, @"(?m)^\s*(?:#{1,6}\s+|[-*] +|> +)", "");
                value = Regex.Replace(value.Replace("*", "").Replace("`", ""), @"\s+", " ").Trim();
                return Regex.Replace(value, @" +([,.;:?!])", "$1");
            }
            var spoken = Plain(answer);
            var details = cards?.OfType<JObject>().Where(item => item["detail"] is JValue).Take(2)
                .Select(item => Plain((string)item["detail"])).Where(text => text.Length > 0);
            if (details != null && spoken.Length < 180) spoken = string.Join(" ", new[] { spoken }.Concat(details)).Trim();
            if (spoken.Length <= 440) return spoken;
            var stop = spoken.LastIndexOfAny(new[] { '.', '?', '!' }, 409, 250);
            var end = stop >= 0 ? stop + 1 : spoken.LastIndexOf(' ', 409, 250);
            return spoken.Substring(0, end >= 0 ? end : 409).TrimEnd() + " … The full reply is in chat.";
        }

        static string OfflineVoiceReply(string text)
        {
            if (Regex.IsMatch(text, @"^(?:hi|hey|hello|hi there|hello there|are you there)[!.]?$", RegexOptions.IgnoreCase))
                return "I’m here. What would you like to do?";
            if (Regex.IsMatch(text, @"^(?:thanks|thank you|thank you cai|thanks cai)[!.]?$", RegexOptions.IgnoreCase))
                return "You’re welcome.";
            return null;
        }
    }
}

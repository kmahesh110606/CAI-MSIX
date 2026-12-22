using System;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using Newtonsoft.Json;

namespace CaiDesktop
{
    internal sealed class State
    {
        static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CAI Desktop");
        static readonly string FileName = Path.Combine(Folder, "preferences.bin");
        public string Provider = "Local", OpenAIKey = "", GeminiKey = "", OpenAIModel = "gpt-4o-mini", GeminiModel = "gemini-2.5-flash";
        public string Email = "", Refresh = "", AccountServer = "", Mode = "Window";
        public string HostedOrigin = "";
        public bool WakeEnabled = true, VoiceReplies = true, WidgetsSlot = false, RightEdge = false;
        public string Theme="OLED", ClaudeKey="", ClaudeModel="claude-sonnet-4-6", Selection="Auto";
        public bool AllowSearch=true,IndexContents=false,AllowControls=true,AllowDocuments=true,AllowMicrophone=true,AllowCloud=true,KeepHistory=true;
        public string WebEngine="Bing";
        public string SearchRoot=Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),SearchChord="Ctrl + Alt + K",CopilotAction="Windows default";
        public bool AllowWeb=true,WebForAnswers=true,FullMaximized=true,SearchEntirePC=false,KeyPreferenceSet=false;
        public bool WidePane, HideWidgets, RunInBackground;
        public bool SyncHistory=true, RemoteActions, RemoteEditor, RemoteInference;
        public string SpeechLanguage="Auto";
        public bool SpeechHighAccuracy;
        public int PreviousWidgets=1;
        public System.Collections.Generic.Dictionary<string,WorkspaceData> Workspaces=new System.Collections.Generic.Dictionary<string,WorkspaceData>();
        [JsonIgnore] public WorkspaceData Space {get { if(!Workspaces.TryGetValue(Email??"",out var data))Workspaces[Email??""]=data=new WorkspaceData();return data; }}
        public static State Load()
        {
            if (!File.Exists(FileName)) return new State();
            var bytes = ProtectedData.Unprotect(File.ReadAllBytes(FileName), null, DataProtectionScope.CurrentUser);
            var state = JsonConvert.DeserializeObject<State>(Encoding.UTF8.GetString(bytes)) ?? new State();
            ProfileMemory.Migrate(state);
            return state;
        }
        public void Save()
        {
            Directory.CreateDirectory(Folder);
            var bytes = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(this));
            var tmp = FileName + "." + Guid.NewGuid().ToString("N");
            File.WriteAllBytes(tmp, ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser));
            if (File.Exists(FileName)) File.Replace(tmp, FileName, null); else File.Move(tmp, FileName);
        }
    }
}

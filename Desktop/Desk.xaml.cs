using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using System.Runtime.InteropServices;
using System.Speech.Recognition;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using Forms=System.Windows.Forms;

namespace CaiDesktop
{
    public partial class Desk : Window
    {
        readonly State state=State.Load();
        readonly List<(string role,string text)> turns=new List<(string,string)>();
        readonly Forms.NotifyIcon tray=new Forms.NotifyIcon();
        SpeechRecognitionEngine speech;
        bool busy, exitRequested;
        readonly List<object> log=new List<object>();
        bool privateChat;
        internal void Restore(Newtonsoft.Json.Linq.JArray messages,string subjectId=null,string parentChatId=null){
            ResetChat(subjectId,parentChatId);
            foreach(var item in messages)Note((string)item["role"]=="user"?"You":(string)item["model"]??"CAI",(string)item["content"],item["results"] as JArray);
        }
        string chatUsage="";
        void UpdateUsage(){TokenLabel.Text=chatUsage??"";TokenLabel.Visibility=string.IsNullOrEmpty(chatUsage)?Visibility.Collapsed:Visibility.Visible;}
        void RequireControls(){if(!state.AllowControls)throw new InvalidOperationException("Enable Windows controls in Settings to use this action.");}
        void RequireDocuments(){if(!state.AllowDocuments)throw new InvalidOperationException("Enable document access in Settings to use this action.");}
        void ResetChat(string subjectId=null,string parentChatId=null){StopVoice();chatSubjectId=subjectId??"";chatParentId=parentChatId??"";Prompt.Clear();ClearCompression();chatUsage="";UpdateUsage();chatId=Guid.NewGuid().ToString();pendingAgent=null;privateChat=false;recentWindowEvidence=null;attached.Clear();RenderAttachments();Transcript.Children.Clear();turns.Clear();log.Clear();}

        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr handle,int id,uint mods,uint key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr handle,int id);
        public Desk() {
            HostedService.Configure(state);
            ThemePalette.Apply(state.Theme);
            InitializeComponent();StateChanged+=(s,e)=>{UpdateCaption();QueueWorkAreaCheck();if(state.Mode=="Window"&&IsLoaded&&WindowState!=WindowState.Minimized){state.FullMaximized=WindowState==WindowState.Maximized;state.Save();}};
            VoiceEndButton.Content=FluentIcons.Create("Stop",13,Brush("IconNeutral"));
            UpdateVoiceButton();
            PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape&&VoiceInProgress){StopVoice();e.Handled=true;}};
            CollapseButton.Content=FluentIcons.Create("PanelLeft",14,Brush("IconNeutral"));
            PopOutButton.Content=FluentIcons.Create("OpenInNew",12,Brush("IconNeutral"));
            UpdateCaption();
            Prompt.TextChanged+=(s,e)=>Placeholder.Visibility=Prompt.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
            InitNav();HomePage();InitWorkspace();
            SizeChanged+=(s,e)=>Compact(ActualWidth<680);
            SourceInitialized+=(s,e)=>{
                var handle=new WindowInteropHelper(this).Handle;
                HwndSource.FromHwnd(handle).AddHook(Hook);reservedSidebar=new ReservedSidebar(this);Glass();InitializeSearch();
                if(!RegisterHotKey(handle,1,0x4003,0x20)) Note("Windows","Ctrl + Alt + Space is already in use. Open CAI from the taskbar or tray.");
            };
            using(var iconStream=Application.GetResourceStream(new Uri("pack://application:,,,/CAI.ico")).Stream)
            using(var resourceIcon=new System.Drawing.Icon(iconStream)){tray.Icon=(System.Drawing.Icon)resourceIcon.Clone();}
            idleIcon=tray.Icon;dock=new VoiceDock(ChangeIcon,UpdateVoiceLevel);
            tray.Text="CAI Desktop"; tray.ContextMenuStrip=new Forms.ContextMenuStrip();
            foreach(var name in new[]{"Window","Sidebar","Island"}) tray.ContextMenuStrip.Items.Add(name=="Island"?"Voice standby":name,null,(s,e)=>Layout(name));
            tray.ContextMenuStrip.Items.Add("Quick search",null,(s,e)=>OpenFinder());
            tray.ContextMenuStrip.Items.Add("Clipboard shelf",null,(s,e)=>OpenClipboardShelf());
            tray.ContextMenuStrip.Items.Add("Exit",null,(s,e)=>{exitRequested=true;Close();});
            tray.DoubleClick+=(s,e)=>Recall();
            tray.Visible=true;
            Application.Current.SessionEnding+=(s,e)=>exitRequested=true;
            Activated+=(s,e)=>SyncWidgetState();
            Deactivated+=(s,e)=>SyncWidgetState();
            Closing+=(s,e)=>{
                if(exitRequested||!state.RunInBackground)return;
                e.Cancel=true;
                StopVoice();DismissFinder();reservedSidebar?.Release();Hide();SyncWidgetState();
            };
            Loaded+=async(s,e)=>{
                Layout(Environment.GetCommandLineArgs().Contains("--standby")?"Island":state.Mode);Theme();EngineLabel();UpdateDocks(false);Arm();
                await Task.Delay(460);
                if(closing)return;
                if(Environment.GetCommandLineArgs().Contains("--copilot"))FromKey();
                var fade=new System.Windows.Media.Animation.DoubleAnimation(1,0,TimeSpan.FromMilliseconds(250));
                fade.Completed+=(a,b)=>Splash.Visibility=Visibility.Collapsed;Splash.BeginAnimation(OpacityProperty,fade);
            };
            Closed+=(s,e)=>{closing=true;LocalRuntime.Stop();StopSearch();UnregisterHotKey(new WindowInteropHelper(this).Handle,1);Disarm();StopVoice();speech?.Dispose();StopWidgetDock();dock.Finish();tray.Dispose();idleIcon?.Dispose();};
        }
        IntPtr Hook(IntPtr h,int msg,IntPtr w,IntPtr l,ref bool handled) {
            if(msg==0x1A||msg==0x7E)QueueWorkAreaCheck();
            if(msg==0x1A||msg==0x31E)Dispatcher.BeginInvoke(new Action(()=>{if(!closing)Glass();}));
            if(msg==0x24&&state.Mode=="Window"){SizeForMonitor(h,l);handled=true;}if(msg==0x312){if(w.ToInt32()==2)OpenFinder();else if(w.ToInt32()==3||w.ToInt32()==4)QueueCopilot();else if(w.ToInt32()==1)Layout(state.Mode=="Sidebar"&&IsActive?"Island":"Sidebar");handled=true;} return IntPtr.Zero;
        }
        void EngineLabel(){
            ModelChoice.Content=DropLabel(state.Selection);
            Engine.Text="";Engine.Visibility=string.IsNullOrEmpty(Engine.Text)?Visibility.Collapsed:Visibility.Visible;
        }
        void MinimizeApp(object s,RoutedEventArgs e)=>SystemCommands.MinimizeWindow(this);
        void ExitApp(object s,RoutedEventArgs e)=>Close();
        void Draft(string text){Prompt.Text=text;Prompt.Focus();Prompt.CaretIndex=text.Length;}
        void FindFiles(object s,RoutedEventArgs e)=>Draft("Find files named ");
        void OpenApp(object s,RoutedEventArgs e)=>Draft("Open ");
        async void Terminal(object s,RoutedEventArgs e)=>await Run("Open terminal");
        void Connectors(object s,RoutedEventArgs e){Dialog(false);EngineLabel();}
        void ConfigureStoreProvider(string name){Dialog(false,name);EngineLabel();}
        void Dialog(bool account,string provider=null){
            modal=true;Disarm();
            try{new Preferences(this,state,account,provider).ShowDialog();}
            finally{modal=false;Arm();}
        }
        void Account(object s,RoutedEventArgs e){
            if(busy)return;
            string before=state.Email;
            Dialog(true);
            if(before!=state.Email){ResetChat();HomePage();Note("CAI",state.Email==""?"Signed out. Local commands are ready.":"Connected as "+state.Email+".");_ = RunDeviceServices();}
        }
        async void Send(object s,RoutedEventArgs e)=>await Run(Prompt.Text);
        async void KeyInput(object s,KeyEventArgs e){if(e.Key==Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)){e.Handled=true;await Run(Prompt.Text);}}
        void Note(string label,string value,JArray results=null){
            if(recordingVoiceReply&&label!="You")voiceReply=SpokenResponse(value,results);
            if(label=="You" || log.Count>0){
                log.Add(new {role=label=="You"?"user":"assistant",content=value,model=label=="You"?null:label,results});
            }
            Welcome.Visibility=Visibility.Collapsed;
            bool user=label=="You";
            var box=new StackPanel {Margin=new Thickness(0,3,0,3)};

            box.Children.Add(new TextBlock{Text=label,FontWeight=FontWeights.SemiBold,Foreground=Brush("TextMuted"),FontSize=12});
            if(!user)box.Children.Add(ChatOutput.Render(value));else{var message=new TextBlock{Margin=new Thickness(0,4,0,0),TextWrapping=TextWrapping.Wrap,FontSize=15,Foreground=Brush("TextPrimary")};ColorEmoji.Inlines(message.Inlines,value);box.Children.Add(message);}
            var bubble=new Border{Child=box,HorizontalAlignment=user?HorizontalAlignment.Right:HorizontalAlignment.Left,Background=user?Brush("Surface"):Brushes.Transparent,CornerRadius=new CornerRadius(18,18,user?4:18,18),Padding=new Thickness(14,7,14,7),Margin=new Thickness(0,4,0,6)};
            Transcript.Children.Add(bubble);if(results!=null)RenderResults(results);Appear(bubble);Scroll.ScrollToEnd();
        }
        internal static SolidColorBrush Brush(string color)=>ThemePalette.Brush(color);
        async Task<string> ReplyWithModel(List<(string role,string text)> history,string provider,bool spoken=false,string deviceContext=null){
            var label=Network.ModelName(state,provider);
            var text=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=15,Foreground=Brush("TextPrimary"),Margin=new Thickness(14,0,14,6)};
            var title=new TextBlock{Text=label,FontWeight=FontWeights.SemiBold,Foreground=Brush("TextMuted"),FontSize=12,Margin=new Thickness(14,4,14,4)};
            var preview=new StackPanel();preview.Children.Add(title);preview.Children.Add(text);
            Transcript.Children.Add(preview);
            var buffer=new System.Text.StringBuilder();
            var clock=System.Diagnostics.Stopwatch.StartNew();
            string answer;
            try{
                answer=await Network.Chat(state,history,token=>{
                    buffer.Append(token);
                    if(clock.ElapsedMilliseconds<70&&text.Text.Length!=0)return;
                    text.Text=buffer.ToString();clock.Restart();Scroll.ScrollToEnd();
                },subjectId:chatSubjectId,parentChatId:chatParentId,spoken:spoken,provider:provider,deviceContext:deviceContext);
            }finally{Transcript.Children.Remove(preview);}
            Note(label,answer);
            return answer;
        }
        async Task<bool> TryRunAction(string normalized,string input)
        {
            if(await WindowRequest(normalized))return true;
            if(await WindowsInsight(normalized))return true;
            if(await BluetoothRequest(normalized))return true;
            var native=await NativeCommand(normalized);if(native!=null){Note("CAI",native);return true;}
            if(input.StartsWith("remember that ",StringComparison.OrdinalIgnoreCase)){
                var preference=input.Substring(14).Trim();
                Note("CAI",ProfileMemory.Remember(state,preference)?"Saved to About me.":"Edit your saved preferences in Profile.");
                return true;
            }
            if(Device.Match(input,@"^(?:search(?: for)? (?:images?|pictures?)|(?:show|find|get)(?: me)? (?:images?|pictures?|photos?))(?: of| for)?\s+(.+)$",out var pictureQuery)){await WebResults(pictureQuery,true);return true;}
            if(Device.Match(input,@"^(?:search (?:the )?(?:web|internet)(?: for)?|look up online|google)\s+(.+)$",out var webQuery)){
                await WebResults(webQuery);return true;
            }
            if(DesktopTools.Appearance(input,out bool light)){RequireControls();Note("CAI",await Task.Run(()=>DesktopTools.SetAppearance(light)));return true;}
            var localAnswer=await LocalCapability(input);if(localAnswer!=null){Note("CAI",localAnswer);return true;}
            if(await RunDocumentShortcut(input))return true;
            if(await EditorRequest(input))return true;
            if(await HandleDocuments(input,false))return true;
            if(CanUseWebForAnswer(normalized))return false;
            string target,answer;
            if(Device.Match(input,@"^(?:find|search(?: for)?|look for|locate)\s+(?:(?:files?|folders?)(?: named| called)?\s+)?(.+)$",out target)){
                if(!state.AllowSearch)throw new InvalidOperationException("Enable file search in Settings.");
                var explicitFolder=System.Text.RegularExpressions.Regex.IsMatch(target,@"\s+in\s+(?:[A-Za-z]:|~\\)",System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                var results=explicitFolder?new JArray((await Task.Run(()=>Device.Search(target))).Select(path=>new JObject{["kind"]="file",["path"]=path})): (JArray)await SearchWorker("search",target);
                if(!explicitFolder)foreach(var app in (await Task.Run(()=>Device.SearchApps(target))).AsEnumerable().Reverse())results.AddFirst(app);
                Note("CAI",results.Count==0?"No indexed matches. Choose a folder or This PC in Search settings.":"### Search results\n"+results.Count+" matching items",results);
                return true;
            }
            if(Device.Match(input,@"^(?:bring|pull) up\s+(.+?)(?:\s+for me)?$",out target)){RequireControls();answer=await Task.Run(()=>Device.Open(target));}
            else if(Device.Match(input,@"^(?:open|launch|start|show me|go to)\s+(?:the\s+)?(.+)$",out target)) {RequireControls();answer=await Task.Run(()=>Device.Open(target));}
            else if(Device.Match(input,@"^(?:create|make|new)\s+(?:a\s+)?(?:new\s+)?(folder|file)\s+(?:(?:named|called)\s+)?(.+)$",out _)){
                var m=System.Text.RegularExpressions.Regex.Match(input,@"\b(folder|file)\s+(?:(?:named|called)\s+)?(.+)$",System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                RequireDocuments();answer=Device.Create(m.Groups[1].Value.ToLowerInvariant(),m.Groups[2].Value);
            }else if(Device.Match(input,@"^(?:delete|remove|recycle)\s+(?:(?:the\s+)?(?:file|folder)\s+)?(.+)$",out target)){
                RequireDocuments();var path=Device.Resolve(target);
                if(!File.Exists(path)&&!Directory.Exists(path))answer="Path not found: "+path;
                else if(CaiDialog.Confirm(this,"Move to Recycle Bin","Move this item and any contents to the Recycle Bin?\n\n"+path,"Move to Recycle Bin","Delete",destructive:true)){Device.Recycle(path);answer="Moved to Recycle Bin: "+path;}else answer="Cancelled.";
            }else if(Device.Match(input,@"^(mute|toggle mute|volume up|volume down|increase volume|decrease volume|louder|quieter)(?: volume)?$",out target)){RequireControls();answer=Device.Volume(target.ToLowerInvariant());}
            else return false;
            Note("CAI",answer);
            return true;
        }

        async Task Run(string raw,string resolved=null,bool fromVoice=false){
            if(busy||string.IsNullOrWhiteSpace(raw))return;
            if(!fromVoice)StopVoice();
            recordingVoiceReply=fromVoice;
            if(fromVoice)voiceReply=null;
            bool modelResponded=false;
            ChatPage();busy=true;Thinking.Visibility=fromVoice?Visibility.Collapsed:Visibility.Visible;SendButton.IsEnabled=false;
            if(!fromVoice)Prompt.Clear();
            if(state.Mode=="Island")Layout("Sidebar");
            string normalized=Device.Normalize(raw);
            if(fromVoice)normalized=System.Text.RegularExpressions.Regex.Replace(normalized,@"^(?:and (?:then )?|now )","",System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            Note("You",raw);Network.Usage="";
            try{
                ProfileMemory.Track(state,raw);
                if(await HandleAgentChat(normalized,raw))return;
                var naturalReply=fromVoice&&Network.Effective(state)=="Local"?OfflineVoiceReply(normalized):null;
                if(naturalReply!=null){Note("CAI",naturalReply);return;}
                if(compression!=null&&CompressionSize.TryParse(normalized,out var targetBytes)){
                    await CompleteCompression(compression,targetBytes);
                    return;
                }
                if(TryOpenBatchAction(normalized))return;
                if(resolved!=null&&await TryRunAction(resolved,resolved))return;
                if(await TryRunAction(normalized,OfflineIntent.Interpret(normalized)))return;
                if(!privateChat&&CanUseWebForAnswer(normalized)){
                    await AnswerFromWeb(raw);
                    return;
                }
                await WaitForModelDiscovery();
                if(IntentRouter.MightBeDeviceRequest(normalized)){
                    var plan=await IntentRouter.Interpret(state,raw,localOnly:privateChat);
                    if(plan.command!=null&&await TryRunAction(plan.command,plan.command))return;
                }
                if(await HandleDocuments(normalized,true))return;
                var provider=Network.Effective(state,raw,localOnly:privateChat);
                if(provider=="Local"||normalized.Equals("help",StringComparison.OrdinalIgnoreCase)){
                    Note("CAI","Try “list open windows”, “describe each window”, “switch to Calculator”, or “set volume to 40%”. In Models, choose **Set up offline AI** for general conversation.");
                }else{
                    turns.Add(("user",raw));string answer;
                    try{answer=await ReplyWithModel(turns,provider,fromVoice,deviceContext:recentWindowEvidence);}catch{turns.RemoveAt(turns.Count-1);throw;}
                    turns.Add(("assistant",answer));modelResponded=true;
                }
            }catch(Exception ex){Note("CAI",ex.GetBaseException().Message);}
            finally
            {
                recordingVoiceReply=false;
                if(fromVoice&&!modelResponded&&!string.IsNullOrWhiteSpace(voiceReply)){
                    turns.Add(("user",raw));turns.Add(("assistant",voiceReply));
                }
                if(turns.Count>24)turns.RemoveRange(0,turns.Count-24);
                busy=false;
                if(!closing)
                {
                    if(Network.Usage!=""){chatUsage=Network.Usage;UpdateUsage();}
                    try{SaveHistory();}catch(IOException ex){Note("Storage",ex.Message);}
                    Thinking.Visibility=Visibility.Collapsed;SendButton.IsEnabled=true;
                    if(!VoiceInProgress)Prompt.Focus();
                }
            }
        }
    }
}


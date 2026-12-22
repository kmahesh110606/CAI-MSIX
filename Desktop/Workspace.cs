using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Newtonsoft.Json.Linq;

namespace CaiDesktop {
    internal class Conversation {public string Id,Title,SubjectId,ParentChatId,Usage;public DateTime Updated;public JArray Messages;public bool Pinned,LocalOnly;public int SyncedTurns;}
    internal class Routine {public string Name,App,Kind="Launch app",SubjectId="",LastFile="";public int Minutes;public bool AutoInterval;public DateTime Next;public bool Enabled;public string Status;}
    internal class WorkspaceData {
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public string About;
        public string ActiveSubject="";
        public bool TrackAboutMe=true;
        public List<Subject> Subjects=new List<Subject>();
        public List<Conversation> History=new List<Conversation>();
        public List<Routine> Agents=new List<Routine>();
        public List<WorkspaceAgentRun> AgentRuns=new List<WorkspaceAgentRun>();
        [Newtonsoft.Json.JsonProperty("Workflows",NullValueHandling=Newtonsoft.Json.NullValueHandling.Ignore)]
        public JArray LegacyWorkflows { get; set; }
        public string DeviceId, DeviceKey;
        public List<string> DeletedChats=new List<string>();
    }
    public partial class Desk {
        string chatId=Guid.NewGuid().ToString(),chatSubjectId="",chatParentId="",page;
        readonly DispatcherTimer agentClock=new DispatcherTimer{Interval=TimeSpan.FromSeconds(10)};
        static readonly string[] Catalog={"gemma3:270m","gemma3:1b","gemma3:4b","qwen3:4b-instruct"};
        bool pulling,agentRunning;
        Task modelDiscovery=Task.CompletedTask;
        async Task DiscoverModels(){
            try{await Network.RefreshModels();}
            catch(Exception error){System.Diagnostics.Trace.TraceWarning("CAI model discovery: {0}",error.GetBaseException().Message);}
        }
        Task WaitForModelDiscovery()=>modelDiscovery;
        void InitWorkspace(){
            InitDeviceServices();
            agentClock.Tick+=async(s,e)=>await TickAgents();agentClock.Start();
            Prompt.PreviewKeyDown+=(s,e)=>{
                if(e.Key==Key.V && (Keyboard.Modifiers & ModifierKeys.Control)!=0){
                    try{
                        if(!state.AllowDocuments)return;
                        if(Clipboard.ContainsFileDropList()){AttachDroppedFiles(Clipboard.GetFileDropList().Cast<string>());e.Handled=true;}
                        else if(Clipboard.ContainsImage()){var img=Clipboard.GetImage();var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(img));
                            var path=PastePath(".png");using(var stream=File.Create(path))enc.Save(stream);Attach(path);e.Handled=true;}
                        else if(Clipboard.ContainsText() && (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)||Clipboard.GetText().Contains("\n")||Clipboard.GetText().Length>180)){
                            PasteText();e.Handled=true;}
                    }catch(Exception ex){Note("Clipboard",ex.Message);}
                }
            };
            Loaded+=async(s,e)=>{
                modelDiscovery=DiscoverModels();await modelDiscovery;if(closing)return;EngineLabel();
                if(page=="Models")ModelsPage();
                var discover=new DispatcherTimer{Interval=TimeSpan.FromSeconds(25)};
                bool refreshing=false;
                discover.Tick+=async(a,b)=>{if(refreshing)return;refreshing=true;
                    try{var before=string.Join(",",Network.Installed);var available=Network.RuntimeAvailable;modelDiscovery=DiscoverModels();await modelDiscovery;if(closing)return;EngineLabel();
                        if(page=="Models" && !pulling && (before!=string.Join(",",Network.Installed)||available!=Network.RuntimeAvailable))ModelsPage();}
                    finally{refreshing=false;}
                };
                discover.Start();Closed+=(a,b)=>discover.Stop();
            };
        }
        static string PastePath(string ext){
            var dir=Path.Combine(Path.GetTempPath(),"CAI clipboard");Directory.CreateDirectory(dir);
            return Path.Combine(dir,"Paste "+Guid.NewGuid().ToString("N").Substring(0,10)+ext);
        }
        void PasteText(){if(!state.AllowDocuments)return;var path=PastePath(".txt");File.WriteAllText(path,Clipboard.GetText());Attach(path);}
        void PasteMenu(object sender,RoutedEventArgs e){
            var menu=new ContextMenu();
            var files=new MenuItem{Header="Attach files"};files.Click+=(a,b)=>PickFiles(false);menu.Items.Add(files);
            var clip=new MenuItem{Header="Attach clipboard text",IsEnabled=Clipboard.ContainsText()};
            clip.Click+=(a,b)=>PasteText();menu.Items.Add(clip);menu.PlacementTarget=(Button)sender;menu.IsOpen=true;
        }
        void Theme()
        {
            ThemePalette.Apply(state.Theme);
            Glass();
            SyncWidgetState();
        }
        void SaveHistory(){
            if(log.Count==0||!state.KeepHistory)return;
            var messages=JArray.FromObject(log);var history=state.Space.History;
            var entry=history.FirstOrDefault(item=>item.Id==chatId);
            if(entry==null){
                string title=(string)messages[0]["content"]??"Conversation";
                entry=new Conversation{Id=chatId,Title=title.Substring(0,Math.Min(title.Length,72))};
            }
            entry.SubjectId=chatSubjectId;entry.ParentChatId=chatParentId;entry.Usage=chatUsage;entry.Updated=DateTime.Now;entry.Messages=messages;entry.LocalOnly|=privateChat;
            SaveSubjectChat(entry);
            history.Remove(entry);
            history.Insert(0,entry);
            var subject=FindSubject(state,entry.SubjectId);
            if(subject!=null)subject.LastChatId=entry.Id;
            var parents=new HashSet<string>(history.Where(item=>!string.IsNullOrEmpty(item.ParentChatId)).Select(item=>item.ParentChatId));
            if(!HostedService.HasSession(state))foreach(var expired in history.Where(item=>!item.Pinned&&!parents.Contains(item.Id)).Skip(100).ToArray())history.Remove(expired);
            state.Save();RefreshPinnedChats();UpdateChatScope();_ = RunDeviceServices();
        }
        void RestoreComposer(){
            if(ComposerHost.Parent==ContentArea)return;
            if(Prompt.IsKeyboardFocusWithin)Keyboard.ClearFocus();
            (ComposerHost.Parent as Panel)?.Children.Remove(ComposerHost);ContentArea.Children.Add(ComposerHost);
            Composer.Margin=new Thickness(16,6,16,18);
        }
        void Page(string name){
            StopVoice();RestoreComposer();ChatScopeBar.Visibility=Visibility.Collapsed;
            page=name;SyncWidgetState();SelectNav(name);RefreshPinnedChats();SettingsFields.Children.Clear();SettingsPage.Visibility=Visibility.Visible;
            Scroll.Visibility=Welcome.Visibility=Composer.Visibility=Visibility.Collapsed;
            SettingsPage.ScrollToTop();Heading(name=="Home"?"Workspace":name,32);Appear(SettingsPage);
        }
        void Heading(string title,int size=17){SettingsFields.Children.Add(new TextBlock{Text=title,FontSize=size,FontFamily=new FontFamily(size>=17?"Georgia":"Segoe UI"),FontWeight=FontWeights.Normal,FontStyle=size>=28?FontStyles.Italic:FontStyles.Normal,Foreground=size>=28?Brush("TextAccent"):Brush("TextPrimary"),Margin=new Thickness(0,12,0,7)});}
        void Line(string value){SettingsFields.Children.Add(new TextBlock{Text=value,Foreground=Brush("TextMuted"),Margin=new Thickness(0,2,0,8)});}
        void Link(string title,Action act,string icon=null){var b=new Button{Content=icon==null?(object)title:FluentIcons.Labeled(icon,title),Background=Brushes.Transparent,HorizontalContentAlignment=HorizontalAlignment.Left};System.Windows.Automation.AutomationProperties.SetName(b,title);b.Click+=(s,e)=>act();SettingsFields.Children.Add(b);}
        void HomePage(){
            if(page!="Home"&&(!string.IsNullOrEmpty(chatSubjectId)||log.Count>0))ResetChat();
            Placeholder.Text="Ask CAI anything…";
            RenderDashboard();
        }
        void OpenConversation(Conversation conversation){
            if(busy)return;
            var owner=FindSubject(state,conversation.SubjectId)?.Id??"";
            state.Space.ActiveSubject=owner;
            RememberWorkspaceChat(conversation);
            Restore(conversation.Messages,owner,conversation.ParentChatId);chatId=conversation.Id;privateChat=conversation.LocalOnly;chatUsage=conversation.Usage;UpdateUsage();turns.Clear();
            foreach(var entry in conversation.Messages.Skip(Math.Max(0,conversation.Messages.Count-24)))
                turns.Add(((string)entry["role"],(string)entry["content"]));
            ChatPage();
        }
        void DeleteLocalConversation(Conversation conversation,Action refresh){
            if(busy)return;
            var message = $"Delete “{conversation.Title}”"+(HostedService.HasSession(state)&&state.SyncHistory&&!conversation.LocalOnly?" from your synced devices?":" from this PC?");
            if (TranscriptPath(state,conversation,conversation.SubjectId) != null)
                message = $"Delete “{conversation.Title}” and its workspace transcript from this PC?";
            if (!CaiDialog.Confirm(this,"Delete conversation",message,"Delete","Delete",destructive:true)) return;
            try{RemoveLocalConversation(conversation);refresh();_ = RunDeviceServices();}
            catch(Exception ex){CaiDialog.Notify(this,"Delete conversation",ex.GetBaseException().Message,error:true);}
        }
        void ClearLocalHistory(Action refresh){
            if(busy||state.Space.History.Count==0)return;
            var scope=HostedService.HasSession(state)&&state.SyncHistory?"this PC and synced devices":"this PC";
            if(!CaiDialog.Confirm(this,"Clear history","Delete all listed conversations and their workspace transcripts from "+scope+"?","Clear history","Delete",destructive:true))return;
            try{RemoveLocalConversations(state.Space.History.ToArray());refresh();_ = RunDeviceServices();}
            catch(Exception ex){CaiDialog.Notify(this,"Clear history",ex.GetBaseException().Message,error:true);}
        }
        void RemoveLocalConversation(Conversation conversation)=>RemoveLocalConversations(new[]{conversation});
        void RemoveLocalConversations(IEnumerable<Conversation> conversations,bool syncDelete=true){
            var history=state.Space.History;
            var deleted=state.Space.DeletedChats;
            var oldDeleted=deleted.ToArray();
            var before=history.ToArray();
            var remove=new HashSet<Conversation>(conversations.Where(history.Contains));
            if(remove.Count==0)return;
            var transcripts=new List<(string path,string staged)>();
            try{
                foreach(var conversation in remove){
                    var path=TranscriptPath(state,conversation,conversation.SubjectId);
                    if(path==null||!File.Exists(path))continue;
                    var staged=path+"."+Guid.NewGuid().ToString("N")+".deleting";
                    File.Move(path,staged);transcripts.Add((path,staged));
                }
                history.RemoveAll(remove.Contains);
                if(syncDelete&&HostedService.HasSession(state)&&state.SyncHistory)
                    deleted.AddRange(remove.Where(item=>!item.LocalOnly&&Guid.TryParse(item.Id,out _)).Select(item=>item.Id));
                state.Save();
            }catch{
                history.Clear();history.AddRange(before);
                deleted.Clear();deleted.AddRange(oldDeleted);
                foreach(var transcript in transcripts)File.Move(transcript.staged,transcript.path);
                throw;
            }
            if(remove.Any(c=>c.Id==chatId))ResetChat();
            RefreshPinnedChats();
            foreach(var transcript in transcripts)File.Delete(transcript.staged);
        }
        void HistoryRows(int n,IEnumerable<Conversation> source=null,Action refresh=null,Panel target=null,bool threaded=false){
            target=target??SettingsFields;
            var items=(source??state.Space.History).ToArray();
            var rows=threaded?ChatTree(items):items.Select(chat=>(Chat:chat,Depth:0));
            foreach(var item in rows.Take(n)){
                var conversation=item.Chat;
                var content=new DockPanel{LastChildFill=true};
                var date=new TextBlock{Text=conversation.Updated.ToString("MMM d"),Foreground=Brush("TextMuted"),FontSize=11,Margin=new Thickness(10,0,0,0),VerticalAlignment=VerticalAlignment.Center};
                DockPanel.SetDock(date,Dock.Right);content.Children.Add(date);
                var icon=FluentIcons.Create(conversation.Pinned?"Pin":"Chat",15,Brush(conversation.Pinned?"TextAccent":"IconNeutral"));
                icon.VerticalAlignment=VerticalAlignment.Center;icon.Margin=new Thickness(0,0,11,0);content.Children.Add(icon);
                var copy=new StackPanel();
                copy.Children.Add(new TextBlock{Text=conversation.Title,FontSize=14,TextWrapping=TextWrapping.NoWrap,TextTrimming=TextTrimming.CharacterEllipsis});
                var parent=state.Space.History.FirstOrDefault(chat=>chat.Id==conversation.ParentChatId);
                var detail=threaded?(parent==null?"":"Subchat of "+parent.Title):SubjectLabel(state,conversation.SubjectId);
                if(!threaded&&parent!=null)detail+=" · Subchat of "+parent.Title;
                if(detail.Length>0)copy.Children.Add(new TextBlock{Text=detail,FontSize=11,Foreground=Brush("TextMuted"),TextWrapping=TextWrapping.NoWrap,TextTrimming=TextTrimming.CharacterEllipsis});
                content.Children.Add(copy);
                var button=new Button{Content=content,HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new Thickness(9,8,9,8),Margin=new Thickness(0)};
                System.Windows.Automation.AutomationProperties.SetName(button,conversation.Title);
                button.Click+=(s,e)=>OpenConversation(conversation);
                var row=new DockPanel{Margin=new Thickness(Math.Min(item.Depth,4)*14,2,0,2)};
                var delete=Glyph("Delete","Delete "+conversation.Title,()=>DeleteLocalConversation(conversation,refresh??(()=>{})));
                DockPanel.SetDock(delete,Dock.Right);row.Children.Add(delete);
                var pin=Glyph("Pin",(conversation.Pinned?"Unpin ":"Pin ")+conversation.Title,()=>ToggleChatPin(conversation,refresh));
                DockPanel.SetDock(pin,Dock.Right);row.Children.Add(pin);
                Button move=null;
                move=Glyph("Folder","Move "+conversation.Title+" to a workspace",()=>MoveChatMenu(move,conversation,refresh));
                DockPanel.SetDock(move,Dock.Right);row.Children.Add(move);
                row.Children.Add(button);target.Children.Add(row);
            }
            if(items.Length==0)target.Children.Add(new TextBlock{Text="No conversations here yet.",Foreground=Brush("TextMuted"),Margin=new Thickness(6,9,6,8)});
        }
        void HistoryPage(){
            Page("History");
            var search=Field("Filter conversations");
            search.Padding=new Thickness(39,8,12,8);
            var searchBar=new Grid();searchBar.Children.Add(search);
            var icon=FluentIcons.Create("Search",16,Brush("IconNeutral"));
            icon.HorizontalAlignment=HorizontalAlignment.Left;icon.VerticalAlignment=VerticalAlignment.Center;
            icon.Margin=new Thickness(13,0,0,0);icon.IsHitTestVisible=false;searchBar.Children.Add(icon);
            var tools=new DockPanel{Margin=new Thickness(0,2,0,6)};
            var clear=new Button{Content=FluentIcons.Labeled("Delete","Clear history"),ToolTip="Delete all conversations listed on this PC",Margin=new Thickness(8,0,0,0),IsEnabled=state.Space.History.Count>0};
            System.Windows.Automation.AutomationProperties.SetName(clear,"Clear history");
            DockPanel.SetDock(clear,Dock.Right);tools.Children.Add(clear);tools.Children.Add(searchBar);
            SettingsFields.Children.Add(tools);
            void Render(){
                clear.IsEnabled=state.Space.History.Count>0&&!busy;
                while(SettingsFields.Children.Count>2)SettingsFields.Children.RemoveAt(2);
                var matches=state.Space.History.Where(c=>c.Title.IndexOf(search.Text,StringComparison.OrdinalIgnoreCase)>=0 || c.Messages.Any(m=>((string)m["content"]??"").IndexOf(search.Text,StringComparison.OrdinalIgnoreCase)>=0)).ToList();
                if(matches.Count==0){Line(search.Text==""?"Your conversations will appear here.":"No matching conversations.");return;}
                foreach(var group in matches.GroupBy(c=>c.Updated.Date==DateTime.Today?"Today":c.Updated.Date==DateTime.Today.AddDays(-1)?"Yesterday":c.Updated.ToString("MMMM yyyy"))){
                    Heading(group.Key);HistoryRows(100,group,Render);
                }
            }
            clear.Click+=(s,e)=>ClearLocalHistory(Render);search.TextChanged+=(s,e)=>Render();Render();
        }
        void ProfilePage(){
            Page("Profile");Setting("CAI account",HostedService.HasSession(state)?state.Email:"Local workspace","Manage",()=>{Account(null,null);ProfilePage();});
            Heading("About me");
            Line("Your profile is a Markdown file on this PC. Your selected chat model can use it to personalize replies.");
            var track=new CheckBox{Content="Remember preferences I state in chat",IsChecked=state.Space.TrackAboutMe,Margin=new Thickness(4,4,4,12)};
            track.Checked+=(s,e)=>{state.Space.TrackAboutMe=true;state.Save();};
            track.Unchecked+=(s,e)=>{state.Space.TrackAboutMe=false;state.Save();};
            SettingsFields.Children.Add(track);
            string original;
            try{original=ProfileMemory.Read(state);}
            catch(Exception ex) when(ex is IOException||ex is UnauthorizedAccessException){Line(ex.Message);return;}
            var box=Field("About me Markdown",original,true);
            box.MinHeight=140;box.MaxLength=Math.Max(ProfileMemory.EditorLimit,original.Length);
            box.FontFamily=new FontFamily("Consolas");box.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
            InputHints.SetPlaceholder(box,"Write Markdown or say ‘remember that …’ in chat.");SettingsFields.Children.Add(box);
            var actions=new WrapPanel{Margin=new Thickness(0,4,0,0)};
            var status=new TextBlock{Foreground=Brush("TextSecondary"),Margin=new Thickness(4,6,0,4)};
            void ProfileAction(string label,Action action,bool enabled=true,string icon=null){
                var button=new Button{Content=icon==null?(object)label:FluentIcons.Labeled(icon,label),IsEnabled=enabled};
                System.Windows.Automation.AutomationProperties.SetName(button,label);
                button.Click+=(s,e)=>{try{action();}catch(Exception ex){status.Text=ex.GetBaseException().Message;}};
                actions.Children.Add(button);
            }
            var profileFile=ProfileMemory.Location(state);
            ProfileAction("Save About me",()=>{
                if(ProfileMemory.Read(state)!=original){status.Text="About me changed on disk. Reopen Profile to reload it.";return;}
                ProfileMemory.Save(state,box.Text);ProfilePage();
            });
            ProfileAction("Open Markdown file",()=>Device.Launch(profileFile),File.Exists(profileFile));
            ProfileAction("Delete About me file",()=>{ProfileMemory.Delete(state);ProfilePage();},File.Exists(profileFile)||original.Length>0,icon:"Delete");
            SettingsFields.Children.Add(actions);
            SettingsFields.Children.Add(status);
        }
        async Task TickAgents(){
            if(agentRunning)return;agentRunning=true;
            var owner=state.Space;
            try
            {
                foreach(var agent in owner.Agents.Where(a=>a.Enabled&&a.Next<=DateTime.UtcNow).ToArray())
                {
                    if(state.Space!=owner)break;
                    agent.Next=DateTime.UtcNow.AddMinutes(agent.Minutes);state.Save();
                    var oldReport=agent.LastFile;
                    bool failed=false;
                    try { agent.Status=await ExecuteRoutine(agent); }
                    catch(Exception error) { agent.Status=error.GetBaseException().Message;failed=true; }
                    if(!string.IsNullOrEmpty(agent.SubjectId)&&agent.Status!="Paused.")
                    {
                        owner.AgentRuns.Insert(0,new WorkspaceAgentRun { SubjectId=agent.SubjectId, Name=agent.Name??agent.App,
                            Status=agent.Status, ReportPath=oldReport==agent.LastFile?null:agent.LastFile,
                            CompletedUtc=DateTime.UtcNow, Failed=failed });
                        if(owner.AgentRuns.Count>500)owner.AgentRuns.RemoveRange(500,owner.AgentRuns.Count-500);
                    }
                    if(!failed&&agent.AutoInterval&&state.Space==owner&&agent.Enabled&&owner.Agents.Contains(agent))
                    {agent.Minutes=await DecideInterval(agent);agent.Next=DateTime.UtcNow.AddMinutes(agent.Minutes);}
                    state.Save();
                }
            }
            finally{agentRunning=false;}
        }
        async Task<int> DecideInterval(Routine routine){
            var model=Network.Preferred;if(model==null)return routine.Kind=="Workspace briefing"?1440:60;
            try{var answer=await Network.LocalChat(model,new{model,stream=false,format=new{type="object",properties=new{minutes=new{type="integer",minimum=1,maximum=43200}},required=new[]{"minutes"}},options=new{temperature=0,num_predict=32,num_thread=4},messages=new[]{new{role="system",content="Choose the next interval in minutes for this personal scheduled job. Honor timing words. Avoid frequent repeats unless requested. Return JSON."},new{role="user",content=routine.Name+" / "+routine.Kind+" / "+routine.App}}});
                var result=JObject.Parse((string)answer.SelectToken("message.content")??"{}");return Math.Min(43200,Math.Max(1,(int?)result["minutes"]??60));
            }catch(Exception){return Math.Max(1,routine.Minutes);}
        }
        async Task<string> ExecuteRoutine(Routine routine){
            var account=state.Email;var owner=state.Space;
            if((routine.Kind??"Launch app")=="Launch app"){RequireControls();return await Task.Run(()=>Device.Open(routine.App));}
            if(routine.Kind=="Desktop action"){
                RequireControls();
                async Task<string> Execute(string command){
                    var native=await NativeCommand(command);if(native!=null)return native;
                    if(DesktopTools.Appearance(command,out var light))return DesktopTools.SetAppearance(light);
                    if(Device.Match(command,@"^(?:open|launch|start)\s+(.+)$",out var target))return Device.Open(target);
                    if(Device.Match(command,@"^(volume up|volume down|mute)$",out var volume))return Device.Volume(volume);
                    return await LocalCapability(command);
                }
                var answer=await Execute(OfflineIntent.Interpret(Device.Normalize(routine.App)));
                if(answer!=null)return answer;
                var plan=await IntentRouter.Interpret(state,routine.App,localOnly:true);
                if(state.Email!=account||!routine.Enabled||!owner.Agents.Contains(routine))return "Paused.";
                if(new[]{"open_app","light","dark","volume_up","volume_down","mute","unmute"}.Contains(plan.id)){
                    RequireControls();answer=await Execute(plan.command);
                }
                return answer??"No supported desktop action matched these instructions.";
            }
            RequireDocuments();string report;
            var subject=owner.Subjects.FirstOrDefault(x=>x.Id==routine.SubjectId);
            if(routine.Kind=="Saved search"){
                if(!state.AllowSearch)return "File search permission is off.";
                var hits=await SearchWorker("search",routine.App);
                report=string.Join("\n",hits.Select(hit=>"- "+(string)hit["path"]));if(report=="")report="No matching items.";
            }else{
                var model=Network.Preferred;if(model==null)return "Install a local model to run this agent.";
                if(subject==null)return "Choose a workspace for this briefing.";
                var context=await Task.Run(()=>SubjectContext(state,routine.App,subject.Id));
                if(state.Email!=account||!routine.Enabled||!state.AllowDocuments)return "Paused.";
                var response=await Network.LocalChat(model,new{model,stream=false,think=false,options=new{num_ctx=Network.ContextWindow,num_predict=420,num_thread=4},messages=new[]{new{role="system",content="Write a concise personal briefing using the supplied workspace material. Cite reference filenames when available."},new{role="user",content=routine.App+"\n\n"+context}}});
                report=(string)response.SelectToken("message.content")??"";
            }
            if(state.Email!=account||!routine.Enabled||!owner.Agents.Contains(routine)||!state.AllowDocuments||routine.Kind=="Saved search"&&!state.AllowSearch)return "Paused.";
            var dir=subject==null?Path.Combine(DataDir,"Agent reports",Hash(account??"")):Path.Combine(SubjectPath(state,subject),"reports");
            Directory.CreateDirectory(dir);var path=Path.Combine(dir,DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss")+" "+Guid.NewGuid().ToString("N").Substring(0,6)+".md");
            AtomicText(path,"# "+routine.App+"\n\n"+report);routine.LastFile=path;return "Saved "+DateTime.Now.ToShortTimeString();
        }
        void AgentPage(){
            Page("Agents");Link("Describe a task",()=>{if(!busy){ResetChat(CurrentSubject?.Id);ChatPage();Draft("Agent: ");}},"Bot");
            foreach(var a in state.Space.Agents.ToArray()){
                Setting(a.Name??a.App,(a.Kind??"Launch app")+"  ·  "+(a.AutoInterval?"Auto · ":"")+"Every "+a.Minutes+" min\n"+a.App+"   ·   "+(a.Status??"Scheduled"),a.Enabled?"Pause":"Resume",()=>{a.Enabled=!a.Enabled;a.Next=DateTime.UtcNow.AddMinutes(a.Minutes);state.Save();AgentPage();});
                if(state.AllowDocuments&&File.Exists(a.LastFile))Link("Open latest report",()=>Device.Launch(a.LastFile));
                Link("Remove "+(a.Name??a.App),()=>{state.Space.Agents.Remove(a);state.Save();AgentPage();},icon:"Delete");
            }
            Link("Schedule a task",NewAgentPage);
        }
        void NewAgentPage(){
            Page("Agents");SettingsFields.Children.Clear();Breadcrumb("Agents","New agent",AgentPage);
            Line("Name");var jobName=Field("Agent name");SettingsFields.Children.Add(jobName);
            var kind=new Button{Content=DropLabel("Launch app"),HorizontalAlignment=HorizontalAlignment.Left};SettingsFields.Children.Add(kind);
            var label=new TextBlock{Text="App name",Foreground=Brush("TextSecondary")};SettingsFields.Children.Add(label);
            string selected="Launch app";kind.Click+=(s,e)=>{var menu=new ContextMenu{PlacementTarget=kind};foreach(var job in new[]{"Launch app","Desktop action","Saved search","Workspace briefing"}){
                var item=new MenuItem{Header=job,IsChecked=job==selected};item.Click+=(a,b)=>{selected=job;kind.Content=DropLabel(job);label.Text=job=="Launch app"?"App name":job=="Saved search"?"File search query":job=="Desktop action"?"Command or instructions":"Briefing request · "+(CurrentSubject?.Name??"Select a workspace first");};menu.Items.Add(item);
            }menu.IsOpen=true;};
            var box=Field("Job request");SettingsFields.Children.Add(box);Line("Interval in minutes");
            var interval=Field("Interval in minutes","60");SettingsFields.Children.Add(interval);
            var auto=new System.Windows.Controls.Primitives.ToggleButton{Content="Automatic interval",Margin=new Thickness(2,8,2,8),HorizontalAlignment=HorizontalAlignment.Left,Style=(Style)FindResource("SwitchChoice")};auto.Checked+=(s,e)=>interval.IsEnabled=false;auto.Unchecked+=(s,e)=>interval.IsEnabled=true;SettingsFields.Children.Add(auto);bool creating=false;
            Link("Start agent",async()=>{if(creating)return;bool automatic=auto.IsChecked==true;int minutes=60;if((!automatic&&(!int.TryParse(interval.Text,out minutes)||minutes<1||minutes>43200))||string.IsNullOrWhiteSpace(box.Text)||string.IsNullOrWhiteSpace(jobName.Text)){Line("Enter a name, instructions and an interval from 1 to 43200 minutes.");return;}
                if(selected=="Workspace briefing"&&CurrentSubject==null){Line("Open a workspace first, then return here to schedule its briefing.");return;}
                creating=true;var owner=state.Space;var routine=new Routine{Name=jobName.Text.Trim(),App=box.Text.Trim(),Kind=selected,AutoInterval=automatic,SubjectId=CurrentSubject?.Id??"",Minutes=minutes,Enabled=true};
                try{if(automatic)routine.Minutes=await DecideInterval(routine);routine.Next=DateTime.UtcNow.AddMinutes(routine.Minutes);owner.Agents.Add(routine);state.Save();AgentPage();}catch(Exception ex){Line(ex.GetBaseException().Message);}finally{creating=false;}});
        }
        void ModelsPage()=>RenderModelStore();
        void Choose(string model){state.Selection=model;state.Save();EngineLabel();}
        void PickModel(object sender,RoutedEventArgs e){
            var menu=new ContextMenu();foreach(var model in new[]{"Auto","CAI AI"}.Concat(Network.Installed).Concat(new[]{"OpenAI","Gemini","Claude"})){
                var item=new MenuItem{Header=model,IsChecked=state.Selection==model};item.Click+=(a,b)=>Choose(model);menu.Items.Add(item);}
            menu.PlacementTarget=ModelChoice;menu.IsOpen=true;
        }
        const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
        bool AtLogon()=>Registry.GetValue(@"HKEY_CURRENT_USER\"+RunKey,"CAI Desktop",null)!=null;
        void ToggleLogon(){
            using(var key=Registry.CurrentUser.CreateSubKey(RunKey)){
                if(AtLogon())key.DeleteValue("CAI Desktop",false);
                else key.SetValue("CAI Desktop","\""+System.Reflection.Assembly.GetExecutingAssembly().Location+"\" --standby");
            }
            OpenSettings();
        }
        async void ToggleWidgets(){

            bool enable=!state.HideWidgets;
            try{
                int old=1;
                int desired=enable?0:state.PreviousWidgets;
                {
                    Device.Launch("ms-settings:taskbar");
                    await Task.Run(async()=>{
                        var prop=System.Windows.Automation.AutomationElement.AutomationIdProperty;
                        var control=new System.Windows.Automation.PropertyCondition(prop,"SystemSettings_DesktopTaskbar_Da_ToggleSwitch");
                        for(int i=0;i<24;i++){
                            foreach(System.Windows.Automation.AutomationElement window in System.Windows.Automation.AutomationElement.RootElement.FindAll(System.Windows.Automation.TreeScope.Children,System.Windows.Automation.Condition.TrueCondition)){
                                if(window.Current.ClassName!="ApplicationFrameWindow" && window.Current.Name!="Settings")continue;
                                var toggle=window.FindFirst(System.Windows.Automation.TreeScope.Descendants,control);
                                if(toggle==null)continue;
                                var pattern=(System.Windows.Automation.TogglePattern)toggle.GetCurrentPattern(System.Windows.Automation.TogglePattern.Pattern);
                                old=pattern.Current.ToggleState==System.Windows.Automation.ToggleState.On?1:0;
                                if(old!=desired)pattern.Toggle();
                                for(int j=0;j<20 && (pattern.Current.ToggleState==System.Windows.Automation.ToggleState.On)!=(desired==1);j++)await Task.Delay(100);
                                if((pattern.Current.ToggleState==System.Windows.Automation.ToggleState.On)!=(desired==1))throw new InvalidOperationException("Windows did not apply the Widgets setting.");
                                return;
                            }
                            await Task.Delay(250);
                        }
                        throw new InvalidOperationException("Open Taskbar settings and change the Widgets switch.");
                    });
                }
                if(enable)state.PreviousWidgets=old;state.HideWidgets=enable;state.WidgetsSlot=enable;state.Save();UpdateDocks(VoiceListening);
                Activate();OpenSettings();
            }catch(Exception ex){Line(ex.GetBaseException().Message);}
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Forms=System.Windows.Forms;

namespace CaiDesktop {
    public partial class Desk {
        Window finder;
        TextBox findInput;
        ListBox findResults;
        TextBlock findStatus;
        int queryVersion;
        DispatcherTimer debounce, refreshIndex;
        Process indexProcess;
        bool indexing;
        System.Threading.CancellationTokenSource refining;
        void CancelRefinement(){refining?.Cancel();refining=null;}
        async Task<string> RefineQuery(string query,System.Threading.CancellationToken token){
            var model=Network.Preferred;if(model==null)return null;
            await Task.Delay(580,token);
            var response=await Network.Post(Network.Runtime+"chat",new{
                model,stream=false,
                format=new{type="object",properties=new{query=new{type="string"}},required=new[]{"query"}},
                messages=new[]{new{role="system",content="Convert the user's file search to short filename or content keywords for a local index. Preserve names and significant nouns. Remove conversational filler. Keep filters pdf, document, folder, image, today, yesterday or last week when requested. Do not add synonyms, explanations or invented names. Return JSON with query."},new{role="user",content=query}},
                options=new{temperature=0,num_ctx=2048,num_predict=60,num_thread=4}
            },cancellation:token);
            return (string)JObject.Parse((string)response.SelectToken("message.content")??"{}")["query"];
        }
        CopilotShortcut keyFallback;
        string indexStatus="",shortcutStatus="",keyStatus="";
        internal static string DataDir=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CAI Desktop");
        internal static string Hash(string text){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-","").Substring(0,24);}
        string SearchDb=>Path.Combine(DataDir,"Search",Hash((state.SearchEntirePC?"ALL_FIXED_V1":Path.GetFullPath(state.SearchRoot).ToUpperInvariant())+"|"+state.IndexContents)+".sqlite");
        void InitializeSearch(){
            if(!state.KeyPreferenceSet&&state.CopilotAction=="Windows default"){state.CopilotAction="Quick search";state.KeyPreferenceSet=true;state.Save();}
            RegisterShortcuts();Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{if(!closing&&state.AllowSearch&&finder==null)PrepareFinder(true);}));_=Task.Run(()=>Device.SearchApps("Calculator"));
            refreshIndex=new DispatcherTimer{Interval=TimeSpan.FromMinutes(5)};
            refreshIndex.Tick+=async(s,e)=>await IndexFiles();refreshIndex.Start();
            _=IndexFiles();
        }
        void RegisterShortcuts(){
            var hwnd=new WindowInteropHelper(this).Handle;
            UnregisterHotKey(hwnd,2);UnregisterHotKey(hwnd,3);UnregisterHotKey(hwnd,4);shortcutStatus="";
            if(state.AllowSearch && !RegisterHotKey(hwnd,2,0x4003,state.SearchChord=="Ctrl + Alt + K"?0x4Bu:0x46u))shortcutStatus=state.SearchChord+" is in use. Open Quick search from the tray.";
            if(keyFallback==null)keyFallback=new CopilotShortcut(()=>Dispatcher.BeginInvoke(DispatcherPriority.Send,new Action(QueueCopilot)));keyFallback.Dispose();
            if(state.CopilotAction!="Windows default"){bool physical=RegisterHotKey(hwnd,3,0x400C,0x86),alternate=RegisterHotKey(hwnd,4,0x4008,0x43);bool mapped=keyFallback.Configure(true,true);keyStatus="Copilot chord "+(physical||mapped?"ready":"unavailable")+"  ·  Win + C "+(alternate||mapped?"ready":"reserved by Windows");}else keyStatus="Windows handles this key.";
        }
        bool keyPending;
        DateTime shortcutUntil;
        async void QueueCopilot(){
            if(keyPending||closing)return;
            keyPending=true;shortcutUntil=DateTime.UtcNow.AddMilliseconds(550);
            try{
                CopilotInvoke();
                for(int i=0;i<16&&finder!=null&&finder.IsVisible;i++){
                    if(!finder.IsActive)FocusFinder();
                    if(i>=3&&!CopilotShortcut.ModifiersHeld()&&finder.IsActive)break;
                    await Task.Delay(12);
                }
            }finally{keyPending=false;}
        }
        void CopilotInvoke(){
            if(state.CopilotAction=="Voice")StartVoice();
            else if(state.CopilotAction=="Sidebar")Layout("Sidebar");
            else OpenFinder();
        }
        void StopSearch(){
            keyFallback?.Dispose();refreshIndex?.Stop();finder?.Close();CancelIndex();
            var hwnd=new WindowInteropHelper(this).Handle;UnregisterHotKey(hwnd,2);UnregisterHotKey(hwnd,3);UnregisterHotKey(hwnd,4);
        }
        void CancelIndex(){try{if(indexProcess!=null&&!indexProcess.HasExited)indexProcess.Kill();}catch(InvalidOperationException){}}
        async Task<JToken> SearchWorker(string action,string query=""){
            var db=SearchDb;Directory.CreateDirectory(Path.GetDirectoryName(db));
            var python=Path.Combine(DataDir,@"pdf-runtime\Scripts\python.exe");
            var start=new ProcessStartInfo(File.Exists(python)?python:"python.exe","-I \""+Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"search_index.py")+"\""){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8};
            using(var proc=Process.Start(start)){
                if(action=="index")indexProcess=proc;
                try{
                    var output=proc.StandardOutput.ReadToEndAsync();var errors=proc.StandardError.ReadToEndAsync();
                    var roots=state.SearchEntirePC?DriveInfo.GetDrives().Where(d=>d.DriveType==DriveType.Fixed&&d.IsReady).Select(d=>d.RootDirectory.FullName).ToArray():new[]{state.SearchRoot};
                    var req=new{action,query,root=state.SearchRoot,roots,contents=state.IndexContents,db};
                    await proc.StandardInput.WriteLineAsync(JsonConvert.SerializeObject(req,new JsonSerializerSettings{StringEscapeHandling=StringEscapeHandling.EscapeNonAscii}));proc.StandardInput.Close();
                    string result=await output;await errors;
                    if(string.IsNullOrEmpty(result))throw new InvalidOperationException("The search index is unavailable. Check the folder in Search settings.");
                    return JObject.Parse(result)["result"];
                }finally{if(indexProcess==proc)indexProcess=null;}
            }
        }
        async Task IndexFiles(){
            if(!state.AllowSearch||indexing||closing)return;
            indexing=true;indexStatus="Updating index…";
            try{indexStatus=(int)(await SearchWorker("index"))+" items indexed";}
            catch(Exception ex){indexStatus=ex.GetBaseException().Message;}
            finally{indexing=false;if(finder!=null)await UpdateFinder();}
        }
        async Task ConfigureSearch(Action change){
            finder?.Close();var old=SearchDb;CancelIndex();
            while(indexing)await Task.Delay(25);
            change();state.Save();
            if(old!=SearchDb || !state.AllowSearch){
                foreach(var suffix in new[]{"","-wal","-shm"})try{File.Delete(old+suffix);}catch(IOException){}
            }
            RegisterShortcuts();_=IndexFiles();OpenSettings();
        }
        void ChooseFolder(){
            using(var picker=new Forms.FolderBrowserDialog{Description="Choose the folder CAI indexes",SelectedPath=state.SearchRoot})
                if(picker.ShowDialog()==Forms.DialogResult.OK){var selected=picker.SelectedPath;_=ConfigureSearch(()=>{state.SearchRoot=selected;state.SearchEntirePC=false;});}
        }
        void DismissFinder(){
            if(finder==null||!finder.IsVisible)return;
            queryVersion++;CancelRefinement();debounce?.Stop();
            findInput.Clear();debounce?.Stop();findResults.Items.Clear();finder.Hide();
        }
        int finderActivation;
        void OpenFinder(){finderActivation++;PrepareFinder(false);}
        void PrepareFinder(bool warm){
            if(!state.AllowSearch){Layout("Window");OpenSettings();return;}
            if(finder!=null){if(!warm){if(!finder.IsVisible)finder.Show();FocusFinder();_=UpdateFinder();}return;}
            var screen=Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea;
            var t=PresentationSource.FromVisual(this)?.CompositionTarget.TransformFromDevice??Matrix.Identity;
            var bounds=new Rect(t.Transform(new Point(screen.Left,screen.Top)),t.Transform(new Point(screen.Right,screen.Bottom)));
            var win=new Window{Title="CAI Quick Search",WindowStyle=WindowStyle.None,AllowsTransparency=true,Background=Brushes.Transparent,Foreground=Brush("TextPrimary"),Topmost=true,ShowInTaskbar=false,ResizeMode=ResizeMode.NoResize,SizeToContent=SizeToContent.Height,Width=Math.Min(bounds.Width,690),MaxHeight=bounds.Height*.75,Left=bounds.Left+(bounds.Width-Math.Min(bounds.Width,690))/2,Top=bounds.Top+bounds.Height*.19,FontFamily=new FontFamily("Segoe UI")};
            finder=win;
            var body=new StackPanel();
            findResults=new ListBox{Background=Brushes.Transparent,BorderThickness=new Thickness(0),Foreground=Brush("TextPrimary"),MaxHeight=Math.Min(340,bounds.Height*.45),HorizontalContentAlignment=HorizontalAlignment.Stretch};
            ScrollViewer.SetPanningMode(findResults,PanningMode.VerticalOnly);
            findStatus=new TextBlock{Margin=new Thickness(6,2,6,4),Foreground=Brush("TextMuted"),FontSize=12,Visibility=Visibility.Collapsed};
            var header=new DockPanel{Margin=new Thickness(0,4,0,2)};
            var icon=FluentIcons.Create("Search",20,Brush("TextSecondary"));
            icon.VerticalAlignment=VerticalAlignment.Center;
            icon.Margin=new Thickness(6,0,12,0);
            header.Children.Add(icon);
            var escape=Glyph("Dismiss","Close quick search",DismissFinder);
            DockPanel.SetDock(escape,Dock.Right);
            header.Children.Add(escape);
            findInput=new TextBox{FontSize=22,BorderThickness=new Thickness(0),Background=Brushes.Transparent,Foreground=Brush("TextPrimary"),CaretBrush=Brush("TextPrimary"),Padding=new Thickness(2,8,2,8)};
            AutomationProperties.SetName(findInput,"Search apps, files and folders");InputHints.SetPlaceholder(findInput,"Find an app, file or action");
            header.Children.Add(findInput);
            body.Children.Add(header);
            body.Children.Add(SearchStreak());
            body.Children.Add(findStatus);
            body.Children.Add(findResults);
            var panel=new Border{Child=body,CornerRadius=new CornerRadius(11),Margin=new Thickness(24),Padding=new Thickness(16,12,16,10),Background=Brush("PopupSurface"),Effect=new DropShadowEffect{BlurRadius=30,ShadowDepth=0,Color=Color.FromRgb(146,42,30),Opacity=.24}};
            win.Content=panel;win.IsVisibleChanged+=(s,e)=>SyncWidgetState();var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(135)};debounce=timer;
            timer.Tick+=async(s,e)=>{timer.Stop();await UpdateFinder();};
            findInput.TextChanged+=(s,e)=>{queryVersion++;CancelRefinement();findResults.Items.Clear();timer.Stop();timer.Start();};
            win.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){e.Handled=true;DismissFinder();}else if(e.Key==Key.Down||e.Key==Key.Up){e.Handled=true;if(findResults.Items.Count>0){findResults.SelectedIndex=Math.Max(0,Math.Min(findResults.Items.Count-1,findResults.SelectedIndex+(e.Key==Key.Down?1:-1)));findResults.ScrollIntoView(findResults.SelectedItem);}}else if(e.Key==Key.Enter){e.Handled=true;if(findResults.SelectedItem==null&&findResults.Items.Count==0&&IntentRouter.CanInterpret(findInput.Text.Trim())){var command=findInput.Text;DismissFinder();Layout(state.Mode=="Island"?"Sidebar":state.Mode);_=Run(command);}else OpenFound();}};
            findResults.MouseDoubleClick+=(s,e)=>OpenFound();
            win.Closed+=(s,e)=>{timer.Stop();queryVersion++;CancelRefinement();finder=null;if(!closing&&state.AllowSearch)Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>{if(!closing&&state.AllowSearch&&finder==null)PrepareFinder(true);}));};
            FocusManager.SetFocusedElement(win,findInput);
            win.Activated+=(s,e)=>win.Dispatcher.BeginInvoke(DispatcherPriority.Input,new Action(()=>{if(win.IsActive&&finder==win)Keyboard.Focus(findInput);}));
            win.Deactivated+=async(s,e)=>{if(!win.IsVisible)return;int activation=finderActivation;if(DateTime.UtcNow<shortcutUntil){
                await Task.Delay(12);if(!win.IsVisible||win.IsActive||activation!=finderActivation)return;if(ShellHasFocus()){FocusFinder();return;}
            }if(!keyPending&&win.IsVisible&&!win.IsActive)DismissFinder();};if(warm){new WindowInteropHelper(win).EnsureHandle();win.ApplyTemplate();return;}win.Show();FocusFinder();_=UpdateFinder();
        }
        void OpenFound(){
            if(!state.AllowSearch||!(findResults.SelectedItem is ListBoxItem item))return;
            try{var hit=(JToken)item.Tag;if((string)hit["kind"]=="command"){var command=(string)hit["path"];DismissFinder();Layout(state.Mode=="Island"?"Sidebar":state.Mode);_=Run(command,(string)hit["intent"]);return;}if((string)hit["kind"]=="app"){RequireControls();Device.StartAppId((string)hit["path"]);}else Device.Launch((string)hit["path"]);DismissFinder();}catch(Exception ex){findStatus.Text=ex.GetBaseException().Message;findStatus.Visibility=Visibility.Visible;}
        }
        async Task UpdateFinder(){
            if(finder==null||!finder.IsVisible||!state.AllowSearch)return;
            CancelRefinement();var request=++queryVersion;var query=findInput.Text.Trim();
            if(query.Length==0){findResults.Items.Clear();findStatus.Text="";findStatus.Visibility=Visibility.Collapsed;return;}
            try{
                var command=CommandResult(query);var immediate=new JArray();if(command!=null)immediate.Add(command);
                ShowSearchHits(immediate);
                var fileLookup=SearchWorker("search",query);
                var appMatches=await Task.Run(()=>Device.SearchApps(query));
                if(request!=queryVersion||finder==null)return;
                foreach(var app in appMatches)immediate.Add(app);
                var wifi=WindowsActions.ConnectPattern.Match(query);
                if(wifi.Success&&state.AllowControls){
                    try{
                        var names=await Task.Run(()=>WindowsActions.MatchProfiles(wifi.Groups["network"].Value.Trim().Trim('"'),WindowsActions.WifiProfiles()));
                        if(request!=queryVersion||finder==null)return;
                        if(names.Length>0){
                            if(command!=null)immediate.Remove(command);
                            foreach(var name in names.Take(8))immediate.Add(new JObject{["kind"]="command",["name"]="Connect to "+name,["path"]="Connect to "+name,["excerpt"]="Saved Wi-Fi profile",["requiresChoice"]=names.Length>1});
                        }
                    }catch(System.ComponentModel.Win32Exception){}
                }
                ShowSearchHits(immediate);
                JArray hits;
                try{hits=(JArray)await fileLookup;}catch(Exception ex){indexStatus=ex.GetBaseException().Message;hits=new JArray();}
                if(request!=queryVersion||finder==null)return;
                foreach(var result in immediate.Reverse())hits.AddFirst(result);
                string refined="";
                if(!hits.Any()&&query.Length>=12&&query.Contains(" ")&&Network.Preferred!=null){
                    using(var cancellation=new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(30))){
                        refining=cancellation;
                        try{
                            findStatus.Text="Looking for related terms on this PC…";
                            findStatus.Visibility=Visibility.Visible;
                            var plan=await IntentRouter.Interpret(state,query,localOnly:true,cancellation:cancellation.Token);
                            if(request!=queryVersion||finder==null)return;
                            if(plan.command!=null&&plan.id!="find_local"){
                                hits.Add(new JObject{["kind"]="command",["name"]=plan.label,["path"]=query,["intent"]=plan.command,["excerpt"]="Run with CAI on this PC"});
                            }
                            var candidate=plan.id=="find_local"?plan.command.Substring("find ".Length)
                                :plan.command==null?await RefineQuery(query,cancellation.Token):null;
                            if(request!=queryVersion||finder==null)return;
                            if(!string.IsNullOrWhiteSpace(candidate)&&candidate.Length<=180&&candidate!=query){
                                hits=(JArray)await SearchWorker("search",candidate);
                                if(hits.Any())refined="   ·   "+candidate;
                            }
                        }catch(OperationCanceledException){}catch(System.Net.Http.HttpRequestException){}catch(InvalidOperationException){}catch(Newtonsoft.Json.JsonException){}
                        finally{if(refining==cancellation)refining=null;}
                    }
                }
                if(request!=queryVersion||finder==null)return;
                ShowSearchHits(hits);
                if(!string.IsNullOrEmpty(refined)){findStatus.Text=refined.TrimStart(' ','·');findStatus.Visibility=Visibility.Visible;}
                else{findStatus.Text="";findStatus.Visibility=Visibility.Collapsed;}
            }catch(Exception ex){if(request==queryVersion&&finder!=null){findStatus.Text=ex.GetBaseException().Message;findStatus.Visibility=Visibility.Visible;}}
        }
        void ShowSearchHits(JArray hits){
                var selected=(findResults.SelectedItem as ListBoxItem)?.Tag as JToken;string selection=(string)selected?["path"];findResults.Items.Clear();
                foreach(var hit in hits){
                    var path=(string)hit["path"];var ext=((string)hit["kind"]??"").Trim();var row=new DockPanel();
                    string iconExt=string.IsNullOrEmpty(ext)?Path.GetExtension(path):ext;
                    var icon=FluentIcons.GetFileIcon(iconExt,20);
                    icon.VerticalAlignment=VerticalAlignment.Center;
                    icon.Margin=new Thickness(2,0,12,0);
                    var appIcon=ext=="app"?AppImage(path):null;
                    if(appIcon==null)row.Children.Add(icon);
                    else row.Children.Add(new Image{Source=appIcon,Width=24,Height=24,Margin=new Thickness(0,0,12,0)});
                    var copy=new StackPanel();copy.Children.Add(new TextBlock{Text=((string)hit["name"]??Path.GetFileName(path)),TextTrimming=TextTrimming.CharacterEllipsis,TextWrapping=TextWrapping.NoWrap});
                    var excerpt=(string)hit["excerpt"];copy.Children.Add(new TextBlock{Text=string.IsNullOrWhiteSpace(excerpt)?Path.GetDirectoryName(path):excerpt,Foreground=Brush("TextMuted"),FontSize=11,TextTrimming=TextTrimming.CharacterEllipsis,TextWrapping=TextWrapping.NoWrap});row.Children.Add(copy);
                    var item=new ListBoxItem{Content=row,Tag=hit,ToolTip=(string)hit["name"]??path,Padding=new Thickness(9,7,9,7)};AutomationProperties.SetName(item,((string)hit["name"]??Path.GetFileName(path)));findResults.Items.Add(item);
                }
                if(findResults.Items.Count>0){findResults.SelectedIndex=(bool?)hits[0]["requiresChoice"]==true?-1:0;if(selection!=null)foreach(ListBoxItem item in findResults.Items)if((string)((JToken)item.Tag)["path"]==selection){findResults.SelectedItem=item;break;}}
        }
    }
}

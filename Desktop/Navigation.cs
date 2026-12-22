using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Forms=System.Windows.Forms;

namespace CaiDesktop
{
    public partial class Desk
    {
        readonly List<(Button button, TextBlock caption)> navButtons=new List<(Button,TextBlock)>();
        ReservedSidebar reservedSidebar;
        TextBlock voiceStatus;
        string lastVoiceError="";
        [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr hwnd,int key,ref int value,int size);
        [StructLayout(LayoutKind.Sequential)]struct GlassMargins{public int left,right,top,bottom;}
        [DllImport("dwmapi.dll")]static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd,ref GlassMargins margins);
        bool acrylicActive;
        void Glass()
        {
            var source = PresentationSource.FromVisual(this) as HwndSource;
            if (source?.CompositionTarget == null) return;
            var hwnd = source.Handle;
            int dark = ThemePalette.IsLight ? 0 : 1;
            DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
            const int desktopAcrylic = 3, solidBackdrop = 1;
            int backdrop = ThemePalette.TransparencyEnabled ? desktopAcrylic : solidBackdrop;
            acrylicActive = DwmSetWindowAttribute(hwnd, 38, ref backdrop, sizeof(int)) == 0 && backdrop == desktopAcrylic;
            var chrome = System.Windows.Shell.WindowChrome.GetWindowChrome(this);
            if (chrome != null) chrome.GlassFrameThickness = new Thickness(acrylicActive ? -1 : 0);
            if (acrylicActive)
            {
                source.CompositionTarget.BackgroundColor = Colors.Transparent;
                var margins = new GlassMargins { left = -1, right = -1, top = -1, bottom = -1 };
                acrylicActive = DwmExtendFrameIntoClientArea(hwnd, ref margins) == 0;
            }
            Background = acrylicActive ? Brushes.Transparent : Brush("WindowSurface");
            Shell.Background = acrylicActive ? Brush("WindowTint") : Brush("WindowSurface");
            UpdateDrawerBackdrop();
        }
        void UpdateRailSurface()
        {
            NavRail.Background = acrylicActive ? Brush(drawerOpen ? "DrawerTint" : "RailTint") : Brush("RailSurface");
            NavRail.CornerRadius = inPane ? new CornerRadius(0, 12, 12, 0) : new CornerRadius(0, 9, 9, 0);
        }
        static void Appear(UIElement element){
            if(element==null)return;
            var duration=TimeSpan.FromMilliseconds(220);
            element.BeginAnimation(OpacityProperty,new DoubleAnimation(0.1,1,duration));
            var motion=new TranslateTransform();element.RenderTransform=motion;
            motion.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(8,0,duration){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}});
        }
        void AddNav(Panel parent,string name,Action action){
            var content=new StackPanel{Orientation=Orientation.Horizontal};
            var outline=Geometry.Parse(NavIcons.Shapes[name+"/regular"]);
            var filled=Geometry.Parse(NavIcons.Shapes[name+"/filled"]);
            var mark=new System.Windows.Shapes.Path{Width=18,Height=18,Stretch=Stretch.Uniform,Fill=Brush("TextPrimary"),Data=outline};
            content.Children.Add(mark);
            var caption=new TextBlock{Text=name,Margin=new Thickness(12,0,0,0)};content.Children.Add(caption);
            var button=new Button{Style=(Style)FindResource("NavItem"),Content=content,HorizontalContentAlignment=HorizontalAlignment.Left,Background=Brushes.Transparent,BorderBrush=Brushes.Transparent,Margin=new Thickness(0,2,0,2),ToolTip=name};
            button.MouseEnter+=(s,e)=>{mark.Data=filled;mark.Fill=ThemePalette.MetallicRed();};
            button.MouseLeave+=(s,e)=>{mark.Data=outline;mark.Fill=Brush("TextPrimary");};
            AutomationProperties.SetName(button,name);button.Click+=(s,e)=>{if(inPane&&drawerOpen)TogglePane(null,null);action();};parent.Children.Add(button);navButtons.Add((button,caption));
        }
        void InitNav(){
            AddNav(Nav,"Home",HomePage);
            AddNav(Nav,"New chat",()=>{if(!busy){ResetChat();ChatPage();}});
            AddNav(Nav,"History",HistoryPage);
            AddNav(Nav,"Workspaces",SubjectsPage);
            AddNav(Nav,"Agents",AgentPage);
            AddNav(Nav,"Models",ModelsPage);
            AddNav(NavBottom,"Profile",ProfilePage);
            AddNav(NavBottom,"Settings",()=>{settingsSection="";OpenSettings();});
        }
        void MarkNav(bool settings)=>SelectNav(settings?"Settings":"New chat");
        void SelectNav(string name){
            foreach(var item in navButtons){
                item.caption.FontFamily=new FontFamily(item.caption.Text==name?"Georgia":"Segoe UI");item.caption.FontStyle=item.caption.Text==name?FontStyles.Italic:FontStyles.Normal;
                item.caption.FontWeight=item.caption.Text==name?FontWeights.SemiBold:FontWeights.Normal;
            }
        }
        bool inPane,drawerOpen;
        void TogglePane(object sender,RoutedEventArgs e){
            if(!inPane){var before=NavRail.ActualWidth;state.WidePane=!state.WidePane;state.Save();Compact(ActualWidth<680);
                var after=NavRail.Width;var tween=new DoubleAnimation(before,after,TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation?185:1)){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop};
                NavRail.BeginAnimation(WidthProperty,tween);return;}
            drawerOpen=!drawerOpen;
            bool alreadyVisible=NavRail.Visibility==Visibility.Visible;
            var transform=NavRail.RenderTransform as TranslateTransform;
            if(transform==null)NavRail.RenderTransform=transform=new TranslateTransform();
            var width=NavRail.Width;
            var from=alreadyVisible?transform.X:-width;
            UpdateDrawerBackdrop();
            NavRail.Visibility=Visibility.Visible;NavRail.IsHitTestVisible=drawerOpen;
            var anim=new DoubleAnimation(from,drawerOpen?0:-width,TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation?200:1)){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}};
            anim.Completed+=(s,a)=>{
                if(!inPane||drawerOpen)return;
                NavRail.Visibility=Visibility.Collapsed;
            };
            transform.BeginAnimation(TranslateTransform.XProperty,anim);
            if(drawerOpen)RailToggle.Focus();
            else if(ReferenceEquals(sender,RailToggle))PaneMenu.Focus();
        }

        void DismissDrawer(object sender,System.Windows.Input.MouseButtonEventArgs e)
        {
            if(!drawerOpen)return;
            e.Handled=true;
            TogglePane(RailToggle,null);
        }

        void UpdateDrawerBackdrop()
        {
            bool open=inPane&&drawerOpen;
            PaneMenu.Visibility=inPane&&!open?Visibility.Visible:Visibility.Collapsed;
            DrawerDismissArea.Visibility=open?Visibility.Visible:Visibility.Collapsed;
            ContentArea.Effect=open&&ThemePalette.TransparencyEnabled
                ?new System.Windows.Media.Effects.BlurEffect{Radius=24,RenderingBias=System.Windows.Media.Effects.RenderingBias.Performance}
                :null;
            RailToggleIcon.Data=Geometry.Parse(FluentIcons.ResolvePathData(open?"Dismiss":"Menu"));
            var label=open?"Close navigation":"Expand or collapse navigation";
            AutomationProperties.SetName(RailToggle,label);
            RailToggle.ToolTip=label;
            UpdateRailSurface();
        }
        void ChatPage(){
            RestoreComposer();page="Chat";SettingsPage.Visibility=Visibility.Collapsed;Composer.Visibility=Scroll.Visibility=Visibility.Visible;
            Welcome.Visibility=Transcript.Children.Count==0?Visibility.Visible:Visibility.Collapsed;
            SelectNav(string.IsNullOrEmpty(chatSubjectId)?"New chat":"Workspaces");
            Placeholder.Text=string.IsNullOrEmpty(chatSubjectId)?"Ask CAI anything…":"Ask in "+(FindSubject(state,chatSubjectId)?.Name??"this workspace")+"…";
            UpdateChatScope();UpdateVoicePanel();RefreshPinnedChats();EngineLabel();FocusPromptWhenReady();SyncWidgetState();
            Appear(Scroll);
            if(Welcome.Visibility==Visibility.Visible)Appear(Welcome);
        }
        void Setting(string name,string description,string action,Action handler){
            var row=new DockPanel{Margin=new Thickness(0,12,0,12)};
            bool binary=action=="On"||action=="Off"||new[]{"Voice wake","Replace Widgets","Sidebar edge","Taskbar appearance","Workspace","Start at sign-in"}.Contains(name);
            var button=new Button{Content=name=="Theme"?(object)DropLabel(action):action,VerticalAlignment=VerticalAlignment.Center,ToolTip=name};
            AutomationProperties.SetName(button,name+" / "+action);
            if(binary){
                var content=new StackPanel{Orientation=Orientation.Horizontal};content.Children.Add(new TextBlock{Text=action,Margin=new Thickness(0,0,8,0)});
                var track=new Border{Width=32,Height=17,CornerRadius=new CornerRadius(9),Background=Brush("ToggleTrack"),Padding=new Thickness(2)};
                bool on=new[]{"On","Always visible","Right","Full window"}.Contains(action);
                var knob=new Border{Width=13,Height=13,CornerRadius=new CornerRadius(7),Background=on?Brush("AccentSolid"):Brush("ToggleThumb"),HorizontalAlignment=HorizontalAlignment.Left};
                var shift=new TranslateTransform(on?15:0,0);knob.RenderTransform=shift;track.Child=knob;content.Children.Add(track);button.Content=content;
                button.Click+=async(s,e)=>{button.IsEnabled=false;shift.BeginAnimation(TranslateTransform.XProperty,new DoubleAnimation(on?0:15,TimeSpan.FromMilliseconds(230)){EasingFunction=new BackEase{Amplitude=.6,EasingMode=EasingMode.EaseOut}});await Task.Delay(235);handler();};
            }else button.Click+=(s,e)=>handler();
            DockPanel.SetDock(button,Dock.Right);row.Children.Add(button);
            var copy=new StackPanel{Margin=new Thickness(0,0,10,0),VerticalAlignment=VerticalAlignment.Center};
            copy.Children.Add(new TextBlock{Text=name,FontWeight=FontWeights.SemiBold,FontSize=16});
            copy.Children.Add(new TextBlock{Text=description,Foreground=Brush("TextMuted"),FontSize=12,Margin=new Thickness(0,3,0,0)});
            row.Children.Add(copy);
            if(page=="Settings"){
                var preview=SettingIllustration(name);
                if(preview!=null){var block=new StackPanel();block.Children.Add(row);block.Children.Add(preview);SettingsFields.Children.Add(block);}
                else SettingsFields.Children.Add(row);
            }else SettingsFields.Children.Add(row);
            SettingsFields.Children.Add(new Border{Height=1,Background=Brush("BorderSubtle")});
        }
        void WakeStatus(string error=""){
            lastVoiceError=error;if(voiceStatus!=null)voiceStatus.Text=error!=""?"Microphone: "+error:!state.WakeEnabled?"Wake listening is off.":wake!=null?"Listening for “Hey Kai” on this PC.":"Wake listener paused.";
        }
        void ToggleOption(string title,string description,bool value,Action change)=>Setting(title,description,value?"On":"Off",()=>{change();state.Save();OpenSettings();});
        void Choice(string[] options,string current,Action<string> select){
            var menu=new ContextMenu{Placement=System.Windows.Controls.Primitives.PlacementMode.MousePoint};
            foreach(var v in options){var item=new MenuItem{Header=v,IsChecked=v==current};item.Click+=(s,e)=>{select(v);state.Save();OpenSettings();};menu.Items.Add(item);}menu.IsOpen=true;
        }
        string settingsSection="";
        void OpenSettings(){
            StopVoice();RestoreComposer();ChatScopeBar.Visibility=Visibility.Collapsed;page="Settings";RefreshWidgetDock();Welcome.Visibility=Composer.Visibility=Scroll.Visibility=Visibility.Collapsed;SettingsPage.Visibility=Visibility.Visible;MarkNav(true);RefreshPinnedChats();
            SettingsFields.Children.Clear();
            SettingsPage.ScrollToTop();
            if(settingsSection==""){
                Heading("Settings",36);
                SettingsEntry("Appearance","Theme and workspace appearance",()=>{settingsSection="Appearance";OpenSettings();});
                SettingsEntry("Chat and history","Model connections and saved conversations",()=>{settingsSection="Chat and history";OpenSettings();});
                SettingsEntry("Search","Indexed locations, keyboard shortcuts and the Copilot key",()=>{settingsSection="Search";OpenSettings();});
                SettingsEntry("Controls and permissions","Microphone, native actions and document access",()=>{settingsSection="Controls and permissions";OpenSettings();});
                SettingsEntry("Startup","Sign-in and background availability",()=>{settingsSection="Startup";OpenSettings();});
                SettingsEntry("Personalization","Preferences used by CAI",()=>{settingsSection="Personalization";OpenSettings();});
                SettingsEntry("Windows integration","Taskbar, voice wake and docking",()=>{settingsSection="Windows integration";OpenSettings();});
                SettingsEntry("Account and models","Sign-in, sessions and connectors",()=>{settingsSection="Account and models";OpenSettings();});
                Appear(SettingsPage);return;
            }
            Breadcrumb("Settings",settingsSection,()=>{settingsSection="";OpenSettings();});
            switch(settingsSection){
                case "Appearance":{
                    Setting("Theme","Choose the appearance for the window and sidebar.",state.Theme,
                        ()=>Choice(new[]{"OLED","Graphite","Light"},state.Theme,value=>{state.Theme=value;Theme();}));
                    break;
                }
                case "Chat and history":{
                    Setting("Search engine","Provider for web results in chat. Image results link to Wikimedia Commons.",state.WebEngine,()=>Choice(new[]{"Bing","DuckDuckGo","Wikipedia"},state.WebEngine,v=>state.WebEngine=v));
                    ToggleOption("Web search","Allow online lookup and image previews.",state.AllowWeb,()=>state.AllowWeb=!state.AllowWeb);
                    ToggleOption("Web for current answers","Look up time-sensitive public questions and show the sources in chat.",state.WebForAnswers,()=>state.WebForAnswers=!state.WebForAnswers);
                    ToggleOption("Cloud models","Allow requests to your selected cloud connector.",state.AllowCloud,()=>state.AllowCloud=!state.AllowCloud);
                    ToggleOption("Save chat history","Keep new conversations on this PC, including workspace transcripts.",state.KeepHistory,()=>state.KeepHistory=!state.KeepHistory);
                    ToggleOption("Sync chat history","Sync account conversations with your signed-in devices.",state.SyncHistory,()=>{state.SyncHistory=!state.SyncHistory;_ = RunDeviceServices();});
                    if(HostedService.HasSession(state))Setting("History sync",deviceServiceStatus,"Sync now",async()=>{await RunDeviceServices(true);if(page=="Settings")OpenSettings();});
                    break;
                }
                case "Search":{
                    Setting("Quick search",state.SearchEntirePC?"This PC":state.SearchRoot,"Open",OpenFinder);
            Setting("Search entire PC","Index fixed drives. System and program directories are excluded. OneDrive files use names only.",state.SearchEntirePC?"On":"Off",()=>_=ConfigureSearch(()=>state.SearchEntirePC=!state.SearchEntirePC));
            Setting("Indexed folder","Folder used for filenames and searchable excerpts.","Choose",ChooseFolder);
            Setting("File search","Build a local index of the folder you choose.",state.AllowSearch?"On":"Off",()=>_=ConfigureSearch(()=>state.AllowSearch=!state.AllowSearch));
            Setting("Search file contents","Index text, Markdown, source, PDF and Word excerpts on this PC.",state.IndexContents?"On":"Off",()=>_=ConfigureSearch(()=>state.IndexContents=!state.IndexContents));
            Setting("Search shortcut",shortcutStatus==""?"Open the floating search window from any app.":shortcutStatus,state.SearchChord,()=>Choice(new[]{"Ctrl + Alt + K","Ctrl + Alt + F"},state.SearchChord,v=>{state.SearchChord=v;RegisterShortcuts();}));
            Setting("Copilot key",keyStatus,state.CopilotAction,()=>Choice(new[]{"Windows default","Quick search","Voice","Sidebar"},state.CopilotAction,v=>{state.CopilotAction=v;state.KeyPreferenceSet=true;RegisterShortcuts();}));
            Setting("Windows key assignment","Choose CAI Key in Windows after installing the signed key provider.","Windows Settings",()=>Device.Launch("ms-settings:personalization-textinput-copilot-hardwarekey"));
                    break;
                }
                case "Controls and permissions":{
                    ToggleOption("Windows controls","Allow app launches, appearance, media commands and scheduled launches.",state.AllowControls,()=>state.AllowControls=!state.AllowControls);
            ToggleOption("Document access","Allow chat to attach, create, export or recycle files and read workspace references.",state.AllowDocuments,()=>{state.AllowDocuments=!state.AllowDocuments;if(!state.AllowDocuments){attached.Clear();RenderAttachments();}});
            ToggleOption("Microphone","Use the microphone for dictation and voice wake.",state.AllowMicrophone,()=>{state.AllowMicrophone=!state.AllowMicrophone;if(!state.AllowMicrophone){Disarm();StopVoice();}else Arm();});
                    ToggleOption("Remote PC actions","Let your signed-in phone request a Windows shutdown while CAI is running.",state.RemoteActions,()=>{state.RemoteActions=!state.RemoteActions;_ = RunDeviceServices();});
                    if(state.RemoteActions)ToggleOption("Share visible VS Code output","Let your signed-in phone check the output and chat panels that Windows exposes.",state.RemoteEditor,()=>{state.RemoteEditor=!state.RemoteEditor;_ = RunDeviceServices();});
                    ToggleOption("Share this PC’s models","Let Android Auto mode ask this PC’s local model when the phone has no model installed.",state.RemoteInference,()=>{state.RemoteInference=!state.RemoteInference;_ = RunDeviceServices();});
                    break;
                }
                case "Startup":{
                    Setting("Desktop updates","Installed version "+DesktopVersion.ToString(3),"Check",()=>_=CheckForDesktopUpdates());
                    Setting("Start at sign-in","Keep scheduled agents available after you sign in.",AtLogon()?"On":"Off",ToggleLogon);
                    ToggleOption("Run in background","Keep CAI in the notification area when you close the window.",state.RunInBackground,()=>state.RunInBackground=!state.RunInBackground);
                    break;
                }
                case "Personalization":{
                    Setting("About me","Edit the Markdown profile used to personalize chat.","Edit",ProfilePage);
                    break;
                }
                case "Windows integration":{
                    Setting("Replace Widgets","Hide Windows Widgets and use the CAI launcher.",state.HideWidgets?"On":"Off",ToggleWidgets);
            ToggleOption("Spoken replies","Read voice answers aloud with the Windows voice.",state.VoiceReplies,()=>state.VoiceReplies=!state.VoiceReplies);
                    var speechLanguages=new System.Collections.Generic.Dictionary<string,string>{{"Auto","Auto"},{"English","en"},{"Hindi","hi"},{"Tamil","ta"},{"Telugu","te"},{"Spanish","es"},{"French","fr"},{"German","de"}};
                    Setting("Speech language","Choose automatic detection or the language you normally speak.",speechLanguages.FirstOrDefault(item=>item.Value==state.SpeechLanguage).Key??"Auto",
                        ()=>Choice(speechLanguages.Keys.ToArray(),speechLanguages.FirstOrDefault(item=>item.Value==state.SpeechLanguage).Key??"Auto",value=>state.SpeechLanguage=speechLanguages[value]));
                    ToggleOption("Higher accuracy dictation","Use Whisper Small when available. It takes more time and disk space to set up.",state.SpeechHighAccuracy,()=>state.SpeechHighAccuracy=!state.SpeechHighAccuracy);
            Setting("Voice wake","Say “Hey Kai” to start a voice conversation.",state.WakeEnabled?"On":"Off",()=>{
                state.WakeEnabled=!state.WakeEnabled;state.Save();if(state.WakeEnabled)Arm();else Disarm();OpenSettings();});
            if(widgetFailure!=null)Line(widgetFailure);
            Setting("Taskbar appearance",state.WidgetsSlot?"Show CAI’s search, chat and clipboard controls on the taskbar.":"Show the waveform and stop button in the launcher position while listening.",state.WidgetsSlot?"Always visible":"On wake",()=>{
                state.WidgetsSlot=!state.WidgetsSlot;state.Save();UpdateDocks(VoiceListening);OpenSettings();});
            Setting("Voice standby","Hide the workspace. Return through the tray or Ctrl + Alt + Space.","Enter standby",()=>Layout("Island"));
            Setting("Workspace","The sidebar stays above other apps. Drag its title bar to snap to either edge.",state.Mode=="Sidebar"?"Full window":"Sidebar",()=>{Layout(state.Mode=="Sidebar"?"Window":"Sidebar");ChatPage();});
            Setting("Sidebar edge","Choose the side used the next time the sidebar opens.",state.RightEdge?"Right":"Left",()=>{state.RightEdge=!state.RightEdge;state.Save();if(state.Mode=="Sidebar")Layout("Sidebar");OpenSettings();});
                    break;
                }
                case "Account and models":{
                    Setting("Chat connector","Use the offline assistant or configure a provider and model.",state.Provider,()=>{Connectors(null,null);OpenSettings();});
            Setting("CAI account",HostedService.HasSession(state)?state.Email:"Sign in to save conversations.","Manage",()=>Account(null,null));
                    break;
                }
            }
            if(settingsSection=="Windows integration"){voiceStatus=new TextBlock{Foreground=Brush("TextMuted"),Margin=new Thickness(0,12,0,0)};SettingsFields.Children.Add(voiceStatus);WakeStatus(lastVoiceError);}Appear(SettingsPage);
        }
        bool hasPlacement;
        void Layout(string mode){
            if(mode!="Window"&&mode!="Sidebar"&&mode!="Island")mode="Window";
            bool changed=state.Mode!=mode;
            if(changed){state.Mode=mode;state.Save();}
            UpdateCaption();
            if(mode!="Sidebar")reservedSidebar?.Release();
            if(mode=="Island"){StopVoice();Hide();SyncWidgetState();return;}
            if(hasPlacement&&!changed&&IsVisible&&mode=="Window"){if(WindowState==WindowState.Minimized)SystemCommands.RestoreWindow(this);Activate();return;}
            bool maximize=state.FullMaximized;
            hasPlacement=true;Show();WindowState=WindowState.Normal;bool side=mode=="Sidebar";
            var screen=Forms.Screen.FromHandle(new WindowInteropHelper(this).Handle);Place(mode,screen);
            Topmost=side;if(!side&&maximize){SystemCommands.MaximizeWindow(this);QueueWorkAreaCheck();}Activate();Prompt.Focus();SyncWidgetState();
        }
        void Place(string mode,Forms.Screen screen){
            var area=screen.WorkingArea;
            var transform=PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice??Matrix.Identity;
            var start=transform.Transform(new Point(area.Left,area.Top));var end=transform.Transform(new Point(area.Right,area.Bottom));
            var w=end.X-start.X;var h=end.Y-start.Y;bool side=mode=="Sidebar";
            MinWidth=side?320:380;MinHeight=320;Width=Math.Min(w,side?440:1000);Height=Math.Min(h,side?h:700);
            Left=side?(state.RightEdge?end.X-Width:start.X):start.X+(w-Width)/2;Top=side?start.Y:start.Y+(h-Height)/2;
            Compact(Width<680);if(side)reservedSidebar?.Dock(screen,state.RightEdge,Width);
        }
        void Compact(bool compact){
            bool pane=compact||state.Mode=="Sidebar";if(pane!=inPane){drawerOpen=false;NavRail.RenderTransform=null;}inPane=pane;UpdateRailSurface();
            bool mini=!pane&&state.WidePane;
            NavRail.Width=mini?72:pane?230:198;RailWidth.Width=new GridLength(pane?0:NavRail.Width);UpdateDrawerBackdrop();
            Grid.SetColumnSpan(NavRail,pane?2:1);NavRail.Visibility=pane&&!drawerOpen?Visibility.Collapsed:Visibility.Visible;NavRail.IsHitTestVisible=!pane||drawerOpen;
            RailToggle.HorizontalAlignment=mini?HorizontalAlignment.Center:HorizontalAlignment.Right;RailLogo.Visibility=mini?Visibility.Collapsed:Visibility.Visible;compact=mini;
            RefreshPinnedChats();
            foreach(var item in navButtons){item.caption.Visibility=compact?Visibility.Collapsed:Visibility.Visible;item.button.Padding=new Thickness(compact?0:12,10,compact?0:10,10);item.button.HorizontalContentAlignment=compact?HorizontalAlignment.Center:HorizontalAlignment.Left;}
        }
        void MaximizeApp(object s,RoutedEventArgs e){if(state.Mode=="Sidebar"){state.FullMaximized=true;Layout("Window");return;}
            if(WindowState==WindowState.Maximized)SystemCommands.RestoreWindow(this);else SystemCommands.MaximizeWindow(this);}
        void Drag(object s,System.Windows.Input.MouseButtonEventArgs e){
            if(e.ClickCount==2){MaximizeApp(s,null);return;}
            if(e.LeftButton!=System.Windows.Input.MouseButtonState.Pressed)return;
            DragMove();
            if(state.Mode=="Sidebar"){
                var screen=Forms.Screen.FromPoint(Forms.Cursor.Position);
                state.RightEdge=Forms.Cursor.Position.X>=screen.WorkingArea.Left+screen.WorkingArea.Width/2;state.Save();Place("Sidebar",screen);
            }
        }
        void PdfDraft(object s,RoutedEventArgs e)=>Draft("Merge PDFs");
    }
}

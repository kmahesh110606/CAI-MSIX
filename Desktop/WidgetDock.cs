using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CaiDesktop
{
    public partial class Desk
    {
        Process widgetDock;
        string widgetPermissions;
        string widgetFailure;
        int shelfRequest;
        bool shelfStarted;

        void OpenClipboardShelf()
        {
            if(!state.AllowDocuments){Layout("Window");settingsSection="Controls and permissions";OpenSettings();return;}
            if(widgetDock==null)widgetFailure=null;
            shelfStarted=true;shelfRequest++;
            RefreshWidgetDock();
            if(widgetFailure!=null)CaiDialog.Notify(this,"CAI Clipboard shelf",widgetFailure,error:true);
        }

        void RefreshWidgetDock()
        {
            if(closing||(!state.WidgetsSlot&&!VoiceListening&&!(state.AllowDocuments&&(state.RunInBackground||shelfStarted)))){
                StopWidgetDock();return;
            }
            if(widgetDock==null&&widgetFailure==null){
                var path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"WidgetDock","CAI.WidgetDock.exe");
                if(!File.Exists(path)){widgetFailure="The WinUI taskbar component is missing. Rebuild the desktop release.";return;}
                var process=new Process{StartInfo=new ProcessStartInfo(path){
                    WorkingDirectory=Path.GetDirectoryName(path),UseShellExecute=false,CreateNoWindow=true,
                    RedirectStandardInput=true,RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8},EnableRaisingEvents=true};
                process.OutputDataReceived+=(s,e)=>{
                    if(e.Data!=null)Dispatcher.BeginInvoke(new Action(()=>{if(widgetDock==process&&!closing)WidgetAction(e.Data);}));
                };
                process.Exited+=(s,e)=>Dispatcher.BeginInvoke(new Action(()=>{
                    if(widgetDock!=process)return;
                    widgetDock=null;widgetPermissions=null;widgetFailure="The WinUI taskbar component stopped.";
                    process.Dispose();
                }));
                try{if(!process.Start())throw new InvalidOperationException("The WinUI taskbar component did not start.");
                    widgetDock=process;process.BeginOutputReadLine();}
                catch(Exception ex){process.Dispose();widgetDock=null;widgetFailure=ex.GetBaseException().Message;return;}
            }
            SyncWidgetState();
        }

        void SyncWidgetState()
        {
            if(widgetDock==null||closing)return;
            var snapshot=JsonConvert.SerializeObject(new{
                Search=state.AllowSearch,Controls=state.AllowControls,Documents=state.AllowDocuments,Voice=state.AllowMicrophone,
                ShowStrip=state.WidgetsSlot,SearchActive=finder?.IsVisible==true,ChatActive=WidgetChatOpen,
                Light=state.Theme=="Light",
                VoiceActive=VoiceListening,OpenShelf=shelfRequest,VoiceLevel=voiceLevel
            });
            if(snapshot==widgetPermissions)return;
            try{widgetDock.StandardInput.WriteLine(snapshot);widgetDock.StandardInput.Flush();widgetPermissions=snapshot;}
            catch(IOException){StopWidgetDock();widgetFailure="The WinUI taskbar component stopped.";}
        }

        void StopWidgetDock(){
            var process=widgetDock;widgetDock=null;widgetPermissions=null;widgetFailure=null;shelfRequest=0;
            if(process==null)return;
            try{process.StandardInput.Close();}catch(InvalidOperationException){}catch(IOException){}
            try{if(!process.WaitForExit(700))process.Kill();}
            catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
            finally{process.Dispose();}
        }

        void WidgetAction(string command){
            try{
                var data=JObject.Parse(command);
                switch((string)data["action"]){
                    case "search":if(state.AllowSearch)OpenFinder();break;
                    case "folder-search":
                        if(!state.AllowSearch)break;
                        var query=((string)data["text"]??"").Trim();
                        if(query.Length==0)break;
                        var location=DockActions.ExplorerFolder(new IntPtr((long?)data["window"]??0));
                        if(location==null){OpenFinder();break;}
                        Device.Launch("search-ms:query="+Uri.EscapeDataString(query)+"&crumb=location:"+Uri.EscapeDataString(location));
                        break;
                    case "chat":
                        if(WidgetChatOpen)Layout("Island");
                        else ShowWidgetChat("Sidebar");
                        SyncWidgetState();
                        break;
                    case "web":if(state.AllowWeb&&!busy){ShowWidgetChat();Draft("Search the web for ");}break;
                    case "voice-stop":StopVoice();break;
                    case "attach":
                        if(!state.AllowDocuments||busy||!(data["paths"] is JArray items))break;
                        ShowWidgetChat();AttachDroppedFiles(items.Values<string>().Take(64));
                        break;
                }
            }catch(Exception ex){System.Diagnostics.Trace.WriteLine(ex.GetBaseException().Message);}
        }
        bool WidgetChatOpen=>state.Mode=="Sidebar"&&IsVisible&&WindowState!=WindowState.Minimized&&page=="Chat";

        void ShowWidgetChat(string mode=null){Layout(mode??(state.Mode=="Island"?"Sidebar":state.Mode));ChatPage();Activate();}

        void FocusPromptWhenReady()=>Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle,new Action(()=>{
            if(!closing&&IsActive&&Prompt.IsVisible)Prompt.Focus();
        }));

        void AttachDroppedFiles(System.Collections.Generic.IEnumerable<string> paths){
            if(!state.AllowDocuments||busy)return;
            foreach(var path in paths.Where(value=>!string.IsNullOrWhiteSpace(value)).Take(64))
                if(File.Exists(path)&&!attached.Contains(path,StringComparer.OrdinalIgnoreCase))attached.Add(path);
            RenderAttachments();FocusPromptWhenReady();
        }

        void ComposerDragOver(object sender,DragEventArgs e){
            if(!e.Data.GetDataPresent(DataFormats.FileDrop))return;
            e.Effects=state.AllowDocuments&&!busy?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;
        }
        void ComposerDrop(object sender,DragEventArgs e){
            if(!(e.Data.GetData(DataFormats.FileDrop) is string[] files))return;
            AttachDroppedFiles(files);e.Handled=true;
        }
    }
}

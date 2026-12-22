using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Controls;
using Newtonsoft.Json.Linq;

namespace CaiDesktop {
    public partial class Desk {
        [DllImport("user32.dll",SetLastError=true)]static extern bool LockWorkStation();

        static JObject Insight(string key,string title,string detail)=>new JObject{["kind"]="insight",["key"]=key,["name"]=title,["detail"]=detail};
        static bool IsUpdateQuestion(string text){
            bool update=Regex.IsMatch(text,@"\b(?:windows update|pending updates?|feature updates?|update history|latest windows|windows build|os build|(?:KB)\d{6,8})\b",RegexOptions.IgnoreCase);
            bool ask=Regex.IsMatch(text,@"\b(?:what|which|check|show|tell|explain|any|pending|available|features|notes|installed|have)\b",RegexOptions.IgnoreCase);
            return IntentRouter.IsCurrentBuild(text)||(update&&ask)||Regex.IsMatch(text,@"^(?:(?:check|list|show|what)\b.*\bupdates?\b|(?:do i have|are there) (?:any )?updates?\b|what(?:'s| is) new in windows\b|what build (?:am i on|is installed)\b)",RegexOptions.IgnoreCase);
        }

        async Task<bool> WindowsInsight(string input){
            if(IsUpdateQuestion(input)){
                var match=Regex.Match(input,@"\b(\d{5}\.\d{3,6})\b");
                var rows=await WindowsUpdates.Collect(state.AllowWeb,match.Success?match.Groups[1].Value:null);
                Note("CAI","### Windows Update\nYour current build and the updates recorded by Windows.",rows);
                return true;
            }
            if(Regex.IsMatch(input,@"^(?:show |open |list )?(?:windows|system|device) (?:controls|tweaks|shortcuts|actions)$",RegexOptions.IgnoreCase)){
                Note("CAI","### Windows controls",new JArray(
                    Insight("display","Display and accessibility","Display layout, night light, text size and graphics preferences."),
                    Insight("network","Network and Bluetooth","Wi‑Fi, Bluetooth, VPN, hotspot and airplane mode."),
                    Insight("storage","Storage and recovery","Storage Sense, disk volumes, recovery and backup."),
                    Insight("system","System and personalization","Power, startup apps, privacy, taskbar and theme.")));
                return true;
            }
            if(Regex.IsMatch(input,@"^(?:show |check |what is (?:the )?)?(?:system volume|volume (?:level|status)|sound status)$",RegexOptions.IgnoreCase)){
                RequireControls();var detail=await Task.Run(()=>WindowsActions.Audio());
                Note("CAI","### Audio output",new JArray(Insight("audio","System volume",detail.Replace("**",""))));return true;
            }
            if(Regex.IsMatch(input,@"\b(?:free (?:disk )?space|(?:disk|storage) (?:space|usage|status)|how much storage)\b",RegexOptions.IgnoreCase)
                &&!Regex.IsMatch(input,@"^(?:open|clean|delete|clear)\b",RegexOptions.IgnoreCase)){
                var diskRows=await Task.Run(()=>DriveInfo.GetDrives().Where(d=>d.DriveType==DriveType.Fixed).Select(d=>{
                    try{
                        if(d.IsReady)return Insight("storage",d.Name,$"{d.AvailableFreeSpace/1073741824d:F1} GB free of {d.TotalSize/1073741824d:F1} GB.");
                    }catch(IOException){}
                    return null;
                }).Where(row=>row!=null).ToArray());
                Note("CAI","### Local storage",new JArray(diskRows));return true;
            }
            if(Regex.IsMatch(input,@"^(?:show |check )?(?:system uptime|uptime|pc status|system status|system specs|device specs)$",RegexOptions.IgnoreCase)){
                var pc=new Microsoft.VisualBasic.Devices.ComputerInfo();
                var uptime=TimeSpan.FromMilliseconds(UptimeMilliseconds());
                var detail=$"{pc.OSFullName} · {Environment.ProcessorCount} logical processors\n" +
                    $"{pc.AvailablePhysicalMemory/1073741824d:F1} GB RAM available of {pc.TotalPhysicalMemory/1073741824d:F1} GB · Uptime {uptime.Days}d {uptime.Hours}h {uptime.Minutes}m";
                Note("CAI","### This PC",new JArray(Insight("system","System snapshot",detail)));return true;
            }
            if(Regex.IsMatch(input,@"^(?:lock (?:my |this |the )?(?:pc|windows|computer|screen|workstation)|lock)$",RegexOptions.IgnoreCase)){
                RequireControls();
                if(!LockWorkStation())throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                Note("CAI","Windows accepted the lock request.");return true;
            }
            if(Regex.IsMatch(input,@"^(?:take|capture|open|start) (?:a |the )?(?:screenshot|screen snip|screen capture)$",RegexOptions.IgnoreCase)){
                RequireControls();Device.Launch("ms-screenclip:");Note("CAI","Choose the area to capture in Windows.");return true;
            }
            return false;
        }

        [DllImport("kernel32.dll",EntryPoint="GetTickCount64")]static extern ulong UptimeMilliseconds();

        void RenderWindowsCard(JObject card){
            string kind=(string)card["kind"], key=(string)card["key"],name=(string)card["name"]??"Windows";
            string detail=(string)card["detail"]??"";
            var actions=new List<(string label,Action invoke)>();
            void SettingsAction(string label,string uri)=>actions.Add((label,()=>{RequireControls();Device.Launch("ms-settings:"+uri);}));
            string icon;
            if(kind=="status"||kind=="update"){
                icon="Windows";
                foreach(var extra in new[]{(string)card["status"],(string)card["kb"],(string)card["error"],(string)card["release_notes"],(string)card["notes_status"]}.Where(x=>!string.IsNullOrWhiteSpace(x)).Distinct())
                    detail+="\n"+extra;
                var link=(string)card["link"];
                if(Uri.TryCreate(link,UriKind.Absolute,out var url)&&url.Scheme=="https"&&
                    (url.Host=="support.microsoft.com"||url.Host=="learn.microsoft.com"||url.Host=="blogs.windows.com"||url.Host=="catalog.update.microsoft.com"))
                    actions.Add(("Open Microsoft release notes",()=>Device.Launch(url.AbsoluteUri)));
                if(kind=="status"){SettingsAction("Windows Update","windowsupdate");SettingsAction("Update history","windowsupdate-history");}
                else SettingsAction("Open Windows Update","windowsupdate");
            }else{
                switch(key){
                    case "audio":icon="Controls";
                        actions.Add(("Quieter",()=>{RequireControls();Note("CAI",WindowsActions.Audio(delta:-5));}));
                        actions.Add(("Louder",()=>{RequireControls();Note("CAI",WindowsActions.Audio(delta:5));}));
                        actions.Add(("Mute",()=>{RequireControls();Note("CAI",WindowsActions.Audio(mute:true));}));
                        actions.Add(("Unmute",()=>{RequireControls();Note("CAI",WindowsActions.Audio(mute:false));}));
                        SettingsAction("Sound settings","sound");break;
                    case "display":icon="Theme";SettingsAction("Display","display");SettingsAction("Night light","nightlight");SettingsAction("Text size","easeofaccess-display");SettingsAction("Graphics","display-advancedgraphics");break;
                    case "network":icon="Search";SettingsAction("Wi‑Fi","network-wifi");SettingsAction("Bluetooth","bluetooth");SettingsAction("VPN","network-vpn");SettingsAction("Hotspot","network-mobilehotspot");break;
                    case "storage":icon="Folder";SettingsAction("Storage","storagesense");SettingsAction("Disk volumes","disksandvolumes");SettingsAction("Recovery","recovery");break;
                    default:icon="Controls";SettingsAction("About this PC","about");SettingsAction("Power","powersleep");SettingsAction("Startup apps","startupapps");SettingsAction("Taskbar","taskbar");SettingsAction("Privacy","privacy");break;
                }
            }
            Transcript.Children.Add(AssistantCards.Build(icon,name,detail.Trim(),actions));
        }
    }
}

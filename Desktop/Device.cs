using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.VisualBasic.FileIO;
using Newtonsoft.Json.Linq;

namespace CaiDesktop
{
    internal static class Device
    {
        internal static readonly string Documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        internal static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        static readonly Dictionary<string,string> Settings = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
            {"settings",""}, {"display","display"}, {"sound","sound"}, {"volume","sound"}, {"bluetooth","bluetooth"},
            {"wifi","network-wifi"}, {"wi-fi","network-wifi"}, {"network","network-status"}, {"taskbar","taskbar"},
            {"storage","storagesense"}, {"storage sense","storagesense"}, {"notifications","notifications"}, {"focus","quiethours"},
            {"mouse","mousetouchpad"}, {"keyboard","typing"}, {"camera","privacy-webcam"}, {"microphone","privacy-microphone"},
            {"clipboard","clipboard"}, {"printers","printers"}, {"night light","nightlight"}, {"accessibility","easeofaccess"},
            {"default apps","defaultapps"}, {"projecting","project"}, {"startup","startupapps"}, {"language","regionlanguage"},
            {"privacy","privacy"}, {"updates","windowsupdate"}, {"windows update","windowsupdate"}, {"windowsupdate","windowsupdate"},
            {"update","windowsupdate"}, {"battery","powersleep"}, {"power","powersleep"}, {"power & sleep","powersleep"},
            {"power and sleep","powersleep"}, {"sleep","powersleep"}, {"apps","appsfeatures"}, {"installed apps","appsfeatures"},
            {"hotspot","network-mobilehotspot"}, {"vpn","network-vpn"}, {"airplane mode","network-airplanemode"},
            {"lock screen","lockscreen"}, {"background","personalization-background"}, {"themes","themes"},
            {"colors","colors"}, {"fonts","fonts"}, {"about","about"},
            {"recovery","recovery"},{"optional updates","windowsupdate-optionalupdates"},{"update history","windowsupdate-history"},
            {"graphics","display-advancedgraphics"},{"text size","easeofaccess-display"},{"multitasking","multitasking"},
            {"disk volumes","disksandvolumes"},{"sign-in options","signinoptions"},{"date and time","dateandtime"},
            {"proxy","network-proxy"},{"ethernet","network-ethernet"},{"touchpad","devices-touchpad"}
        };
        static readonly Dictionary<string,string> Apps = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) {
            {"notepad","notepad.exe"}, {"calculator","calc.exe"}, {"calc","calc.exe"}, {"paint","mspaint.exe"}, {"mspaint","mspaint.exe"},
            {"explorer","explorer.exe"}, {"file explorer","explorer.exe"}, {"terminal","powershell.exe"}, {"powershell","powershell.exe"},
            {"command prompt","cmd.exe"}, {"cmd","cmd.exe"}, {"task manager","taskmgr.exe"}, {"taskmgr","taskmgr.exe"},
            {"control panel","control.exe"}, {"regedit","regedit.exe"}, {"registry editor","regedit.exe"},
            {"disk cleanup","cleanmgr.exe"}, {"cleanmgr","cleanmgr.exe"}, {"snipping tool","snippingtool.exe"},
            {"magnifier","magnify.exe"}, {"character map","charmap.exe"},
            {"downloads",Path.Combine(Home,"Downloads")}, {"documents",Documents},
            {"desktop",Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)},
            {"pictures",Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)},
            {"videos",Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)},
            {"music",Environment.GetFolderPath(Environment.SpecialFolder.MyMusic)}
        };
        static readonly Lazy<Dictionary<string,string>> Installed = new Lazy<Dictionary<string,string>>(() => {
            var start = new ProcessStartInfo("powershell.exe", "-NoProfile -NonInteractive -Command \"[Console]::OutputEncoding=[Text.Encoding]::UTF8; @(Get-StartApps) | ConvertTo-Json -Compress\"") {
                UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true, StandardOutputEncoding=System.Text.Encoding.UTF8
            };
            using (var p = Process.Start(start)) {
                var output=p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                return JArray.Parse(output).GroupBy(x=>(string)x["Name"],StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g=>g.Key,g=>(string)g.First()["AppID"],StringComparer.OrdinalIgnoreCase);
            }
        });
        [DllImport("user32.dll")] static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr info);
        internal static string Normalize(string text) => Regex.Replace(text.Trim(), @"^(?:(?:hey cai[, ]+|(?:can|could|would) you\s+|please\s+)+)", "", RegexOptions.IgnoreCase).TrimEnd('?').Trim();
        internal static bool Match(string text,string pattern,out string target) {
            var m=Regex.Match(text,pattern,RegexOptions.IgnoreCase);
            target=m.Success && m.Groups.Count>1 ? m.Groups[1].Value.Trim().Trim('"') : "";
            return m.Success;
        }
        internal static string Resolve(string name) {
            name=Environment.ExpandEnvironmentVariables(name.Trim().Trim('"'));
            if(name.StartsWith(@"~\")) name=Path.Combine(Home,name.Substring(2));
            return Path.GetFullPath(Path.IsPathRooted(name)? name : Path.Combine(Documents,name));
        }
        internal static void Launch(string target) => Process.Start(new ProcessStartInfo(target){UseShellExecute=true});
        internal static string Open(string target) {
            if (target.Equals("terminal as administrator",StringComparison.OrdinalIgnoreCase) ||
                target.Equals("powershell as administrator",StringComparison.OrdinalIgnoreCase) ||
                target.Equals("admin terminal",StringComparison.OrdinalIgnoreCase) ||
                target.Equals("elevated terminal",StringComparison.OrdinalIgnoreCase)) {
                Process.Start(new ProcessStartInfo("powershell.exe"){UseShellExecute=true,Verb="runas"});
                return "Opened an administrator terminal.";
            }
            if(Uri.TryCreate(target,UriKind.Absolute,out var url)&&(url.Scheme=="https"||url.Scheme=="http")){Launch(url.AbsoluteUri);return "Opened "+url.Host+".";}
            if (Apps.TryGetValue(target,out var app)) Launch(app);
            else if(Settings.TryGetValue(Regex.Replace(target, @"\s+settings$", "", RegexOptions.IgnoreCase),out var setting)) Launch("ms-settings:"+setting);
            else if(File.Exists(Resolve(target)) || Directory.Exists(Resolve(target))) Launch(Resolve(target));
            else {
                string inDownloads = Path.Combine(Path.Combine(Home, "Downloads"), target.Trim().Trim('"'));
                if (File.Exists(inDownloads) || Directory.Exists(inDownloads)) { Launch(inDownloads); return "Opened " + target + "."; }
                string inDesktop = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), target.Trim().Trim('"'));
                if (File.Exists(inDesktop) || Directory.Exists(inDesktop)) { Launch(inDesktop); return "Opened " + target + "."; }
                if(Installed.Value.TryGetValue(target,out var appId)) Process.Start("explorer.exe","shell:AppsFolder\\"+appId);
                else {
                    var choices=Installed.Value.Keys.Where(k=>k.IndexOf(target,StringComparison.OrdinalIgnoreCase)>=0).Take(8).ToArray();
                    return choices.Length==0 ? "I couldn't find that app or file. Try its Start menu name or full path." : "Matching apps: "+string.Join(", ", choices)+". Type Open followed by the full name.";
                }
            }
            return "Opened "+target+".";
        }
        internal static string Volume(string command) {
            if(command.Contains("unmute"))return WindowsActions.Audio(mute:false);
            if(command.Contains("mute"))return WindowsActions.Audio(mute:true);
            return WindowsActions.Audio(delta:command.Contains("up")||command.Contains("increase")||command.Contains("louder")?5:-5);
        }
        internal static string Create(string kind,string target) {
            string path=Resolve(target);
            if(Directory.Exists(path)||File.Exists(path)) return "Already exists: "+path;
            if(kind=="folder") Directory.CreateDirectory(path); else using(File.Open(path,FileMode.CreateNew,FileAccess.Write)) {}
            return "Created "+path;
        }
        internal static void Recycle(string path) {
            if(File.Exists(path)) FileSystem.DeleteFile(path,UIOption.OnlyErrorDialogs,RecycleOption.SendToRecycleBin);
            else FileSystem.DeleteDirectory(path,UIOption.OnlyErrorDialogs,RecycleOption.SendToRecycleBin);
        }
        internal static List<string> Search(string query) {
            var parts=Regex.Split(query,@"\s+in\s+(?=[A-Z]:[\\/]|~\\)",RegexOptions.IgnoreCase);
            var roots=parts.Length==2 ? new[]{Resolve(parts[1])} : new[]{Documents,Path.Combine(Home,"Downloads"),Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)};
            var pending=new Queue<string>(roots.Distinct(StringComparer.OrdinalIgnoreCase));
            var matches=new List<string>();
            var timer=Stopwatch.StartNew();
            while(pending.Count>0 && matches.Count<40 && timer.Elapsed.TotalSeconds<8) {
                var dir=pending.Dequeue();
                try {
                    foreach(var child in new DirectoryInfo(dir).EnumerateFileSystemInfos()) {
                        if(child.Name.IndexOf(parts[0].Trim('"'),StringComparison.OrdinalIgnoreCase)>=0) matches.Add(child.FullName);
                        if(matches.Count>=40 || timer.Elapsed.TotalSeconds>=8) break;
                        if((child.Attributes & (FileAttributes.Directory|FileAttributes.ReparsePoint|FileAttributes.Hidden))==FileAttributes.Directory) pending.Enqueue(child.FullName);
                    }
                } catch(UnauthorizedAccessException) {} catch(IOException) {}
            }
            return matches;
        }
        internal static void StartAppId(string id){Process.Start("explorer.exe","shell:AppsFolder\\"+id);}
        static int AppScore(string name,string input){
            string key=Regex.Replace(name.ToLowerInvariant(),@"[^\p{L}\p{N}]","");
            string query=Regex.Replace(input.ToLowerInvariant(),@"[^\p{L}\p{N}]","");
            if(query.Length==0)return 0;
            if(key==query)return 1000;if(key.StartsWith(query))return 800;
            if(key.Contains(query))return 600;
            if(query.Length<3)return 0;
            int position=0,matched=0;
            foreach(char c in key){if(c==query[matched]&&++matched==query.Length)return 300-Math.Min(position,250);position++;}
            return 0;
        }
        internal static List<JObject> SearchApps(string query){
            query=Regex.Replace(query,@"^(?:find |search for |show me )?(?:an? |the )?(?:apps?|programs?)(?: called| named)?\s+","",RegexOptions.IgnoreCase).Trim();
            if(query.Length<1)return new List<JObject>();
            try{return Installed.Value.Select(k=>new{Entry=k,Score=AppScore(k.Key,query)}).Where(k=>k.Score>0).OrderByDescending(k=>k.Score).ThenBy(k=>k.Entry.Key.Length).Take(6).Select(k=>k.Entry)
                .Select(k=>new JObject{["kind"]="app",["name"]=k.Key,["path"]=k.Value,["excerpt"]="Installed application"}).ToList();}
            catch(Exception){return new List<JObject>();}
        }
    }
}

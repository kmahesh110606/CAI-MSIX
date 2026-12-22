using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Xml.Linq;
using Newtonsoft.Json.Linq;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;

namespace CaiDesktop {
    public partial class Desk {
        static readonly HttpClient WebClient=new HttpClient{Timeout=TimeSpan.FromSeconds(9)};
        void RenderResults(JArray results){
            var cards=new WrapPanel{Margin=new Thickness(12,4,12,10)};
            foreach(var item in results.OfType<JObject>().Take(40)){
                string kind=(string)item["kind"],path=(string)item["path"],name=(string)item["name"];
                if(kind=="download"){RenderDownload(item);continue;}
                if(kind=="draft"){RenderCodeDraft(item);continue;}
                if(kind=="agent_confirmation"){RenderAgentConfirmation();continue;}
                if(kind=="file_undo"){RenderFileUndo((string)item["key"],Transcript);continue;}
                if(kind=="insight"||kind=="status"||kind=="update"){RenderWindowsCard(item);continue;}
                if(kind=="image"){PictureCard(cards,item);continue;}
                if(kind=="bluetooth"){cards.Children.Add(DeviceCard(name,(string)item["category"],(int?)item["battery"]));continue;}
                if(kind=="web"||kind=="app"){
                    var summary=new StackPanel();summary.Children.Add(new TextBlock{Text=name,FontFamily=new FontFamily(kind=="web"?"Georgia":"Segoe UI"),FontSize=kind=="web"?19:15,FontWeight=FontWeights.SemiBold,Foreground=Brush("TextPrimary")});
                    summary.Children.Add(new TextBlock{Text=(string)item["excerpt"],Foreground=Brush("TextMuted"),FontSize=12});
                    var button=new Button{Content=summary,HorizontalContentAlignment=HorizontalAlignment.Left,Padding=new Thickness(13,8,13,8),ToolTip=path};
                    button.Click+=(s,e)=>{try{if(kind=="app"){RequireControls();Device.StartAppId(path);}else if(Uri.TryCreate(path,UriKind.Absolute,out var url)&&(url.Scheme=="https"||url.Scheme=="http"))Device.Launch(url.AbsoluteUri);}catch(Exception ex){Note("CAI",ex.Message);}};
                    Transcript.Children.Add(button);
                }else if(!string.IsNullOrWhiteSpace(path)&&state.AllowSearch)Result(path,(string)item["excerpt"]);
            }
            if(results.Any(x=>(string)x["kind"]=="image"))Transcript.Children.Add(new TextBlock{Text="Images   /   Wikimedia Commons",FontFamily=new FontFamily("Georgia"),FontStyle=FontStyles.Italic,FontSize=19,Foreground=Brush("TextAccent"),Margin=new Thickness(12,12,0,4)});
            if(cards.Children.Count>0)Transcript.Children.Add(cards);
        }
        async Task<bool> BluetoothRequest(string query){
            bool wifi=Regex.IsMatch(query,@"\b(wi[- ]?fi|wireless)\b",RegexOptions.IgnoreCase);
            string radioName=wifi?"Wi-Fi":"Bluetooth";
            bool mentions=wifi||Regex.IsMatch(query,@"\b(bluetooth|bt)\b",RegexOptions.IgnoreCase);
            bool list=Regex.IsMatch(query,@"\b(connected|paired|bluetooth|bt)\s+(?:bluetooth\s+)?devices?\b",RegexOptions.IgnoreCase)&&Regex.IsMatch(query,@"\b(show|list|which|what|connected|display)\b",RegexOptions.IgnoreCase);
            bool negative=Regex.IsMatch(query,@"\b(not|never|don't|without|how|why|if)\b",RegexOptions.IgnoreCase);
            bool off=Regex.IsMatch(query,@"\b(off|disable|deactivate)\b",RegexOptions.IgnoreCase);
            bool on=Regex.IsMatch(query,@"\b(on|enable|activate)\b",RegexOptions.IgnoreCase);
            bool set=mentions&&!negative&&(off!=on)&&Regex.IsMatch(query,@"\b(turn|switch|set|disable|enable|activate|deactivate|make|want)\b|^(bluetooth|bt|wi[- ]?fi|wireless)\s+(off|on)$",RegexOptions.IgnoreCase);
            if(!list&&!set)return false;RequireControls();
            var radios=(await Radio.GetRadiosAsync()).Where(r=>r.Kind==(wifi?RadioKind.WiFi:RadioKind.Bluetooth)).ToArray();
            if(radios.Length==0){Note("CAI","Windows did not report a "+radioName+" radio on this PC.");return true;}
            if(set){
                var desired=off?RadioState.Off:RadioState.On;
                if(radios.Any(r=>r.State!=desired)){
                    var access=await Radio.RequestAccessAsync();if(access!=RadioAccessStatus.Allowed){Note("CAI","Windows radio access: "+access+".");return true;}
                    foreach(var radio in radios.Where(r=>r.State!=desired)){
                        var changed=await radio.SetStateAsync(desired);if(changed!=RadioAccessStatus.Allowed){Note("CAI",radioName+" change was declined by Windows: "+changed+".");return true;}
                    }
                    for(int i=0;i<12&&radios.Any(r=>r.State!=desired);i++)await Task.Delay(120);
                }
                Note("CAI",radioName+" is **"+string.Join(", ",radios.Select(r=>r.State.ToString().ToLowerInvariant()).Distinct())+"**.");return true;
            }
            if(radios.All(r=>r.State!=RadioState.On)){Note("CAI","**Bluetooth is off.** There are no active Bluetooth connections.");return true;}
            var devices=new Dictionary<string,JObject>(StringComparer.OrdinalIgnoreCase);
            string[] props={"System.Devices.Aep.DeviceAddress","System.Devices.Aep.Category","System.Devices.BatteryLife","System.Devices.Aep.IsConnected"};
            foreach(var selector in new[]{BluetoothDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected),BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(BluetoothConnectionStatus.Connected)}){
                foreach(var dev in await DeviceInformation.FindAllAsync(selector,props,DeviceInformationKind.AssociationEndpoint)){
                    if(dev.Properties.TryGetValue(props[3],out var connected)&&connected is bool isConnected&&!isConnected)continue;
                    dev.Properties.TryGetValue(props[0],out var address);dev.Properties.TryGetValue(props[1],out var category);dev.Properties.TryGetValue(props[2],out var charge);
                    var key=address as string??dev.Id;int? level=int.TryParse(charge?.ToString(),out var n)&&n>=0&&n<=100?n:(int?)null;
                    var value=new JObject{["kind"]="bluetooth",["name"]=dev.Name,["category"]=category is string[] names?string.Join(" · ",names):category?.ToString()??"Bluetooth accessory",["battery"]=level};
                    if(!devices.ContainsKey(key)||level.HasValue)devices[key]=value;
                }
            }
            Note("CAI","### Connected Bluetooth devices\n"+(devices.Count==0?"No active devices reported by Windows.":devices.Count+" connected"),new JArray(devices.Values));return true;
        }
    }
}

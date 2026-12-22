using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace CaiDesktop {
    internal static class WindowsActions {
        [ComImport,Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]class DeviceEnumerator {}
        [ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDeviceEnumerator {
            void EnumAudioEndpoints(int flow,uint mask,out IntPtr list);
            void GetDefaultAudioEndpoint(int flow,int role,out IDevice endpoint);
        }
        [ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDevice {
            void Activate(ref Guid iid,uint context,IntPtr parameters,[MarshalAs(UnmanagedType.IUnknown)]out object result);
        }
        [ComImport,Guid("5CDF2C82-841E-4546-9722-0CF74078229A"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IVolume {
            void RegisterControlChangeNotify(IntPtr notify);
            void UnregisterControlChangeNotify(IntPtr notify);
            void GetChannelCount(out uint channels);
            void SetMasterVolumeLevel(float decibels,IntPtr context);
            void SetMasterVolumeLevelScalar(float level,IntPtr context);
            void GetMasterVolumeLevel(out float decibels);
            void GetMasterVolumeLevelScalar(out float level);
            void SetChannelVolumeLevel(uint channel,float decibels,IntPtr context);
            void SetChannelVolumeLevelScalar(uint channel,float level,IntPtr context);
            void GetChannelVolumeLevel(uint channel,out float decibels);
            void GetChannelVolumeLevelScalar(uint channel,out float level);
            void SetMute([MarshalAs(UnmanagedType.Bool)]bool mute,IntPtr context);
            void GetMute([MarshalAs(UnmanagedType.Bool)]out bool mute);
        }
        internal static string Audio(int? percent=null,bool? mute=null,int delta=0){
            IDeviceEnumerator devices=null;IDevice endpoint=null;object active=null;
            try{
                devices=(IDeviceEnumerator)new DeviceEnumerator();devices.GetDefaultAudioEndpoint(0,1,out endpoint);
                var iid=typeof(IVolume).GUID;endpoint.Activate(ref iid,23,IntPtr.Zero,out active);
                var audio=(IVolume)active;
                if(mute.HasValue)audio.SetMute(mute.Value,IntPtr.Zero);
                audio.GetMasterVolumeLevelScalar(out var volume);
                if(percent.HasValue||delta!=0)audio.SetMasterVolumeLevelScalar(Math.Max(0,Math.Min(1,percent.HasValue?percent.Value/100f:volume+delta/100f)),IntPtr.Zero);
                audio.GetMasterVolumeLevelScalar(out volume);audio.GetMute(out var muted);
                return "Volume is **"+Math.Round(volume*100)+"%**"+(muted?" · muted.":".");
            }finally{foreach(var obj in new object[]{active,endpoint,devices})if(obj!=null)Marshal.ReleaseComObject(obj);}
        }
        internal static string Brightness(int percent){
            using(var query=new ManagementObjectSearcher(@"root\WMI","SELECT * FROM WmiMonitorBrightnessMethods"))
            using(var objects=query.Get()){
                foreach(ManagementObject panel in objects){using(panel)panel.InvokeMethod("WmiSetBrightness",new object[]{(uint)0,(byte)percent});return "Brightness set to **"+percent+"%**.";}
            }
            return "Windows did not expose brightness controls for this display.";
        }

        [StructLayout(LayoutKind.Sequential)]struct ConnectArgs {
            public int Mode;[MarshalAs(UnmanagedType.LPWStr)]public string Profile;
            public IntPtr Ssid,Bssids;public int BssType;public uint Flags;
        }
        [DllImport("wlanapi.dll")]static extern uint WlanOpenHandle(uint version,IntPtr reserved,out uint negotiated,out IntPtr handle);
        [DllImport("wlanapi.dll")]static extern uint WlanCloseHandle(IntPtr handle,IntPtr reserved);
        [DllImport("wlanapi.dll")]static extern uint WlanEnumInterfaces(IntPtr handle,IntPtr reserved,out IntPtr list);
        [DllImport("wlanapi.dll")]static extern uint WlanGetProfileList(IntPtr handle,ref Guid id,IntPtr reserved,out IntPtr list);
        [DllImport("wlanapi.dll")]static extern uint WlanConnect(IntPtr handle,ref Guid id,ref ConnectArgs args,IntPtr reserved);
        [DllImport("wlanapi.dll")]static extern uint WlanQueryInterface(IntPtr handle,ref Guid id,int opcode,IntPtr reserved,out uint size,out IntPtr data,out int valueType);
        [DllImport("wlanapi.dll")]static extern uint WlanDisconnect(IntPtr handle,ref Guid id,IntPtr reserved);
        [DllImport("wlanapi.dll")]static extern void WlanFreeMemory(IntPtr data);
        static void Check(uint code){if(code!=0)throw new System.ComponentModel.Win32Exception((int)code);}
        static T WithWlan<T>(Func<IntPtr,Guid[],T> run){
            Check(WlanOpenHandle(2,IntPtr.Zero,out _,out var handle));IntPtr list=IntPtr.Zero;
            try{
                Check(WlanEnumInterfaces(handle,IntPtr.Zero,out list));var count=Marshal.ReadInt32(list);var interfaces=new Guid[count];
                for(int i=0;i<count;i++)interfaces[i]=Marshal.PtrToStructure<Guid>(IntPtr.Add(list,8+532*i));
                return run(handle,interfaces);
            }finally{if(list!=IntPtr.Zero)WlanFreeMemory(list);WlanCloseHandle(handle,IntPtr.Zero);}
        }
        static IEnumerable<string> ProfileNames(IntPtr handle,Guid id){
            if(WlanGetProfileList(handle,ref id,IntPtr.Zero,out var list)!=0)yield break;
            try{for(int i=0;i<Marshal.ReadInt32(list);i++)yield return Marshal.PtrToStringUni(IntPtr.Add(list,8+516*i));}
            finally{WlanFreeMemory(list);}
        }
        internal static string[] WifiProfiles()=>WithWlan((handle,interfaces)=>interfaces.SelectMany(i=>ProfileNames(handle,i)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
        internal static string[] MatchProfiles(string target,IEnumerable<string> names){
            var all=names.ToArray();var exact=all.Where(n=>n.Equals(target,StringComparison.OrdinalIgnoreCase)).ToArray();
            return exact.Length>0?exact:all.Where(n=>n.StartsWith(target,StringComparison.OrdinalIgnoreCase)).ToArray();
        }
        static string ConnectedProfile(IntPtr handle,Guid id){
            if(WlanQueryInterface(handle,ref id,7,IntPtr.Zero,out var size,out var data,out _)!=0)return null;
            try{return size>=520&&Marshal.ReadInt32(data)==1?Marshal.PtrToStringUni(IntPtr.Add(data,8)):null;}
            finally{WlanFreeMemory(data);}
        }
        internal static string Wifi(string action,string target=null)=>WithWlan((handle,interfaces)=>{
            if(interfaces.Length==0)return "Windows did not find a Wi-Fi adapter.";
            var current=interfaces.Select(i=>ConnectedProfile(handle,i)).FirstOrDefault(n=>n!=null);
            if(action=="status")return current==null?"Windows reports no active Wi-Fi profile.":"Connected to **"+current+"**.";
            if(action=="disconnect"){foreach(var item in interfaces){var id=item;Check(WlanDisconnect(handle,ref id,IntPtr.Zero));}return "Wi-Fi disconnect requested.";}
            var profiles=interfaces.SelectMany(i=>ProfileNames(handle,i)).Distinct(StringComparer.OrdinalIgnoreCase);
            var matches=MatchProfiles(target,profiles);
            if(matches.Length==0)return "Windows has no saved Wi-Fi profile matching **"+target+"**. Connect once in Windows to save its credentials.";
            if(matches.Length>1)return "Which Wi-Fi profile? "+string.Join(", ",matches)+".";
            var name=matches[0];
            if(string.Equals(name,current,StringComparison.OrdinalIgnoreCase))return "Already connected to **"+name+"**.";
            var adapter=interfaces.First(i=>ProfileNames(handle,i).Contains(name,StringComparer.OrdinalIgnoreCase));
            var args=new ConnectArgs{Mode=0,Profile=name,BssType=3};
            Check(WlanConnect(handle,ref adapter,ref args,IntPtr.Zero));
            for(int i=0;i<24;i++){if(string.Equals(name,ConnectedProfile(handle,adapter),StringComparison.OrdinalIgnoreCase))return "Connected to **"+name+"**.";System.Threading.Thread.Sleep(250);}
            return "Windows started connecting to **"+name+"**. Check that the network is in range.";
        });

        internal static readonly Regex ConnectPattern=new Regex(@"^(?:connect|join)\s+(?:me\s+)?(?:to\s+)?(?<network>.+?)(?:\s+(?:wi[- ]?fi|wireless|network))?$",RegexOptions.IgnoreCase);
        internal static readonly Regex LevelPattern=new Regex(@"^(?:(?:set|put|change|turn)\s+(?:the\s+)?)?(?<control>volume|brightness)\s+(?:(?:to|at)\s+)?(?<level>\d{1,3})\s*(?:%|percent)?$",RegexOptions.IgnoreCase);
    }
    public partial class Desk {
        async Task<string> NativeCommand(string query){
            var match=WindowsActions.LevelPattern.Match(query);
            if(match.Success){
                RequireControls();int level=int.Parse(match.Groups["level"].Value);if(level>100)return "Use a percentage from 0 to 100.";
                return await Task.Run(()=>match.Groups["control"].Value.Equals("volume",StringComparison.OrdinalIgnoreCase)?WindowsActions.Audio(percent:level):WindowsActions.Brightness(level));
            }
            if(Regex.IsMatch(query,@"^(?:(?:what is|show|check)\s+(?:the\s+)?(?:current\s+)?)?volume(?: level)?$",RegexOptions.IgnoreCase)){RequireControls();return await Task.Run(()=>WindowsActions.Audio());}
            if(Regex.IsMatch(query,@"^(?:unmute|mute)(?: (?:the )?(?:audio|volume|sound))?$",RegexOptions.IgnoreCase)){RequireControls();return await Task.Run(()=>WindowsActions.Audio(mute:query.StartsWith("mute",StringComparison.OrdinalIgnoreCase)));}
            if(Regex.IsMatch(query,@"^(?:disconnect(?: from)?\s+(?:wi[- ]?fi|wireless)|(?:show |check )?(?:current )?(?:wi[- ]?fi|wireless) (?:status|connection))$",RegexOptions.IgnoreCase)){
                RequireControls();return await Task.Run(()=>WindowsActions.Wifi(query.StartsWith("disconnect",StringComparison.OrdinalIgnoreCase)?"disconnect":"status"));
            }
            match=WindowsActions.ConnectPattern.Match(query);
            if(!match.Success||Regex.IsMatch(query,@"\b(?:bluetooth|headphones|printer)\b",RegexOptions.IgnoreCase))return null;
            RequireControls();string network=match.Groups["network"].Value.Trim().Trim('"');
            return await Task.Run(()=>WindowsActions.Wifi("connect",network));
        }
    }
}

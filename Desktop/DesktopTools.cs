using System;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace CaiDesktop {
    internal static class DesktopTools {
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        static extern IntPtr SendMessageTimeout(IntPtr hwnd,uint message,UIntPtr wParam,string value,uint flags,uint timeout,out UIntPtr result);
        internal static string SetAppearance(bool light){
            using(var key=Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")){
                key.SetValue("AppsUseLightTheme",light?1:0,RegistryValueKind.DWord);
                key.SetValue("SystemUsesLightTheme",light?1:0,RegistryValueKind.DWord);
            }
            SendMessageTimeout(new IntPtr(0xffff),0x1a,UIntPtr.Zero,"ImmersiveColorSet",2,180,out _);
            return light?"Switched Windows and apps to light mode.":"Switched Windows and apps to dark mode.";
        }
        internal static bool Appearance(string query,out bool light){
            light=false;
            if(Regex.IsMatch(query,@"^(how|why|what|when|if|explain)\b|\b(don't|do not|never)\b",RegexOptions.IgnoreCase))return false;
            var m=Regex.Match(query,@"\b(dark|light)\s+(mode|theme|appearance)\b",RegexOptions.IgnoreCase);
            if(!m.Success || !Regex.IsMatch(query,@"\b(turn|enable|disable|switch|use|set|change|activate|deactivate|go|make)\b",RegexOptions.IgnoreCase))return false;
            light=m.Groups[1].Value.Equals("light",StringComparison.OrdinalIgnoreCase) ^ Regex.IsMatch(query,@"\b(off|disable|deactivate)\b",RegexOptions.IgnoreCase);
            return true;
        }
    }
}


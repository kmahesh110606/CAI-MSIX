using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Newtonsoft.Json.Linq;

namespace CaiDesktop {
    public partial class Desk {
        [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr hwnd);
        [DllImport("user32.dll")]static extern IntPtr SetFocus(IntPtr hwnd);
        [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,IntPtr unused);
        [DllImport("kernel32.dll")]static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")]static extern bool AttachThreadInput(uint from,uint to,bool attach);
        static bool ShellHasFocus(){
            var foreground=GetForegroundWindow();if(foreground==IntPtr.Zero)return true;
            GetWindowThreadProcessId(foreground,out uint process);
            try{using(var app=System.Diagnostics.Process.GetProcessById((int)process)){
                return app.ProcessName=="SearchHost"||app.ProcessName=="SearchApp"||app.ProcessName=="StartMenuExperienceHost";
            }}catch(ArgumentException){return false;}
        }
        [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint process);
        void FocusFinder(){
            if(finder==null||!finder.IsVisible)return;
            var hwnd=new WindowInteropHelper(finder).Handle;var current=GetCurrentThreadId();
            var fg=GetWindowThreadProcessId(GetForegroundWindow(),IntPtr.Zero);
            bool attached=fg!=0&&fg!=current&&AttachThreadInput(current,fg,true);
            try{SetForegroundWindow(hwnd);finder.Activate();SetFocus(hwnd);FocusManager.SetFocusedElement(finder,findInput);Keyboard.Focus(findInput);}
            finally{if(attached)AttachThreadInput(current,fg,false);}
        }
        internal static JObject CommandResult(string query){
            var text=Device.Normalize(query);
            if(IntentRouter.IsCurrentBuild(text))return new JObject{["kind"]="command",["name"]="Windows build and updates",["path"]=query,["excerpt"]="Read this PC’s installed build and update information"};
            if(!Regex.IsMatch(text,@"^(?:(?:open|launch|start|bring up|pull up|connect|join|disconnect|mute|unmute|increase|decrease|turn|enable|disable|switch|raise|lower|set|pause|play|resume|show connected)\b|volume (?:up|down|level|[0-9]+)|brightness [0-9]+|(?:wi-?fi|wireless) status|(?:wi-?fi|bluetooth) (?:off|on)|make (?:it|my)|(?:louder|quieter)$)",RegexOptions.IgnoreCase))return null;
            return new JObject{["kind"]="command",["name"]=text,["path"]=query,["excerpt"]="Run with CAI on this PC"};
        }
        static FrameworkElement SearchStreak(){
            var gradient=new LinearGradientBrush();gradient.StartPoint=new Point(0,0);gradient.EndPoint=new Point(1,0);
            gradient.GradientStops.Add(new GradientStop(Colors.Transparent,0));gradient.GradientStops.Add(new GradientStop(Color.FromRgb(216,65,45),.5));gradient.GradientStops.Add(new GradientStop(Colors.Transparent,1));
            return new System.Windows.Shapes.Path{Data=Geometry.Parse("M0,2 Q50,-1.2 100,2 Q50,5.2 0,2Z"),Fill=gradient,Height=3,Stretch=Stretch.Fill,Margin=new Thickness(8,0,8,2)};
        }
        [StructLayout(LayoutKind.Sequential)]struct IconSize{public int Width,Height;}
        [ComImport,Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAppImageFactory{[PreserveSig]int GetImage(IconSize size,uint flags,out IntPtr bitmap);}
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,PreserveSig=true)]static extern int SHCreateItemFromParsingName(string name,IntPtr context,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out IAppImageFactory factory);
        [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr obj);
        static readonly Dictionary<string,BitmapSource> AppArt=new Dictionary<string,BitmapSource>();
        internal static BitmapSource AppImage(string id){
            if(AppArt.TryGetValue(id,out var cached))return cached;
            var iid=typeof(IAppImageFactory).GUID;IAppImageFactory factory=null;IntPtr bitmap=IntPtr.Zero;
            try{
                if(SHCreateItemFromParsingName(@"shell:AppsFolder\"+id,IntPtr.Zero,ref iid,out factory)!=0||factory==null)return null;
                if(factory.GetImage(new IconSize{Width=48,Height=48},4,out bitmap)!=0||bitmap==IntPtr.Zero)return null;
                var image=Imaging.CreateBitmapSourceFromHBitmap(bitmap,IntPtr.Zero,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());image.Freeze();
                if(AppArt.Count>200)AppArt.Clear();return AppArt[id]=image;
            }catch(COMException){return null;}finally{if(bitmap!=IntPtr.Zero)DeleteObject(bitmap);if(factory!=null)Marshal.ReleaseComObject(factory);}
        }
    }
}

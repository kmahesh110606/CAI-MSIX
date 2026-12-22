using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace CaiDesktop {
    public partial class Desk {
        [StructLayout(LayoutKind.Sequential)] struct XY{public int X,Y;}
        [StructLayout(LayoutKind.Sequential)] struct Region{public int Left,Top,Right,Bottom;}
        [StructLayout(LayoutKind.Sequential)] struct MonitorData{public int Size;public Region Bounds,Work;public int Flags;}
        [StructLayout(LayoutKind.Sequential)] struct Limits{public XY Reserved,MaxSize,MaxPosition,MinTrack,MaxTrack;}
        [DllImport("user32.dll")]static extern IntPtr MonitorFromWindow(IntPtr window,int flags);
        [DllImport("user32.dll")]static extern bool GetMonitorInfo(IntPtr monitor,ref MonitorData info);
        [DllImport("user32.dll")]static extern bool IsZoomed(IntPtr hWnd);
        [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr hWnd,out Region bounds);
        [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr hWnd,IntPtr after,int x,int y,int width,int height,uint flags);
        void EnsureMaximizedWorkArea(){
            if(state.Mode!="Window"||WindowState!=WindowState.Maximized)return;
            var hwnd=new WindowInteropHelper(this).Handle;
            if(hwnd==IntPtr.Zero||!IsZoomed(hwnd)||!GetWindowRect(hwnd,out var rect))return;
            var monitor=new MonitorData{Size=Marshal.SizeOf(typeof(MonitorData))};
            if(!GetMonitorInfo(MonitorFromWindow(hwnd,2),ref monitor))return;
            var work=monitor.Work;
            if(rect.Left==work.Left&&rect.Top==work.Top&&rect.Right==work.Right&&rect.Bottom==work.Bottom)return;
            SetWindowPos(hwnd,IntPtr.Zero,work.Left,work.Top,work.Right-work.Left,work.Bottom-work.Top,0x0004|0x0010|0x0200);
        }
        void QueueWorkAreaCheck()=>Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded,new Action(EnsureMaximizedWorkArea));
        static void SizeForMonitor(IntPtr window,IntPtr data){
            var monitor=new MonitorData{Size=Marshal.SizeOf(typeof(MonitorData))};
            if(!GetMonitorInfo(MonitorFromWindow(window,2),ref monitor))return;
            var limits=(Limits)Marshal.PtrToStructure(data,typeof(Limits));
            limits.MaxPosition=new XY{X=monitor.Work.Left-monitor.Bounds.Left,Y=monitor.Work.Top-monitor.Bounds.Top};
            limits.MaxSize=new XY{X=monitor.Work.Right-monitor.Work.Left,Y=monitor.Work.Bottom-monitor.Work.Top};
            Marshal.StructureToPtr(limits,data,false);
        }
        void CollapseToPane(object sender,RoutedEventArgs e)=>Layout("Sidebar");
        void PopOutPane(object sender,RoutedEventArgs e)=>Layout("Window");
        void UpdateCaption(){
            bool pane=state.Mode=="Sidebar";
            CollapseButton.Visibility=MinButton.Visibility=MaxButton.Visibility=pane?Visibility.Collapsed:Visibility.Visible;
            PopOutButton.Visibility=pane?Visibility.Visible:Visibility.Collapsed;
            bool max=WindowState==WindowState.Maximized;
            MaxButton.Content=FluentIcons.Create(max?"Restore":"Maximize",10,Brush("IconNeutral"));
            AutomationProperties.SetName(MaxButton,max?"Restore":"Maximize");MaxButton.ToolTip=max?"Restore":"Maximize";
        }
        void WebDraft(object sender,RoutedEventArgs e){var value=Prompt.Text;Draft("Search the web for "+value);}
        void EmojiMenu(object sender,RoutedEventArgs e){
            var menu=new ContextMenu{PlacementTarget=(Button)sender};int caret=Prompt.CaretIndex;
            foreach(var group in new[]{"🙂 😀 😊 😎 🤔","👍 👏 ❤️ 🔥 ✨","📌 📚 💡 🎯 ✅"}){
                var line=new StackPanel{Orientation=Orientation.Horizontal};foreach(var glyph in group.Split(' ')){
                    var b=new Button{Content=ColorEmoji.Glyph(glyph),ToolTip=glyph,Padding=new Thickness(7,4,7,4)};b.Click+=(a,z)=>{var pos=Math.Min(caret,Prompt.Text.Length);Prompt.Text=Prompt.Text.Insert(pos,glyph);menu.IsOpen=false;Prompt.Focus();Prompt.CaretIndex=pos+glyph.Length;};line.Children.Add(b);
                }menu.Items.Add(line);
            }menu.IsOpen=true;
        }
        internal static StackPanel DropLabel(string name){
            var row=new StackPanel{Orientation=Orientation.Horizontal};
            row.Children.Add(new TextBlock{Text=name,VerticalAlignment=VerticalAlignment.Center});
            var chevron=FluentIcons.Create("ChevronDown",10,Brush("TextMuted"));
            chevron.Margin=new Thickness(8,2,0,0);chevron.VerticalAlignment=VerticalAlignment.Center;
            row.Children.Add(chevron);
            return row;
        }
    }
}

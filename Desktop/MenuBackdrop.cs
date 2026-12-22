using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace CaiDesktop {
    public partial class App {
        [StructLayout(LayoutKind.Sequential)]struct Accent {public int State,Flags;public uint Tint;public int Animation;}
        [StructLayout(LayoutKind.Sequential)]struct Composition {public int Attribute;public IntPtr Data;public int Size;}
        [DllImport("user32.dll")]static extern int SetWindowCompositionAttribute(IntPtr hwnd,ref Composition data);
        void FrostMenu(object sender,RoutedEventArgs e){
            var menu=(ContextMenu)sender;
            if(!ThemePalette.TransparencyEnabled||!(PresentationSource.FromVisual(menu) is HwndSource source))return;
            var accent=new Accent{State=4,Tint=ThemePalette.IsLight?0xC8F5F5F5u:0xB8201C1Cu};int size=Marshal.SizeOf(accent);
            var ptr=Marshal.AllocHGlobal(size);
            try{
                Marshal.StructureToPtr(accent,ptr,false);
                var settings=new Composition{Attribute=19,Data=ptr,Size=size};SetWindowCompositionAttribute(source.Handle,ref settings);
            }catch(EntryPointNotFoundException){}finally{Marshal.FreeHGlobal(ptr);}
        }
    }
}

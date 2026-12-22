using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class KeyLauncher {
    [STAThread]
    static void Main(){
        string exe=Registry.GetValue(@"HKEY_CURRENT_USER\Software\CAI\Desktop","Executable",null) as string;
        if(!string.IsNullOrWhiteSpace(exe)&&File.Exists(exe))
            Process.Start(new ProcessStartInfo(exe,"--copilot"){UseShellExecute=false});
        else MessageBox.Show("Open CAI Desktop once to connect the keyboard action.","CAI Key");
    }
}

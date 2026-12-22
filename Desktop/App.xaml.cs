using System;
using System.Threading;
using System.Windows;

namespace CaiDesktop {
    public partial class App : Application {
        Mutex instance;
        EventWaitHandle activate,keyActivate;
        RegisteredWaitHandle listener,keyListener;
        protected override void OnStartup(StartupEventArgs e){
            string suffix=System.Security.Principal.WindowsIdentity.GetCurrent().User.Value;
            instance=new Mutex(true,@"Local\CAIDesktop-"+suffix,out bool first);
            activate=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\CAIDesktopActivate-"+suffix);
            keyActivate=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\CAIDesktopKey-"+suffix);
            bool fromKey=Array.IndexOf(e.Args,"--copilot")>=0;
            if(!first){(fromKey?keyActivate:activate).Set();Shutdown();return;}
            using(var reg=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\CAI\Desktop"))reg.SetValue("Executable",System.Reflection.Assembly.GetExecutingAssembly().Location);
            keyListener=ThreadPool.RegisterWaitForSingleObject(keyActivate,(s,t)=>Dispatcher.BeginInvoke(new Action(()=>{if(MainWindow is Desk desk)desk.FromKey();})),null,Timeout.Infinite,false);
            listener=ThreadPool.RegisterWaitForSingleObject(activate,(s,t)=>Dispatcher.BeginInvoke(new Action(()=>{
                if(MainWindow is Desk desk)desk.Recall();
            })),null,Timeout.Infinite,false);
            base.OnStartup(e);
        }
        protected override void OnExit(ExitEventArgs e){keyListener?.Unregister(null);keyActivate?.Dispose();listener?.Unregister(null);activate?.Dispose();instance?.Dispose();base.OnExit(e);}
    }
    public partial class Desk {
        internal void FromKey()=>CopilotInvoke();
        internal void Recall(){Layout(state.Mode=="Island"?"Window":state.Mode);}
    }
}

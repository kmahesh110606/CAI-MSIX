using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace CaiDesktop {
    // Windows reserves Win+C on some builds. Consume only the two documented
    // Copilot chords while the user has a CAI action selected.
    internal sealed class CopilotShortcut : IDisposable {
        readonly Action invoke;
        readonly Callback callback;
        IntPtr hook;
        int pressed;uint threadId;Thread pump;
        [DllImport("kernel32.dll")]static extern uint GetCurrentThreadId();
        [DllImport("user32.dll",SetLastError=true)]static extern bool PostThreadMessage(uint tid,uint msg,UIntPtr wp,IntPtr lp);
        delegate IntPtr Callback(int code,IntPtr message,IntPtr data);
        [DllImport("user32.dll",SetLastError=true)]static extern IntPtr SetWindowsHookEx(int kind,Callback proc,IntPtr module,uint thread);
        [DllImport("user32.dll")]static extern bool UnhookWindowsHookEx(IntPtr handle);
        [DllImport("user32.dll")]static extern IntPtr CallNextHookEx(IntPtr handle,int code,IntPtr message,IntPtr data);
        [DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")]static extern void keybd_event(byte key,byte scan,uint flags,UIntPtr extra);
        bool f23,winC,leftWin,rightWin,leftShift,rightShift;
        internal CopilotShortcut(Action invoke){this.invoke=invoke;callback=Handle;}
        internal bool Configure(bool physical,bool alternate){
            Dispose();f23=physical;winC=alternate;
            if(!f23&&!winC)return true;
            using(var ready=new ManualResetEventSlim()){
                pump=new Thread(()=>{
                    using(var context=new System.Windows.Forms.ApplicationContext()){
                        // Create a message queue before reporting that this hook is ready.
                        System.Windows.Forms.Application.OleRequired();
                        using(var control=new System.Windows.Forms.Control()){
                            var handle=control.Handle;threadId=GetCurrentThreadId();
                            hook=SetWindowsHookEx(13,callback,GetModuleHandle(null),0);ready.Set();
                            if(hook!=IntPtr.Zero){System.Windows.Forms.Application.Run(context);UnhookWindowsHookEx(hook);}
                            hook=IntPtr.Zero;threadId=0;
                        }
                    }
                }){IsBackground=true,Name="CAI keyboard shortcut"};pump.SetApartmentState(ApartmentState.STA);pump.Start();ready.Wait();return hook!=IntPtr.Zero;
            }
        }
        static bool Down(int key)=>(GetAsyncKeyState(key)&0x8000)!=0;
        internal static bool ModifiersHeld()=>Down(0x5B)||Down(0x5C)||Down(0x10);
        IntPtr Handle(int code,IntPtr message,IntPtr data){
            if(code>=0){
                int key=Marshal.ReadInt32(data),messageId=message.ToInt32();bool down=messageId==0x100||messageId==0x104;
                switch(key){case 0x5B:leftWin=down;break;case 0x5C:rightWin=down;break;case 0xA0:leftShift=down;break;case 0xA1:rightShift=down;break;}
                if((key==0x86&&f23)||(key==0x43&&winC)){
                    int msg=message.ToInt32();
                    if(pressed==key&&(msg==0x101||msg==0x105)){pressed=0;return (IntPtr)1;}
                    if((msg==0x100||msg==0x104)&&(leftWin||rightWin||Down(0x5B)||Down(0x5C))&&!Down(0x11)&&!Down(0x12)&&((key==0x86)==(leftShift||rightShift||Down(0x10)))){
                        if(pressed!=key){
                            pressed=key;
                            // Mark the Windows key as used so its release does not open the shell after we consume the chord.
                            keybd_event(0xE8,0,0,UIntPtr.Zero);keybd_event(0xE8,0,2,UIntPtr.Zero);invoke();
                        }return (IntPtr)1;
                    }
                }
            }
            return CallNextHookEx(hook,code,message,data);
        }
        public void Dispose(){var tid=threadId;if(tid!=0){PostThreadMessage(tid,0x12,UIntPtr.Zero,IntPtr.Zero);pump?.Join(750);}pressed=0;leftWin=rightWin=leftShift=rightShift=false;}
    }
}

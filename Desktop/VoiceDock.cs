using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Speech.Recognition;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace CaiDesktop
{
    internal sealed class VoiceDock
    {
        readonly DispatcherTimer clock = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(115) };
        readonly Action<System.Drawing.Icon> iconChanged;
        readonly Action<int> levelChanged;
        readonly System.Drawing.Icon[] frames = new System.Drawing.Icon[8];
        int tick, level;

        public VoiceDock(Action<System.Drawing.Icon> updateIcon, Action<int> updateLevel)
        {
            iconChanged = updateIcon;
            levelChanged = updateLevel;
            clock.Tick += (s,e) => Update();
            for (int i=0;i<frames.Length;i++) frames[i]=Frame(i);
        }
        static System.Drawing.Icon Frame(int index){
            using(var bmp=new Bitmap(32,32))using(var g=Graphics.FromImage(bmp)){
                g.SmoothingMode=SmoothingMode.AntiAlias;
                for(int i=0;i<6;i++){
                    int h=5+(int)(19*Math.Abs(Math.Sin(i*.94+index*.68)));
                    using(var pen=new System.Drawing.Pen(i==5?System.Drawing.Color.FromArgb(224,62,40):System.Drawing.Color.White,2.7f)){
                        pen.StartCap=pen.EndCap=LineCap.Round;g.DrawLine(pen,3+i*5,16-h/2,3+i*5,16+h/2);
                    }
                }
                var handle=bmp.GetHicon();try{using(var ico=System.Drawing.Icon.FromHandle(handle))return (System.Drawing.Icon)ico.Clone();}finally{Desk.DestroyIcon(handle);}
            }
        }
        public void Configure(bool listening)
        {
            if (listening == clock.IsEnabled) return;
            level = 0;
            if (listening) { clock.Start(); Update(); }
            else { clock.Stop(); iconChanged(null); levelChanged(0); }
        }
        public void Level(int value) => level = value;
        public void Finish()
        {
            clock.Stop();
            foreach (var frame in frames) frame.Dispose();
        }
        void Update()
        {
            tick = (tick + 1) % frames.Length;
            iconChanged(frames[(tick + level / 6) % frames.Length]);
            levelChanged(level);
        }
    }

    public partial class Desk
    {
        SpeechRecognitionEngine wake;
        VoiceDock dock;
        void UpdateDocks(bool listening){
            if (!listening) voiceLevel=0;
            UpdateVoiceButton();
            RefreshWidgetDock();
            dock.Configure(listening);
        }
        int voiceLevel;
        bool closing,modal;
        void UpdateVoiceLevel(int level){
            if(voiceLevel==level)return;
            voiceLevel=level;
            SyncWidgetState();
        }
        System.Drawing.Icon idleIcon;
        readonly System.Collections.Generic.Dictionary<IntPtr,BitmapSource> iconCache=new System.Collections.Generic.Dictionary<IntPtr,BitmapSource>();
        void ChangeIcon(System.Drawing.Icon value){
            var icon=value??idleIcon;
            if(icon==null)return;
            if(!iconCache.TryGetValue(icon.Handle,out var image)){
                image=Imaging.CreateBitmapSourceFromHIcon(icon.Handle,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());image.Freeze();iconCache[icon.Handle]=image;
            }
            Icon=image;tray.Icon=icon;
            if(TaskbarItemInfo==null)TaskbarItemInfo=new System.Windows.Shell.TaskbarItemInfo();
            TaskbarItemInfo.Overlay=value==null?null:image;
        }
        void Disarm(){
            var engine=wake;
            wake=null;
            if(engine==null)return;
            try{engine.RecognizeAsyncCancel();}
            catch(InvalidOperationException){}
            finally{engine.Dispose();}
        }
        void Arm(){
            if(!state.AllowMicrophone||closing||modal||!state.WakeEnabled||wake!=null||speech!=null||VoiceInProgress)return;
            try{
                wake=new SpeechRecognitionEngine();
                var grammar=new GrammarBuilder{Culture=wake.RecognizerInfo.Culture};
                grammar.Append(new Choices("hey kai","hey C A I"));
                wake.LoadGrammar(new Grammar(grammar));wake.SetInputToDefaultAudioDevice();
                var current=wake;
                wake.SpeechRecognized+=(s,e)=>{if(e.Result.Confidence>=.70)Dispatcher.BeginInvoke(new Action(()=>{if(current==wake&&!busy&&!modal)StartVoice();}));};
                wake.RecognizeAsync(RecognizeMode.Multiple);WakeStatus();
            }catch(Exception ex){Disarm();WakeStatus(ex.GetBaseException().Message);}
        }
    }
}

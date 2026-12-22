using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;

namespace CaiDesktop {
    public sealed class ResponseMotion : FrameworkElement {
        static readonly Pen Silver=Strand(1.4,Color.FromRgb(234,234,240));
        static readonly Pen LightSilver=Strand(1.4,Color.FromRgb(99,93,91));
        static readonly Pen Steel=Strand(1,Color.FromRgb(151,147,156));
        static readonly Pen Ruby=Strand(1.65,Color.FromRgb(216,64,43));
        readonly Stopwatch time=new Stopwatch();
        bool animating;long lastFrame;

        public ResponseMotion(){
            Width=112;Height=36;HorizontalAlignment=HorizontalAlignment.Left;
            IsHitTestVisible=false;AutomationProperties.SetName(this,"CAI is preparing a response");
            Loaded+=(s,e)=>{SystemParameters.StaticPropertyChanged+=SystemChanged;UpdateMotion();};
            Unloaded+=(s,e)=>{SystemParameters.StaticPropertyChanged-=SystemChanged;StopMotion();};
            IsVisibleChanged+=(s,e)=>UpdateMotion();
        }
        static Pen Strand(double width,Color color){
            var clear=Color.FromArgb(0,color.R,color.G,color.B);
            var gradient=new LinearGradientBrush{StartPoint=new Point(0,.5),EndPoint=new Point(1,.5)};
            gradient.GradientStops.Add(new GradientStop(clear,0));
            gradient.GradientStops.Add(new GradientStop(color,.25));
            gradient.GradientStops.Add(new GradientStop(color,.7));
            gradient.GradientStops.Add(new GradientStop(clear,1));
            var pen=new Pen(gradient,width){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
            pen.Freeze();return pen;
        }
        void SystemChanged(object sender,PropertyChangedEventArgs e){
            if(e.PropertyName==nameof(SystemParameters.ClientAreaAnimation))UpdateMotion();
        }
        void UpdateMotion(){
            if(!IsLoaded||!IsVisible||!SystemParameters.ClientAreaAnimation){StopMotion();return;}
            if(animating)return;
            animating=true;time.Start();CompositionTarget.Rendering+=Frame;
        }
        void StopMotion(){
            if(animating)CompositionTarget.Rendering-=Frame;
            animating=false;time.Reset();lastFrame=0;InvalidateVisual();
        }
        void Frame(object sender,EventArgs e){
            long now=time.ElapsedMilliseconds;
            if(now-lastFrame<32)return;
            lastFrame=now;InvalidateVisual();
        }
        protected override void OnRender(DrawingContext dc){
            base.OnRender(dc);
            double phase=time.Elapsed.TotalSeconds*2.9;
            DrawStrand(dc,Steel,phase+1.2,.64);
            DrawStrand(dc,ThemePalette.IsLight?LightSilver:Silver,phase,.93);
            DrawStrand(dc,Ruby,phase+2.65,.77);
        }
        void DrawStrand(DrawingContext dc,Pen pen,double phase,double amplitude){
            var curve=new StreamGeometry();
            using(var points=curve.Open()){
                for(int j=0;j<=64;j++){
                    double x=j/64.0;
                    double envelope=Math.Pow(Math.Sin(x*Math.PI),1.45);
                    double wave=Math.Sin(x*10.5-phase)+.22*Math.Sin(x*17.9+phase*.55);
                    var point=new Point(x*ActualWidth,ActualHeight*(.5+envelope*wave*.31*amplitude));
                    if(j==0)points.BeginFigure(point,false,false);else points.LineTo(point,true,false);
                }
            }
            dc.DrawGeometry(null,pen,curve);
        }
    }
}

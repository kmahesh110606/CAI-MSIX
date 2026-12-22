using System;
using System.Windows;
using System.Windows.Media;

namespace CaiDesktop {
    public sealed class Ribbon : FrameworkElement {
        public Ribbon(){
            RenderTransformOrigin=new Point(.5,.5);
            var scale=new ScaleTransform();RenderTransform=scale;
            IsVisibleChanged+=(s,e)=>{
                if(IsVisible && SystemParameters.ClientAreaAnimation){
                    var pulse=new System.Windows.Media.Animation.DoubleAnimation(.86,1.13,TimeSpan.FromSeconds(4.5)){
                        AutoReverse=true,RepeatBehavior=System.Windows.Media.Animation.RepeatBehavior.Forever,
                        EasingFunction=new System.Windows.Media.Animation.SineEase{EasingMode=System.Windows.Media.Animation.EasingMode.EaseInOut}};
                    scale.BeginAnimation(ScaleTransform.ScaleYProperty,pulse);
                }else scale.BeginAnimation(ScaleTransform.ScaleYProperty,null);
            };
        }
        protected override void OnRender(DrawingContext dc){
            double w=Math.Min(ActualWidth*.94,460),h=ActualHeight,x0=(ActualWidth-w)/2;
            for(int i=0;i<54;i++){
                double v=i/53.0;
                var geo=new StreamGeometry();
                using(var ctx=geo.Open())for(int j=0;j<=144;j++){
                    double t=j/144.0, envelope=Math.Pow(Math.Sin(Math.PI*t),.82);
                    double twist= Math.Cos(t*8.6+v*2.1-.8);
                    double y=.50+envelope*(.20*Math.Sin(7.3*t-.45)+.31*(v-.5)*twist+.13*Math.Sin(13*t+v*2.4));
                    var pt=new Point(x0+w*t,h*y);
                    if(j==0)ctx.BeginFigure(pt,false,false);else ctx.LineTo(pt,true,false);
                }
                var gradient=new LinearGradientBrush();
                gradient.StartPoint=new Point(0,0);gradient.EndPoint=new Point(1,0);
                byte shine=(byte)(70+175*Math.Pow(Math.Abs(Math.Cos(v*3.7)),1.4));
                var metal=Color.FromRgb(shine,shine,shine);
                gradient.GradientStops.Add(new GradientStop(Colors.Transparent,0));
                gradient.GradientStops.Add(new GradientStop(metal,.19));
                gradient.GradientStops.Add(new GradientStop(Color.FromRgb(53,49,50),.38));
                gradient.GradientStops.Add(new GradientStop(v>.91?Color.FromRgb(233,66,36):metal,.58));
                gradient.GradientStops.Add(new GradientStop(metal,.78));
                gradient.GradientStops.Add(new GradientStop(Colors.Transparent,1));
                dc.DrawGeometry(null,new Pen(gradient,i%7==0?1.15:.7),geo);
            }
        }
    }
}

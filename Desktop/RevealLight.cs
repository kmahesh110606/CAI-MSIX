using System;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace CaiDesktop {
    public sealed class RevealLight : FrameworkElement {
        FrameworkElement target;
        bool lit;
        readonly TranslateTransform location=new TranslateTransform();
        static readonly Brush Light = CreateLight();

        static Brush CreateLight(){
            var brush=new RadialGradientBrush();
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(39,226,215,232),0));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(23,221,203,226),.34));
            brush.GradientStops.Add(new GradientStop(Color.FromArgb(8,207,183,218),.7));
            brush.GradientStops.Add(new GradientStop(Colors.Transparent,1));
            brush.Freeze();
            return brush;
        }

        public RevealLight(){
            IsHitTestVisible=false;
            Opacity=0;
            RenderTransform=location;
            Loaded+=Attach;
            Unloaded+=Detach;
        }
        void Attach(object sender,RoutedEventArgs e){
            target=TemplatedParent as FrameworkElement??VisualTreeHelper.GetParent(this) as FrameworkElement;
            if(target==null)return;
            target.AddHandler(Mouse.PreviewMouseMoveEvent,new MouseEventHandler(Move),true);
            target.MouseEnter+=Move;
            target.MouseLeave+=Leave;
        }
        void Detach(object sender,RoutedEventArgs e){
            if(target!=null){
                target.RemoveHandler(Mouse.PreviewMouseMoveEvent,new MouseEventHandler(Move));
                target.MouseEnter-=Move;
                target.MouseLeave-=Leave;
                target=null;
            }
            lit=false;
            BeginAnimation(OpacityProperty,null);
            Opacity=0;
        }
        void Move(object sender,MouseEventArgs e){
            if(SystemParameters.HighContrast||TemplatedParent==null&&OverNestedButton(e.OriginalSource as DependencyObject)){
                Illuminate(false);
                return;
            }
            var pointer=e.GetPosition(target);
            location.X=pointer.X;
            location.Y=pointer.Y;
            Illuminate(true);
        }
        bool OverNestedButton(DependencyObject source){
            while(source!=null&&source!=target){
                if(source is ButtonBase)return true;
                if(source is Visual||source is System.Windows.Media.Media3D.Visual3D)source=VisualTreeHelper.GetParent(source);
                else if(source is FrameworkContentElement content)source=content.Parent;
                else return false;
            }
            return false;
        }
        void Leave(object sender,MouseEventArgs e)=>Illuminate(false);
        void Illuminate(bool visible){
            if(lit==visible)return;
            lit=visible;
            double current=Opacity, end=visible?1:0;
            BeginAnimation(OpacityProperty,null);
            Opacity=end;
            if(SystemParameters.ClientAreaAnimation)
                BeginAnimation(OpacityProperty,new DoubleAnimation(current,end,TimeSpan.FromMilliseconds(visible?95:145)){FillBehavior=FillBehavior.Stop});
        }
        protected override void OnRender(DrawingContext drawing){
            drawing.DrawEllipse(Light,null,new Point(),96,46);
        }
    }

    public static class InputHints {
        public static readonly DependencyProperty PlaceholderProperty=DependencyProperty.RegisterAttached(
            "Placeholder",typeof(string),typeof(InputHints),new PropertyMetadata(""));
        public static readonly DependencyProperty HasInputProperty=DependencyProperty.RegisterAttached(
            "HasInput",typeof(bool),typeof(InputHints),new PropertyMetadata(false));
        public static bool GetHasInput(DependencyObject item)=>(bool)item.GetValue(HasInputProperty);
        public static void SetHasInput(DependencyObject item,bool value)=>item.SetValue(HasInputProperty,value);
        public static string GetPlaceholder(DependencyObject item)=>(string)item.GetValue(PlaceholderProperty);
        public static void SetPlaceholder(DependencyObject item,string value)=>item.SetValue(PlaceholderProperty,value);
    }
}

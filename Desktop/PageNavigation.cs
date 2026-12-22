using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace CaiDesktop {
    public partial class Desk {
        void Breadcrumb(string parent,string child,Action back){
            var row=new WrapPanel{Margin=new Thickness(0,10,0,16)};
            var link=new Button{Content=parent,FontFamily=new FontFamily("Georgia"),FontSize=30,Padding=new Thickness(0,2,5,2),Margin=new Thickness(0),Foreground=Brush("TextSecondary")};
            AutomationProperties.SetName(link,"Back to "+parent);link.Click+=(s,e)=>back();row.Children.Add(link);
            var chevron=FluentIcons.Create("ChevronRight",13,Brush("TextMuted"));
            chevron.VerticalAlignment=VerticalAlignment.Center;chevron.Margin=new Thickness(10,0,15,0);row.Children.Add(chevron);
            row.Children.Add(new TextBlock{Text=child,FontFamily=new FontFamily("Georgia"),FontSize=31,FontStyle=FontStyles.Italic,Foreground=Brush("TextAccent"),VerticalAlignment=VerticalAlignment.Center});SettingsFields.Children.Add(row);
        }
        static string SectionIcon(string name){
            switch(name){
                case "Appearance":return "Theme";
                case "Chat and history":return "ChatHistory";
                case "Search":return "Search";
                case "Controls and permissions":return "ShieldLock";
                case "Startup":return "Power";
                case "Personalization":return "PersonEdit";
                case "Windows integration":return "WindowMultiple";
                case "Account and models":return "PersonKey";
                default:return "Settings";
            }
        }
        void SettingsEntry(string name,string summary,Action open){
            var row=new DockPanel();
            var chevron=FluentIcons.Create("ChevronRight",13,Brush("TextSecondary"));
            chevron.VerticalAlignment=VerticalAlignment.Center;chevron.Margin=new Thickness(10,0,1,0);
            DockPanel.SetDock(chevron,Dock.Right);row.Children.Add(chevron);
            var icon=FluentIcons.Create(SectionIcon(name),20,Brush("TextSecondary"));
            icon.VerticalAlignment=VerticalAlignment.Center;icon.Margin=new Thickness(1,0,16,0);row.Children.Add(icon);
            var text=new StackPanel();text.Children.Add(new TextBlock{Text=name,FontWeight=FontWeights.SemiBold,FontSize=16});text.Children.Add(new TextBlock{Text=summary,Foreground=Brush("TextSecondary"),FontSize=12,Margin=new Thickness(0,3,0,0)});row.Children.Add(text);
            var button=new Button{Content=row,HorizontalContentAlignment=HorizontalAlignment.Stretch,Background=Brush("Surface"),Margin=new Thickness(0,2,0,2),Padding=new Thickness(14,12,14,12)};AutomationProperties.SetName(button,name);button.Click+=(s,e)=>open();SettingsFields.Children.Add(button);
        }
    }
}

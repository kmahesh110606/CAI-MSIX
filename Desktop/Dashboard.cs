using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;

namespace CaiDesktop {
    public partial class Desk {
        static UIElement DashboardIcon(string glyph,double size,string color){
            var path=FluentIcons.Create(glyph,size,Brush(color));
            path.VerticalAlignment=VerticalAlignment.Center;
            return path;
        }

        static Button DashboardRow(string label,string detail,string glyph,Action click){
            var row=new DockPanel{LastChildFill=true};
            var symbol=DashboardIcon(glyph,16,"#CBC8D0");
            ((FrameworkElement)symbol).Margin=new Thickness(2,0,12,0);
            row.Children.Add(symbol);
            var copy=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
            copy.Children.Add(new TextBlock{Text=label,TextTrimming=TextTrimming.CharacterEllipsis,TextWrapping=TextWrapping.NoWrap,Foreground=Brush("TextPrimary")});
            if(!string.IsNullOrEmpty(detail))copy.Children.Add(new TextBlock{Text=detail,FontSize=11,Foreground=Brush("TextMuted"),TextTrimming=TextTrimming.CharacterEllipsis,TextWrapping=TextWrapping.NoWrap});
            row.Children.Add(copy);
            var button=new Button{Content=row,Padding=new Thickness(8,6,8,6),Margin=new Thickness(0,1,0,0),HorizontalContentAlignment=HorizontalAlignment.Stretch,ToolTip=label};
            button.Click+=(s,e)=>click();AutomationProperties.SetName(button,label);return button;
        }

        static Border DashboardGroup(string title,string glyph,Action open,StackPanel entries){
            var group=new StackPanel();
            var heading=new DockPanel();var chevron=DashboardIcon("ChevronRight",11,"#9C969E");
            DockPanel.SetDock(chevron,Dock.Right);heading.Children.Add(chevron);
            var icon=DashboardIcon(glyph,17,"#D68D9E");
            ((FrameworkElement)icon).Margin=new Thickness(1,0,10,0);heading.Children.Add(icon);
            heading.Children.Add(new TextBlock{Text=title,Foreground=Brush("TextAccent"),FontStyle=FontStyles.Italic,FontFamily=new FontFamily("Georgia"),FontSize=19,VerticalAlignment=VerticalAlignment.Center});
            var link=new Button{Content=heading,HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new Thickness(8,5,8,5),Margin=new Thickness(0,0,0,5)};
            AutomationProperties.SetName(link,title);link.Click+=(s,e)=>open();group.Children.Add(link);group.Children.Add(entries);
            var layers=new Grid{Background=Brushes.Transparent};
            layers.Children.Add(new Border{CornerRadius=new CornerRadius(10),Background=new LinearGradientBrush(Brush("SurfaceRaised").Color,Brush("Surface").Color,48)});
            layers.Children.Add(new RevealLight());group.Margin=new Thickness(14);layers.Children.Add(group);
            return new Border{Child=layers,Margin=new Thickness(0,0,0,16),CornerRadius=new CornerRadius(10)};
        }

        void RenderDashboard(){
            Page("Home");SettingsFields.Children.Clear();
            var hero=new Grid{Margin=new Thickness(24,10,24,8)};
            hero.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(3,GridUnitType.Star)});
            hero.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(2,GridUnitType.Star)});
            var title=new TextBlock{FontSize=41,FontStyle=FontStyles.Italic,Foreground=Brush("TextAccent"),FontFamily=new FontFamily("Georgia"),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,8,0,8),TextWrapping=TextWrapping.Wrap};
            title.Inlines.Add(new Run("What would you like to do?"));
            var ribbon=new Ribbon{Height=104,VerticalAlignment=VerticalAlignment.Center,IsHitTestVisible=false};
            Grid.SetColumn(ribbon,1);hero.Children.Add(ribbon);hero.Children.Add(title);
            var studio=new StackPanel();studio.Children.Add(hero);
            if(Prompt.IsKeyboardFocusWithin)System.Windows.Input.Keyboard.ClearFocus();
            ContentArea.Children.Remove(ComposerHost);Composer.Margin=new Thickness(22,0,22,20);studio.Children.Add(ComposerHost);Composer.Visibility=Visibility.Visible;
            var backdrop=new LinearGradientBrush(Brush("SurfaceTint").Color,Brush("SurfaceSunken").Color,21);
            SettingsFields.Children.Add(new Border{Child=studio,Background=backdrop,CornerRadius=new CornerRadius(11),Margin=new Thickness(0,7,0,17)});

            var suggestions=new WrapPanel{Margin=new Thickness(0,0,0,12)};
            var history=state.Space.History;
            Button Suggest(string name,string glyph,Action action){
                var button=DashboardRow(name,null,glyph,action);button.Background=Brush("Surface");button.Padding=new Thickness(10,6,10,6);button.Margin=new Thickness(0,2,7,2);suggestions.Children.Add(button);
                return button;
            }
            void PromptFor(string text){if(!busy){ChatPage();Draft(text);}}
            void Actions(string label,string glyph,params (string label,Action run)[] choices){
                Button anchor=null;
                anchor=Suggest(label,glyph,()=>{
                    var menu=new ContextMenu{PlacementTarget=anchor,Placement=PlacementMode.Bottom};
                    foreach(var choice in choices){
                        var option=new MenuItem{Header=choice.label};
                        option.Click+=(s,e)=>choice.run();
                        menu.Items.Add(option);
                    }
                    menu.IsOpen=true;
                });
            }
            if(state.AllowSearch)Suggest("Search","Search",OpenFinder);
            if(state.AllowWeb)Suggest("Browse","Globe",()=>PromptFor("Search the web for "));
            if(state.AllowMicrophone)Suggest("Ask","Mic",StartVoice);
            if(state.AllowDocuments){
                Actions("Draft","Document",
                    ("Word document",()=>PromptFor("Create a Word document: ")),
                    ("PDF",()=>PromptFor("Create a PDF: ")),
                    ("Source files",()=>PromptFor("Draft source files for ")));
                Actions("Merge","Folder",
                    ("PDFs",()=>_=Run("Merge PDFs")),
                    ("Word documents",()=>_=Run("Merge Word documents")));
                Actions("Edit","OpenInNew",
                    ("Open PDF or Word document in its editor",()=>_=Run("Open documents for editing")),
                    ("Rotate PDF pages clockwise",()=>_=Run("Rotate PDF pages clockwise")),
                    ("Replace text in Word",()=>PromptFor("Replace text in Word: \"old text\" with \"new text\"")));
                Actions("Compress","Download",
                    ("PDFs",()=>_=Run("Compress PDFs")),
                    ("Images",()=>_=Run("Compress images")));
            }
            SettingsFields.Children.Add(suggestions);

            var workspaces=new StackPanel();
            var subjects=state.Space.Subjects.OrderByDescending(n=>n.Id==state.Space.ActiveSubject)
                .ThenByDescending(n=>history.Where(c=>c.SubjectId==n.Id).Select(c=>c.Updated).DefaultIfEmpty().Max()).ThenBy(n=>n.Name).Take(2).ToArray();
            foreach(var subject in subjects){
                var parent=state.Space.Subjects.FirstOrDefault(n=>n.Id==subject.Parent);
                workspaces.Children.Add(DashboardRow(subject.Name,parent?.Name??"Workspace","Folder",()=>ChangeSubject(subject.Id)));
            }
            if(subjects.Length==0)workspaces.Children.Add(DashboardRow("Create a workspace","Keep instructions and files together","Add",SubjectsPage));
            var agents=new StackPanel();
            var active=state.Space.Agents.Where(a=>a.Enabled).OrderBy(a=>a.Next).Take(2).ToArray();
            foreach(var job in active)agents.Children.Add(DashboardRow(job.Name??job.App,"Next run "+job.Next.ToLocalTime().ToString("t"),"Clock",AgentPage));
            if(active.Length==0)agents.Children.Add(DashboardRow("Set up an agent","No agents are scheduled","Add",AgentPage));
            var recent=new StackPanel();
            foreach(var conversation in history.Take(5)){
                var summary=((string)conversation.Messages.LastOrDefault()?["content"]??"").Replace("\r"," ").Replace("\n"," ").Trim();
                var detail=conversation.Updated.ToString("MMM d")+(summary.Length==0?"":"   ·   "+summary);
                recent.Children.Add(DashboardRow(conversation.Title,detail,"Chat",()=>OpenConversation(conversation)));
            }
            if(!history.Any())recent.Children.Add(DashboardRow("Start a conversation","Saved chats will appear here","Add",()=>{if(!busy){ResetChat();ChatPage();}}));
            var feed=new Grid();
            feed.ColumnDefinitions.Add(new ColumnDefinition());feed.ColumnDefinitions.Add(new ColumnDefinition());
            feed.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});feed.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            var recentCard=DashboardGroup("Recent conversations","History",HistoryPage,recent);
            var side=new StackPanel();
            side.Children.Add(DashboardGroup("Continue a workspace","Folder",SubjectsPage,workspaces));
            side.Children.Add(DashboardGroup("Running agents","Bot",AgentPage,agents));
            feed.Children.Add(recentCard);feed.Children.Add(side);SettingsFields.Children.Add(feed);
            void ResizeHome(double width){
                bool stacked=width<680;
                feed.ColumnDefinitions[0].Width=new GridLength(stacked?1:3,GridUnitType.Star);
                feed.ColumnDefinitions[1].Width=stacked?new GridLength(0):new GridLength(2,GridUnitType.Star);
                Grid.SetColumn(side,stacked?0:1);Grid.SetRow(side,stacked?1:0);
                side.Margin=stacked?new Thickness(0):new Thickness(16,0,0,0);
                ribbon.Visibility=width<500?Visibility.Collapsed:Visibility.Visible;
                Grid.SetColumnSpan(title,width<500?2:1);title.FontSize=width<500?28:40;
            }
            ResizeHome(SettingsFields.ActualWidth);hero.SizeChanged+=(s,e)=>ResizeHome(e.NewSize.Width);
        }

        // Schematic previews use actual layout primitives and scale with the settings page.
        internal UIElement SettingIllustration(string setting){
            var scenes=new UniformGrid{Rows=1,Columns=2};
            void Example(string label,string motif){
                var drawing=new Canvas{Width=154,Height=66,ClipToBounds=true,Background=Brush("SurfaceSunken")};
                void Rect(double x,double y,double w,double h,string fill,double radius=3){
                    var shape=new Rectangle{Width=w,Height=h,RadiusX=radius,RadiusY=radius,Fill=Brush(fill)};
                    Canvas.SetLeft(shape,x);Canvas.SetTop(shape,y);drawing.Children.Add(shape);
                }
                void Glyph(string g,double x,double y,double size=18){
                    var symbol=DashboardIcon(g,size,"#D9D3D9");Canvas.SetLeft(symbol,x);Canvas.SetTop(symbol,y);drawing.Children.Add(symbol);
                }
                const string ink="#84818B",shade="#333239",silver="#D8D1D7",accent="#CC4630";
                switch(motif){
                    case "light":
                        Rect(0,0,154,66,"#FAF8F5");Rect(10,10,20,46,"#DDD5CF");Rect(37,13,58,4,"#514643");
                        Rect(37,25,101,21,"#EFE8E3");Rect(53,44,67,1,accent);break;
                    case "oled":case "graphite":
                        Rect(0,0,154,66,motif=="oled"?"#030304":"#333337");Rect(10,10,20,46,shade);
                        Rect(37,13,58,4,silver);Rect(37,25,101,21,motif=="oled"?"#242428":"#48484C");Rect(53,44,67,1,accent);break;
                    case "names":case "contents":
                        Rect(10,9,134,15,shade);Glyph("Search",15,10,11);Rect(33,15,47,2,ink);
                        for(int i=0;i<2;i++){Glyph("Document",14,30+i*14,11);Rect(33,32+i*14,65-i*12,3,silver);if(motif=="contents")Rect(33,38+i*14,80-i*7,2,accent);}break;
                    case "sidebar":case "taskbar":
                        Rect(9,7,136,51,shade);Rect(14,11,126,37,"#19191D");
                        if(motif=="sidebar"){Rect(14,11,31,37,"#504850");Rect(44,11,2,37,accent);Rect(51,14,81,31,"#26252B");}
                        else{Rect(14,49,126,5,ink);Rect(15,47,24,8,accent);Rect(48,43,47,4,silver);}
                        break;
                }
                var frame=new Border{CornerRadius=new CornerRadius(6),Background=Brush("SurfaceSunken"),BorderThickness=new Thickness(1),BorderBrush=Brush((motif=="oled"&&state.Theme=="OLED"||motif=="graphite"&&state.Theme=="Graphite"||motif=="light"&&state.Theme=="Light"||motif=="contents"&&state.IndexContents||motif=="names"&&!state.IndexContents)?"FocusBorder":"BorderSubtle"),Padding=new Thickness(4),Child=new Viewbox{Child=drawing,Height=65,Stretch=Stretch.Uniform}};
                var stack=new StackPanel{Margin=new Thickness(0,0,10,0)};stack.Children.Add(frame);stack.Children.Add(new TextBlock{Text=label,FontSize=11,Foreground=Brush("TextSecondary"),Margin=new Thickness(3,4,0,0)});scenes.Children.Add(stack);
            }
            switch(setting){
                case "Theme":Example("OLED","oled");Example("Graphite","graphite");Example("Light","light");scenes.Columns=3;break;
                case "Search file contents":Example("File names","names");Example("File contents","contents");break;
                case "Workspace":Example("Docked sidebar","sidebar");break;
                case "Taskbar appearance":Example("Taskbar launcher","taskbar");break;
                default:return null;
            }
            if(scenes.Children.Count==1)scenes.Columns=1;
            return new Border{Padding=new Thickness(12,10,2,10),CornerRadius=new CornerRadius(12),Background=Brush("Surface"),Child=scenes,Margin=new Thickness(1,0,0,12),HorizontalAlignment=HorizontalAlignment.Left,MaxWidth=440};
        }
    }
}

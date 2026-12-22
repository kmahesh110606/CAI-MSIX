using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Newtonsoft.Json.Linq;
using Microsoft.Win32;

namespace CaiDesktop {
    internal sealed class Subject {
        public string Id=Guid.NewGuid().ToString("N"), Name="",Parent="",Instructions="",LastChatId="";
        public DateTime LastVisitUtc;
        public List<BriefFile> BriefFiles=new List<BriefFile>();
    }

    public partial class Desk {
        Subject CurrentSubject=>FindSubject(state,state.Space.ActiveSubject);
        static Subject FindSubject(State owner,string id)=>owner.Space.Subjects.FirstOrDefault(item=>item.Id==id);

        internal static Subject[] SubjectChain(State owner,string id)
        {
            var nodes=new Stack<Subject>();
            var seen=new HashSet<string>(StringComparer.Ordinal);
            for(var subject=FindSubject(owner,id);subject!=null&&seen.Add(subject.Id);subject=FindSubject(owner,subject.Parent))
                nodes.Push(subject);
            return nodes.ToArray();
        }

        static string SubjectPath(State owner,Subject subject)
        {
            var parts=SubjectChain(owner,subject.Id).Select(node=>Guid.Parse(node.Id).ToString("N")).ToArray();
            return Path.Combine(DataDir,"Workspaces",Hash(owner.Email??""),Path.Combine(parts));
        }

        static string SubjectLabel(State owner,string id)
        {
            var chain=SubjectChain(owner,id);
            return chain.Length==0?"General chat":string.Join(" › ",chain.Select(node=>node.Name));
        }

        static bool IsParentScope(State owner,string parentScope,string subjectId)
        {
            return (parentScope??"")== (subjectId??"") ||
                !string.IsNullOrEmpty(parentScope)&&SubjectChain(owner,subjectId).Any(item=>item.Id==parentScope);
        }

        static IEnumerable<Conversation> ParentChats(State owner,string subjectId,string parentChatId)
        {
            var seen=new HashSet<string>(StringComparer.Ordinal);
            while(!string.IsNullOrEmpty(parentChatId)&&seen.Add(parentChatId))
            {
                var parent=owner.Space.History.FirstOrDefault(chat=>chat.Id==parentChatId);
                if(parent==null||!IsParentScope(owner,parent.SubjectId,subjectId))yield break;
                yield return parent;
                parentChatId=parent.ParentChatId;
            }
        }

        static readonly HashSet<string> TopicStopWords=new HashSet<string>(
            new[]{"the","that","there","this","these","what","where","how","about","can","could","would","with","from","have","please","tell","more","previous","earlier","chat","chats","time"},
            StringComparer.OrdinalIgnoreCase);

        static string SubjectContext(State owner,string query,string subjectId,string parentChatId=null)
        {
            var chain=SubjectChain(owner,subjectId);
            var context=new StringBuilder();
            var references=new List<(int score,int depth,string name,string text)>();
            var words=Regex.Matches(query??"",@"[\p{L}\p{N}]{3,}").Cast<Match>().Select(match=>match.Value)
                .Where(word=>!TopicStopWords.Contains(word)).Distinct(StringComparer.OrdinalIgnoreCase).Take(20).ToArray();
            int MatchScore(string text)=>words.Count(word=>text.IndexOf(word,StringComparison.OrdinalIgnoreCase)>=0);
            var labels=new List<string>();
            int instructionLimit=chain.Length==0?0:Math.Min(850,Math.Max(120,2400/chain.Length));
            foreach(var node in chain)
            {
                labels.Add(node.Name);
                var directory=SubjectPath(owner,node);
                var instructions=Path.Combine(directory,"instructions.md");
                var text=owner.AllowDocuments&&File.Exists(instructions)?ReadLimited(instructions,instructionLimit):(node.Instructions??"");
                context.AppendLine("Workspace: "+string.Join(" › ",labels));
                if(!string.IsNullOrWhiteSpace(text))context.AppendLine(text.Substring(0,Math.Min(instructionLimit,text.Length)));
                var folder=Path.Combine(directory,"references");
                if(!owner.AllowDocuments||!Directory.Exists(folder))continue;
                foreach(var file in Directory.EnumerateFiles(folder).Take(60))
                {
                    var name=Path.GetFileName(file);
                    var excerpt=Path.Combine(directory,"excerpts",name+".txt");
                    bool cached=File.Exists(excerpt);
                    if((name.EndsWith(".pdf",StringComparison.OrdinalIgnoreCase)||name.EndsWith(".docx",StringComparison.OrdinalIgnoreCase))&&!cached)continue;
                    var reference=ReadLimited(cached?excerpt:file,60000);
                    for(int offset=0;offset<reference.Length;offset+=850)
                    {
                        var part=reference.Substring(offset,Math.Min(850,reference.Length-offset));
                        references.Add((MatchScore(name+" "+part),labels.Count,node.Name+" › "+name,part));
                    }
                }
            }

            var parentChats=ParentChats(owner,subjectId,parentChatId).Take(4).ToArray();
            var explicitParents=new HashSet<string>(parentChats.Select(chat=>chat.Id));
            foreach(var parent in parentChats.AsEnumerable().Reverse())AppendConversation(context,"Parent chat",parent,2,260);
            var ancestors=new HashSet<string>(chain.Take(Math.Max(0,chain.Length-1)).Select(node=>node.Id));
            var askingForPrevious=Regex.IsMatch(query??"",@"\b(earlier|previous|last time|past chats|we discussed)\b",RegexOptions.IgnoreCase);
            var relevantParents=owner.Space.History
                .Where(chat=>ancestors.Contains(chat.SubjectId??"")&&string.IsNullOrEmpty(chat.ParentChatId)&&!explicitParents.Contains(chat.Id))
                .Select(chat=>new { Chat=chat, Score=MatchScore(chat.Title+" "+ConversationExcerpt(chat,4,350)) })
                .Where(item=>item.Score>0||askingForPrevious)
                .OrderByDescending(item=>item.Score).ThenByDescending(item=>item.Chat.Updated).Take(2);
            foreach(var entry in relevantParents)AppendConversation(context,"Ancestor workspace chat ("+SubjectLabel(owner,entry.Chat.SubjectId)+")",entry.Chat,2,260);
            foreach(var hit in references.OrderByDescending(item=>item.score).ThenByDescending(item=>item.depth).Take(3))
                context.AppendLine("Reference ["+hit.name+"]: "+hit.text.Substring(0,Math.Min(520,hit.text.Length)));
            return context.ToString();
        }

        static string ConversationExcerpt(Conversation conversation,int count,int limit)
        {
            return string.Join("\n",(conversation.Messages??new JArray()).Reverse().Take(count).Reverse().Select(message=>
            {
                var entry=(string)message["content"]??"";
                return ((string)message["role"]=="user"?"You: ":"CAI: ")+entry.Substring(0,Math.Min(limit,entry.Length));
            }));
        }

        static void AppendConversation(StringBuilder context,string label,Conversation conversation,int count,int limit)
        {
            context.AppendLine(label+": "+conversation.Title);
            context.AppendLine(ConversationExcerpt(conversation,count,limit));
        }

        static string ReadLimited(string path,int limit){using(var r=File.OpenText(path)){var chars=new char[limit];return new string(chars,0,r.ReadBlock(chars,0,limit));}}
        internal static string GetSubjectContext(State owner,string query,string subjectId,string parentChatId)=>SubjectContext(owner,query,subjectId,parentChatId);

        static string TranscriptPath(State owner,Conversation chat,string subjectId)
        {
            var subject=FindSubject(owner,subjectId);
            return subject==null||!Guid.TryParse(chat.Id,out _)?null:Path.Combine(SubjectPath(owner,subject),"chats",chat.Id+".md");
        }

        static string TranscriptText(Conversation conversation)
        {
            var body=new StringBuilder("# "+conversation.Title+"\n\n");
            foreach(var message in conversation.Messages??new JArray())
                body.AppendLine("## "+((string)message["role"]=="user"?"You":"CAI")+"\n\n"+(string)message["content"]+"\n");
            return body.ToString();
        }

        void SaveSubjectChat(Conversation chat)
        {
            var path=TranscriptPath(state,chat,chat.SubjectId);
            if(path==null)return;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            AtomicText(path,TranscriptText(chat));
        }
        internal static void AtomicText(string path,string body){
            var tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                File.WriteAllText(tmp,body);
                if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
            }finally{File.Delete(tmp);}
        }
        void ChangeSubject(string id){
            if(busy)return;
            state.Space.ActiveSubject=FindSubject(state,id)?.Id??"";state.Save();SubjectsPage();
        }
        static TextBox Field(string label,string text="",bool multiline=false){
            var field=new TextBox{Text=text,MinHeight=multiline?75:36,MaxLength=multiline?1500:80,AcceptsReturn=multiline,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,5)};
            InputHints.SetPlaceholder(field,label);AutomationProperties.SetName(field,label);return field;
        }
        string expandedWorkspaceContext;
        static Border WorkspaceCard(Panel content,double padding=14)
        {
            return new Border { Child=content, CornerRadius=new CornerRadius(12), Padding=new Thickness(padding),
                Background=new LinearGradientBrush(Brush("Surface").Color,Brush("Surface").Color,24) };
        }

        static TextBlock WorkspaceSectionTitle(string title)
        {
            return new TextBlock { Text=title, Foreground=Brush("TextAccent"), FontFamily=new FontFamily("Georgia"),
                FontSize=19, FontStyle=FontStyles.Italic, Margin=new Thickness(4,0,4,6),TextWrapping=TextWrapping.Wrap };
        }

        Button WorkspaceAction(string glyph,string label,Action action)
        {
            var button=DashboardRow(label,null,glyph,action);
            button.Padding=new Thickness(10,7,10,7);
            button.Margin=new Thickness(0,0,5,0);
            return button;
        }

        void SubjectsPage()
        {
            if(busy)return;
            var current=CurrentSubject;
            var scope=current?.Id??"";
            StartBriefVisit(current);
            if(chatSubjectId!=scope||log.Count>0||!string.IsNullOrEmpty(chatParentId))ResetChat(scope);
            Page("Workspaces");
            SettingsFields.Children.Clear();
            var upper=SubjectChain(state,scope);
            var children=state.Space.Subjects.Where(node=>(node.Parent??"")==scope).OrderBy(node=>node.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();

            if(upper.Length>0)
            {
                var trail=new WrapPanel { Margin=new Thickness(0,0,0,10) };
                Button Crumb(string name,Action open)
                {
                    var button=new Button{Content=name,Padding=new Thickness(5,4,5,4),Margin=new Thickness(0),Foreground=Brush("TextSecondary"),FontSize=12};
                    button.Click+=(s,e)=>open();
                    AutomationProperties.SetName(button,"Back to "+name);
                    return button;
                }
                trail.Children.Add(Crumb("Workspaces",()=>ChangeSubject("")));
                foreach(var node in upper.Take(upper.Length-1))
                {
                    trail.Children.Add(new TextBlock{Text="›",VerticalAlignment=VerticalAlignment.Center,Foreground=Brush("TextMuted")});
                    trail.Children.Add(Crumb(node.Name,()=>ChangeSubject(node.Id)));
                }
                SettingsFields.Children.Add(trail);
            }

            var headline=new StackPanel();
            var heading=new DockPanel();
            var crest=FluentIcons.Create("Folder",25,Brush("TextAccent"));
            crest.VerticalAlignment=VerticalAlignment.Center;crest.Margin=new Thickness(0,0,13,0);
            heading.Children.Add(crest);
            heading.Children.Add(new TextBlock{Text=current?.Name??"Workspaces",Foreground=Brush("TextAccent"),TextWrapping=TextWrapping.Wrap,
                FontFamily=new FontFamily("Georgia"),FontSize=34,FontStyle=FontStyles.Italic,VerticalAlignment=VerticalAlignment.Center});
            headline.Children.Add(heading);
            headline.Children.Add(new TextBlock{Text=current==null?"Organize chats by project, subject, or topic."
                :upper.Length>1?"Chats here inherit context from "+string.Join(" › ",upper.Take(upper.Length-1).Select(node=>node.Name))+"."
                :"Chat here using this workspace’s instructions and references.",TextWrapping=TextWrapping.Wrap,
                Foreground=Brush("TextSecondary"),Margin=new Thickness(0,7,0,10)});

            var tools=new WrapPanel();
            var creation=new StackPanel{Visibility=Visibility.Collapsed,Margin=new Thickness(0,10,0,0)};
            var createName=Field(current==null?"Workspace name":"Subworkspace name");
            var createStatus=new TextBlock{Foreground=Brush("TextAccent"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(4,4,0,0)};
            void Create()
            {
                var name=createName.Text.Trim();
                if(name.Length==0){createName.Focus();return;}
                if(state.Space.Subjects.Any(node=>(node.Parent??"")==scope&&node.Name.Equals(name,StringComparison.OrdinalIgnoreCase)))
                {createStatus.Text="A workspace with that name already exists here.";return;}
                var node=new Subject{Name=name,Parent=scope};
                state.Space.Subjects.Add(node);
                try
                {
                    var path=SubjectPath(state,node);
                    Directory.CreateDirectory(path);
                    AtomicText(Path.Combine(path,"workspace.txt"),name);
                    ChangeSubject(node.Id);
                }
                catch(Exception error)
                {
                    state.Space.Subjects.Remove(node);state.Space.ActiveSubject=scope;
                    createStatus.Text=error.GetBaseException().Message;
                }
            }
            var primary=WorkspaceAction("Add",current==null?"New workspace":"New subworkspace",()=>{
                creation.Visibility=creation.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;
                if(creation.Visibility==Visibility.Visible)createName.Focus();
            });
            primary.Background=Brush("SurfaceTint");
            tools.Children.Add(primary);
            if(current!=null)
            {
                tools.Children.Add(WorkspaceAction("Settings","Workspace context",()=>{
                    expandedWorkspaceContext=expandedWorkspaceContext==scope?null:scope;
                    SubjectsPage();
                }));
            }
            headline.Children.Add(tools);
            creation.Children.Add(createName);
            var addButton=WorkspaceAction("Add","Create",Create);
            creation.Children.Add(addButton);creation.Children.Add(createStatus);
            createName.KeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Enter){e.Handled=true;Create();}};
            headline.Children.Add(creation);
            var banner=WorkspaceCard(headline,18);
            banner.Margin=new Thickness(0,0,0,16);
            SettingsFields.Children.Add(banner);

            var folders=new StackPanel();
            folders.Children.Add(WorkspaceSectionTitle(current==null?"Your workspaces":"Subworkspaces"));
            foreach(var child in children)
            {
                var chatCount=state.Space.History.Count(chat=>chat.SubjectId==child.Id);
                var branchCount=state.Space.Subjects.Count(node=>node.Parent==child.Id);
                var detail=chatCount+(chatCount==1?" chat":" chats")+" · "+branchCount+(branchCount==1?" subworkspace":" subworkspaces");
                var tile=DashboardRow(child.Name,detail,"Folder",()=>ChangeSubject(child.Id));
                tile.Padding=new Thickness(9,8,9,8);
                folders.Children.Add(tile);
            }
            if(children.Length==0)folders.Children.Add(new TextBlock{Text=current==null?"Create a workspace to collect related chats."
                :"Create a subworkspace when a topic needs its own context.",Foreground=Brush("TextSecondary"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(5,7,5,5)});
            var folderCard=WorkspaceCard(folders);

            if(current==null){SettingsFields.Children.Add(folderCard);return;}
            SettingsFields.Children.Add(RenderWorkspaceBrief(current));
            var conversations=new StackPanel();
            conversations.Children.Add(WorkspaceSectionTitle("Chats in "+current.Name));
            HistoryRows(100,state.Space.History.Where(chat=>chat.SubjectId==scope),SubjectsPage,conversations,threaded:true);
            var chatCard=WorkspaceCard(conversations);
            var columns=new Grid();
            columns.ColumnDefinitions.Add(new ColumnDefinition());
            columns.ColumnDefinitions.Add(new ColumnDefinition());
            columns.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            columns.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
            folderCard.VerticalAlignment=chatCard.VerticalAlignment=VerticalAlignment.Top;
            columns.Children.Add(chatCard);columns.Children.Add(folderCard);
            void Arrange(double width)
            {
                bool compact=width<720;
                columns.ColumnDefinitions[0].Width=new GridLength(compact?1:3,GridUnitType.Star);
                columns.ColumnDefinitions[1].Width=compact?new GridLength(0):new GridLength(2,GridUnitType.Star);
                Grid.SetColumn(folderCard,compact?0:1);Grid.SetRow(folderCard,compact?1:0);
                folderCard.Margin=compact?new Thickness(0,13,0,0):new Thickness(14,0,0,0);
            }
            Arrange(SettingsFields.ActualWidth);columns.SizeChanged+=(s,e)=>Arrange(e.NewSize.Width);
            SettingsFields.Children.Add(columns);
            if(expandedWorkspaceContext==scope)RenderWorkspaceContext(current);
            Placeholder.Text="Start a chat in "+current.Name+"…";
            Composer.Visibility=Visibility.Visible;
        }

        void RenderWorkspaceContext(Subject current)
        {
            var directory=SubjectPath(state,current);
            var instructions=Path.Combine(directory,"instructions.md");
            var references=Path.Combine(directory,"references");
            var entries=new StackPanel();
            entries.Children.Add(WorkspaceSectionTitle("Workspace context"));
            var field=Field("Instructions for "+current.Name,File.Exists(instructions)?ReadLimited(instructions,1500):current.Instructions,true);
            entries.Children.Add(field);
            var status=new TextBlock{Foreground=Brush("TextSecondary"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(5,7,5,0)};
            var actions=new WrapPanel();
            actions.Children.Add(WorkspaceAction("Document","Save instructions",()=>{
                try
                {
                    Directory.CreateDirectory(directory);
                    AtomicText(instructions,field.Text.Trim());
                    current.Instructions=field.Text.Trim();
                    state.Save();status.Text="Workspace instructions saved.";
                }
                catch(Exception error){status.Text=error.GetBaseException().Message;}
            }));
            actions.Children.Add(WorkspaceAction("Attach","Add reference files",async ()=>{
                if(!state.AllowDocuments){status.Text="Enable document access in Settings to add references.";return;}
                var chooser=new OpenFileDialog{Title="Add workspace references",Filter="Documents and notes|*.txt;*.md;*.csv;*.rst;*.json;*.py;*.cs;*.docx;*.pdf",Multiselect=true};
                if(chooser.ShowDialog(this)!=true)return;
                var problems=new List<string>();
                foreach(var file in chooser.FileNames)
                {
                    try
                    {
                        Directory.CreateDirectory(references);
                        var name=Path.GetFileName(file);
                        var target=Path.Combine(references,name);
                        if(File.Exists(target)){problems.Add(name+" is already in this workspace.");continue;}
                        string ext=Path.GetExtension(file).ToLowerInvariant();
                        if(ext==".pdf"||ext==".docx")
                        {
                            var excerptDir=Path.Combine(directory,"excerpts");
                            Directory.CreateDirectory(excerptDir);
                            var data=await DocumentTask("inspect",new List<string>{file});
                            AtomicText(Path.Combine(excerptDir,name+".txt"),(string)data["text"]??"");
                        }
                        File.Copy(file,target);
                    }
                    catch(Exception error){problems.Add(error.GetBaseException().Message);}
                }
                if(page=="Workspaces"&&CurrentSubject?.Id==current.Id)
                {
                    SubjectsPage();
                    if(problems.Count>0)Line(string.Join("\n",problems));
                }
            }));
            actions.Children.Add(WorkspaceAction("Folder","Open folder",()=>{
                try{Directory.CreateDirectory(directory);Device.Launch(directory);}
                catch(Exception error){status.Text=error.GetBaseException().Message;}
            }));
            entries.Children.Add(actions);
            if(Directory.Exists(references))
                foreach(var file in Directory.EnumerateFiles(references).OrderBy(Path.GetFileName))
                    entries.Children.Add(WorkspaceAction("Document",Path.GetFileName(file),()=>{
                        if(!state.AllowDocuments){status.Text="Enable document access in Settings.";return;}
                        try{Device.Launch(file);}catch(Exception error){status.Text=error.GetBaseException().Message;}
                    }));
            entries.Children.Add(status);
            var card=WorkspaceCard(entries);
            card.Margin=new Thickness(0,16,0,0);
            SettingsFields.Children.Add(card);
        }
    }
}


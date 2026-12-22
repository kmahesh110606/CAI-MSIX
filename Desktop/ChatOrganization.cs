using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace CaiDesktop
{
    public partial class Desk
    {
        static IEnumerable<(Conversation Chat,int Depth)> ChatTree(IEnumerable<Conversation> source)
        {
            var list=source.ToArray();
            var ids=new HashSet<string>(list.Select(chat=>chat.Id));
            var children=list.Where(chat=>!string.IsNullOrEmpty(chat.ParentChatId)).ToLookup(chat=>chat.ParentChatId);
            var seen=new HashSet<string>();
            IEnumerable<(Conversation,int)> Visit(Conversation current,int depth)
            {
                if(!seen.Add(current.Id))yield break;
                yield return (current,depth);
                foreach(var child in children[current.Id])
                    foreach(var item in Visit(child,depth+1))yield return item;
            }
            foreach(var root in list.Where(chat=>!ids.Contains(chat.ParentChatId)).Concat(list))
                foreach(var item in Visit(root,0))yield return item;
        }

        IEnumerable<Subject> WorkspaceDestinations()
        {
            var subjects=state.Space.Subjects;
            var descendants=subjects.ToLookup(node=>node.Parent??"");
            var seen=new HashSet<string>();
            IEnumerable<Subject> Visit(string parent)
            {
                foreach(var node in descendants[parent].OrderBy(item=>item.Name,StringComparer.CurrentCultureIgnoreCase))
                {
                    if(!seen.Add(node.Id))continue;
                    yield return node;
                    foreach(var child in Visit(node.Id))yield return child;
                }
            }
            return Visit("");
        }

        void MoveChatMenu(Button anchor,Conversation chat,Action refresh)
        {
            if(busy)return;
            var menu=new ContextMenu { PlacementTarget=anchor,Placement=PlacementMode.Bottom };
            void Add(string id,string label)
            {
                var entry=new MenuItem { Header=label, IsChecked=(chat.SubjectId??"")==id, IsEnabled=(chat.SubjectId??"")!=id };
                AutomationProperties.SetName(entry,label);
                entry.Click+=(s,e)=>
                {
                    try{MoveChat(chat,id);refresh?.Invoke();}
                    catch(Exception error){CaiDialog.Notify(this,"Move chat",error.GetBaseException().Message,error:true);}
                };
                menu.Items.Add(entry);
            }
            Add("","Move to General chat");
            foreach(var node in WorkspaceDestinations())Add(node.Id,"Move to "+SubjectLabel(state,node.Id));
            if(menu.Items.Count==1)menu.Items.Add(new MenuItem{Header="Create a workspace to file this chat",IsEnabled=false});
            menu.IsOpen=true;
        }

        void MoveChat(Conversation selected,string destination)
        {
            if(busy||!state.Space.History.Contains(selected)||(selected.SubjectId??"")==destination)return;
            if(destination!=""&&FindSubject(state,destination)==null)return;
            var branch=ChatTree(BranchConversations(selected)).Select(item=>item.Chat).ToArray();
            var original=branch.Select(chat=>(chat,chat.SubjectId,chat.ParentChatId)).ToArray();
            var created=new List<string>();
            var oldTranscripts=new List<string>();
            try
            {
                foreach(var chat in branch)
                {
                    var oldPath=TranscriptPath(state,chat,chat.SubjectId);
                    var newPath=TranscriptPath(state,chat,destination);
                    if(oldPath==newPath)continue;
                    if(newPath!=null)
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(newPath));
                        if(File.Exists(newPath))throw new IOException("A transcript with this ID already exists in the destination.");
                        AtomicText(newPath,TranscriptText(chat));
                        created.Add(newPath);
                    }
                    if(oldPath!=null)oldTranscripts.Add(oldPath);
                }
                foreach(var chat in branch)chat.SubjectId=destination;
                var previousParent=state.Space.History.FirstOrDefault(chat=>chat.Id==selected.ParentChatId);
                if(previousParent!=null&&!IsParentScope(state,previousParent.SubjectId,destination))selected.ParentChatId=null;
                state.Save();
            }
            catch
            {
                foreach(var item in original){item.chat.SubjectId=item.SubjectId;item.chat.ParentChatId=item.ParentChatId;}
                foreach(var path in created)File.Delete(path);
                throw;
            }
            foreach(var path in oldTranscripts)
            {
                try{File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}
            }
            var active=branch.FirstOrDefault(chat=>chat.Id==chatId);
            if(active!=null){chatSubjectId=destination;chatParentId=active.ParentChatId??"";}
            RefreshPinnedChats();
        }

        IEnumerable<Conversation> BranchConversations(Conversation root)
        {
            var children=state.Space.History.Where(chat=>!string.IsNullOrEmpty(chat.ParentChatId)).ToLookup(chat=>chat.ParentChatId);
            var visited=new HashSet<string>();
            var queue=new Queue<Conversation>();
            queue.Enqueue(root);
            while(queue.Count>0)
            {
                var next=queue.Dequeue();
                if(!visited.Add(next.Id))continue;
                yield return next;
                foreach(var child in children[next.Id])
                    if((child.SubjectId??"")== (root.SubjectId??""))queue.Enqueue(child);
            }
        }

        void ToggleChatPin(Conversation chat,Action refresh=null)
        {
            if(busy||!state.Space.History.Contains(chat))return;
            chat.Pinned=!chat.Pinned;
            try{state.Save();}
            catch(Exception error)
            {
                chat.Pinned=!chat.Pinned;
                CaiDialog.Notify(this,"Pinned chats",error.GetBaseException().Message,error:true);
                return;
            }
            RefreshPinnedChats();
            refresh?.Invoke();
        }

        void RefreshPinnedChats()
        {
            PinnedNav.Children.Clear();
            var chats=state.Space.History.Where(chat=>chat.Pinned).OrderByDescending(chat=>chat.Updated).ToArray();
            PinnedNav.Visibility=chats.Length==0?Visibility.Collapsed:Visibility.Visible;
            if(chats.Length==0)return;
            bool compact=state.WidePane&&!inPane;
            PinnedNav.Children.Add(new TextBlock{Text="Pinned",Foreground=Brush("TextSecondary"),FontSize=12,
                Margin=new Thickness(10,10,0,4),Visibility=compact?Visibility.Collapsed:Visibility.Visible});
            foreach(var chat in chats)
            {
                bool active=page=="Chat"&&chat.Id==chatId;
                var mark=FluentIcons.Create("Pin",14,Brush("TextPrimary"));
                mark.VerticalAlignment=VerticalAlignment.Center;
                var caption=new TextBlock { Text=chat.Title, Margin=new Thickness(10,0,0,0), TextWrapping=TextWrapping.NoWrap,
                    TextTrimming=TextTrimming.CharacterEllipsis, VerticalAlignment=VerticalAlignment.Center,
                    FontStyle=active?FontStyles.Italic:FontStyles.Normal, Visibility=compact?Visibility.Collapsed:Visibility.Visible };
                var body=new DockPanel();
                body.Children.Add(mark);body.Children.Add(caption);
                var button=new Button { Content=body, Style=(Style)FindResource("NavItem"),
                    HorizontalContentAlignment=compact?HorizontalAlignment.Center:HorizontalAlignment.Stretch, Padding=new Thickness(compact?0:10,7,compact?0:8,7),
                    Margin=new Thickness(0,2,0,2), ToolTip=chat.Title+" · "+SubjectLabel(state,chat.SubjectId) };
                button.MouseEnter+=(s,e)=>mark.Fill=ThemePalette.MetallicRed();
                button.MouseLeave+=(s,e)=>mark.Fill=Brush("TextPrimary");
                AutomationProperties.SetName(button,"Pinned chat: "+chat.Title);
                button.Click+=(s,e)=>{if(inPane&&drawerOpen)TogglePane(null,null);OpenConversation(chat);};
                var unpin=new MenuItem{Header="Unpin chat"};unpin.Click+=(s,e)=>ToggleChatPin(chat);
                button.ContextMenu=new ContextMenu();button.ContextMenu.Items.Add(unpin);
                PinnedNav.Children.Add(button);
            }
        }

        void UpdateChatScope()
        {
            ChatScopeBar.Children.Clear();
            var scope=FindSubject(state,chatSubjectId);
            var parent=ParentChats(state,chatSubjectId,chatParentId).FirstOrDefault();
            var saved=state.Space.History.FirstOrDefault(chat=>chat.Id==chatId);
            ChatScopeBar.Visibility=page=="Chat"&&(scope!=null||parent!=null||saved!=null)?Visibility.Visible:Visibility.Collapsed;
            if(ChatScopeBar.Visibility!=Visibility.Visible)return;
            var label=new TextBlock{Text=parent!=null?"Subchat of "+parent.Title:SubjectLabel(state,chatSubjectId),
                Foreground=Brush("TextAccent"),FontFamily=new FontFamily("Georgia"),FontStyle=FontStyles.Italic,FontSize=16,
                TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,10,0),MaxWidth=340};
            ChatScopeBar.Children.Add(label);
            if(scope!=null)
            {
                var workspace=new Button{Content="Workspace",ToolTip=SubjectLabel(state,scope.Id)};
                workspace.Click+=(s,e)=>ChangeSubject(scope.Id);
                ChatScopeBar.Children.Add(workspace);
            }
            if(parent!=null)
            {
                var earlier=new Button{Content="Parent chat"};
                earlier.Click+=(s,e)=>OpenConversation(parent);
                ChatScopeBar.Children.Add(earlier);
            }
            if(saved!=null)
            {
                var branch=new Button{Content="Start a subchat"};
                branch.Click+=(s,e)=>{if(!busy){ResetChat(saved.SubjectId,saved.Id);ChatPage();}};
                ChatScopeBar.Children.Add(branch);
            }
        }
    }
}

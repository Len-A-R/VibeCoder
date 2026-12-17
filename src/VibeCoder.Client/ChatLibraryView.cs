using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using VibeCoder.Runtime;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    sealed class ChatView
    {
        public string Focus="";
        public HashSet<string> Hidden=[];
        public ChatSection Section;
    }
    readonly Dictionary<IWorkspace,ChatView> chatViews=[];
    string draftFolder="",draftTicket="";
    ChatView ChatViewState
    {
        get
        {
            if(host!=this)return host.ChatViewState;
            if(service==null)return new();
            if(chatViews.TryGetValue(service,out var saved))return saved;
            var view=new ChatView();
            if(service is WorkspaceService localProject)
            {
                var prefs=localProject.ChatView();
                view.Focus=prefs.Selection;view.Hidden.UnionWith(prefs.Collapsed);
            }
            return chatViews[service]=view;
        }
    }

    void SaveChatView()
    {
        // Device navigation must not move the selection in another client's sidebar.
        if(service is WorkspaceService projectService)
            projectService.SaveChatView(ChatViewState.Focus,ChatViewState.Hidden);
    }
    void FocusFolder(string id,ChatSection bin=ChatSection.Dialogs)
    {
        var current=ChatViewState;
        current.Focus=id;current.Section=bin;
        libraryFilter=agentFilter="";
        SaveChatView();OpenSidebar(0);
    }
    bool Marked(Document doc)=>doc.Info?.Favorite==true||stars.Contains(doc.Id);
    bool ReconcileChats(Snapshot? previous)
    {
        if(state?.Library is not {} library)return false;
        if(previous?.Library is {} old&&old.Groups.SequenceEqual(library.Groups)&&old.Trash.SequenceEqual(library.Trash)&&
           (old.Links??[]).SequenceEqual(library.Links??[])&&
           previous.Chats.Select(c=>(c.Id,c.Title,c.Info,c.Busy,c.Prompt!=null,c.Status)).SequenceEqual(
               state.Chats.Select(c=>(c.Id,c.Title,c.Info,c.Busy,c.Prompt!=null,c.Status))))return false;
        var current=ChatViewState;
        if(current.Focus!=""&&current.Focus!=ChatEdit.Loose&&!library.Groups.Any(f=>f.Id==current.Focus))current.Focus="";
        current.Hidden.RemoveWhere(id=>id!=ChatEdit.Loose&&library.Groups.All(f=>f.Id!=id));
        foreach(var page in pages.OfType<WorkspaceView>().Where(w=>w.tab==0&&w.selected!="").ToArray())
        {
            var chat=state.Chats.FirstOrDefault(x=>x.Id==page.selected);
            if(chat==null||chat.Info?.Section==ChatSection.Archive&&previous?.Chats.Any(x=>x.Id==page.selected&&x.Info?.Section==ChatSection.Dialogs)==true)
            {
                if(page==this)Navigate(HomePage);else CloseTab(page);
            }
        }
        return true;
    }

    async Task ChangeChat(ChatEdit command,string id="",Action<string>? after=null,TextBlock? error=null)
    {
        if(state is not {Observer:false,Library:not null})return;
        var target=service;
        var result=await Call(new("catalog",Id:id,Catalog:command,Accept:command.Action=="purge"));
        if(result==null)
        {
            if(error!=null&&target==service)error.Text=notice.Text;
            return;
        }
        if(command.Action=="favorite"&&stars.Remove(id))SaveAppearance();
        CloseChooser();
        var refreshed=await Call(new("list"));
        if(refreshed?.State is not {} next)return;
        var old=state;state=next;version=next.Version;
        ReconcileChats(old);
        if(command.Action is "move" or "attach")
        {
            ChatViewState.Hidden.Remove(command.Group);SaveChatView();
        }
        if(command.Action=="purge")
        {
            foreach(var removed in command.Ids??[]){stars.Remove(removed);drafts.Remove(removed);attachments.Remove((target!,removed));}
            SaveAppearance();Notice("Диалоги удалены из VibeCoder");
        }
        if(command.Action=="create")FocusFolder(result.Id);
        else if(command.Action is "trash" or "archive" or "restore")
        {
            Notice(command.Action switch{"trash"=>"Диалог перемещён в корзину","archive"=>"Диалог в архиве",_=>"Диалог восстановлен"});
        }
        if(tab==HomePage)Welcome();
        DrawList();DrawTabs();
        after?.Invoke(result.Id);
    }

    static Control FolderGlyph(FolderInfo? folder)
    {
        IBrush paint=Muted;
        if(folder!=null&&Avalonia.Media.Color.TryParse(folder.Color,out var color))
        {
            if(dark)color=Avalonia.Media.Color.FromRgb((byte)((color.R+255)/2),(byte)((color.G+255)/2),(byte)((color.B+255)/2));
            paint=new SolidColorBrush(color);
        }
        return Glyph(folder==null?19:Array.IndexOf(ChatEdit.Icons,folder.Icon) switch{
            1=>9,2=>3,3=>16,4=>1,5=>Stars,_=>19},paint,16);
    }
    static Button ChatMore(string tooltip,Action action)
    {
        var dots=Row();dots.Spacing=3;
        for(int i=0;i<3;i++)dots.Children.Add(new Border{Width=3,Height=3,CornerRadius=new CornerRadius(2),Background=Muted});
        var button=ToolButton(dots,tooltip,action);
        button.Padding=new Thickness(7,6);button.VerticalAlignment=VerticalAlignment.Center;
        return button;
    }
    void DrawChatLibrary(Snapshot snapshot)
    {
        var library=snapshot.Library!;
        var scope=ChatViewState;
        bool normal=scope.Section==ChatSection.Dialogs;
        var rows=new StackPanel{Spacing=2};
        var heading=Single("",17,Ink,true);
        var actions=Row();actions.Spacing=1;
        if(scope.Section==ChatSection.Trash&&!snapshot.Observer&&library.Links!=null&&library.Trash.Length>0)
            actions.Children.Add(ToolButton(Single("Очистить…",12,Red,true),"Очистить корзину",()=>ConfirmPurge(library.Trash)));
        if(normal&&!snapshot.Observer)
        {
            var addFolder=new Avalonia.Controls.Shapes.Path{Width=19,Height=17,Stretch=Stretch.Uniform,
                Data=Geometry.Parse("M2 5Q2 3 4 3H9L12 6H20Q22 6 22 8V18Q22 20 20 20H4Q2 20 2 18ZM9 13H15M12 10V16"),
                Stroke=Accent,StrokeLineCap=PenLineCap.Round,StrokeThickness=1.6};
            actions.Children.Add(ToolButton(addFolder,"Создать группу диалогов",()=>EditGroup()));
            actions.Children.Add(ToolButton(Glyph(11),"Новый диалог",()=>NewTab(false,0,true)));
        }
        var top=Stack(Columns("*,Auto",heading,actions));top.Spacing=7;
        var search=Field("Поиск по списку",libraryFilter);
        top.Children.Add(search);
        if(!normal||scope.Focus!="")
        {
            var back=ToolButton(Row(Glyph(10,Accent,12),Text("Все диалоги",13,Accent,true)),"Все диалоги",()=>FocusFolder(""));
            top.Children.Add(back);
            if(normal)top.Children.Add(GroupHeader(library.Groups.FirstOrDefault(g=>g.Id==scope.Focus),[],true,false));
        }
        var combo=Select(["Все агенты",..Protocol.Agents],Array.IndexOf(Protocol.Agents,agentFilter)+1);
        top.Children.Add(combo);

        void Fill()
        {
            rows.Children.Clear();
            string term=libraryFilter.Trim();
            bool Match(string title,string provider)=>title.Contains(term,StringComparison.OrdinalIgnoreCase)&&
                (agentFilter==""||agentFilter==provider);
            if(scope.Section==ChatSection.Trash)
            {
                foreach(var deleted in library.Trash.Where(t=>Match(t.Title,t.Agent)))
                {
                    var restore=ToolButton(Text("Восстановить",12,Accent,true),"Восстановить",()=>_=Run(()=>ChangeChat(new("restore"),deleted.Id)));
                    var caption=Stack(Single(deleted.Title,13.5,Ink,true),Single(deleted.Agent,12,Muted));caption.Spacing=3;
                    var row=library.Links==null?Columns("*,Auto",caption,restore):
                        Columns("*,Auto,Auto",caption,restore,ChatMore("Удалить навсегда",()=>ConfirmPurge([deleted],true)));
                    row.ColumnSpacing=2;row.Margin=new Thickness(5,6);
                    rows.Children.Add(row);
                }
                heading.Text="Корзина  ·  "+rows.Children.Count;
            }
            else
            {
                var chats=snapshot.Chats.Where(chat=>(chat.Info?.Section??ChatSection.Dialogs)==scope.Section&&
                    (!normal||scope.Focus==""||chat.Info?.Group==scope.Focus)&&
                    Match(chat.Title+" "+chat.Agent+" "+chat.Model+" "+chat.Info?.Ticket,chat.Agent))
                    .OrderByDescending(chat=>chat.Info?.Pinned==true).ToArray();
                heading.Text=(normal?"Диалоги":"Архив")+"  ·  "+chats.Length;
                void Add(Conversation chat,bool indented)
                {
                    var sub=(chat.Info?.Pinned==true?"Закреплён  ·  ":"")+chat.Agent+"  ·  "+
                        (chat.Prompt!=null?"Нужен ответ":chat.Status);
                    var row=DocumentRow(new(0,chat.Id,chat.Title,sub,chat.Agent,chat.Info));
                    if(indented)row.Margin=new Thickness(13,0,0,0);
                    rows.Children.Add(row);
                }
                var links=(library.Links??[]).Where(x=>(x.Ticket+" "+x.Title).Contains(term,StringComparison.OrdinalIgnoreCase)).ToLookup(x=>x.Group);
                void Materials(string group,bool indent)
                {
                    if(!normal||!links.Contains(group))return;
                    var left=indent?18:0;
                    rows.Children.Add(new Border{Height=1,Background=Divider,Margin=new Thickness(left+5,4,6,4)});
                    foreach(var link in links[group])
                    {
                        bool note=link.Kind==Kind.Note;
                        var title=note?link.Title:link.Ticket+" · "+link.Title;
                        var open=ToolButton(Columns("Auto,*",Glyph(note?1:3,note?Muted:Accent,16),Single(title,13,Ink)),title,
                            ()=>OpenDocument(note?1:3,link.Id),primary is WorkspaceView w&&w.selected==link.Id);
                        open.HorizontalAlignment=open.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                        open.Padding=new Thickness(6,7);
                        Control row=open;
                        if(!snapshot.Observer)
                        {
                            var detach=ToolButton(Glyph(15,Muted,13),"Открепить от группы",()=>_=Run(()=>ChangeChat(new("detach",Group:group),link.Id)));
                            row=Columns("*,Auto",open,detach);
                        }
                        row.Margin=new Thickness(left,0,0,0);rows.Children.Add(row);
                    }
                }
                if(normal&&scope.Focus==""&&library.Groups.Length!=0)
                {
                    var byFolder=chats.ToLookup(c=>c.Info?.Group??ChatEdit.Loose);
                    foreach(var folder in library.Groups.Cast<FolderInfo?>().Append(null))
                    {
                        var id=folder?.Id??ChatEdit.Loose;
                        var members=byFolder[id].ToArray();
                        if((term!=""||agentFilter!="")&&members.Length==0&&(term==""||!links.Contains(id)))continue;
                        rows.Children.Add(GroupHeader(folder,members,false,term!=""));
                        if(term!=""||!scope.Hidden.Contains(id))
                        {
                            foreach(var chat in members)Add(chat,true);
                            Materials(id,true);
                        }
                    }
                }
                else
                {
                    foreach(var chat in chats)Add(chat,false);
                    if(scope.Focus!="")Materials(scope.Focus,false);
                }
            }
            if(rows.Children.Count==0)
            {
                var msg=Text(term!=""||agentFilter!=""?"Совпадений нет":normal?"Здесь пока нет диалогов":
                    scope.Section==ChatSection.Trash?"Корзина пуста":"Архив пуст",13,Muted);
                msg.Margin=new Thickness(5,10);rows.Children.Add(msg);
            }
        }
        combo.SelectionChanged+=(_,_)=>{agentFilter=combo.SelectedIndex>0?Protocol.Agents[combo.SelectedIndex-1]:"";Fill();};
        search.TextChanged+=(_,_)=>{if(search.IsLoaded){libraryFilter=search.Text??"";Fill();}};
        Fill();
        Button Bin(string name,ChatSection kind,int count)
        {
            var b=ToolButton(Single(name+(count==0?"":" · "+count),12,scope.Section==kind?Accent:Muted,true),name,
                ()=>FocusFolder("",scope.Section==kind?ChatSection.Dialogs:kind),scope.Section==kind);
            b.HorizontalAlignment=HorizontalAlignment.Stretch;return b;
        }
        var footer=new UniformGrid{Rows=1,Columns=snapshot.Observer?1:2};
        footer.Children.Add(Bin("Архив",ChatSection.Archive,snapshot.Chats.Count(x=>x.Info?.Section==ChatSection.Archive)));
        if(!snapshot.Observer)footer.Children.Add(Bin("Корзина",ChatSection.Trash,library.Trash.Length));
        var body=Rows("Auto,*,Auto",top,Scroll(rows),footer);
        body.RowSpacing=6;list.Child=body;
    }

    Control GroupHeader(FolderInfo? folder,Conversation[] chats,bool focused,bool searching)
    {
        var scope=ChatViewState;
        string id=folder?.Id??ChatEdit.Loose;
        var name=folder?.Title??"Без группы";
        var arrow=ToolButton(Glyph(!searching&&scope.Hidden.Contains(id)?10:14,Muted,12),"Свернуть или развернуть",()=>{
            if(!scope.Hidden.Add(id))scope.Hidden.Remove(id);
            SaveChatView();DrawList();
        });
        if(arrow.Content is Control glyph&&scope.Hidden.Contains(id)&&!searching)glyph.RenderTransform=new RotateTransform(180);
        arrow.IsEnabled=!searching;arrow.IsVisible=!focused;arrow.Padding=new Thickness(5);
        var labels=Stack(Single(name,13.5,Ink,true));labels.Spacing=2;
        if(folder?.Ticket is {Length:>0} key)labels.Children.Add(Single(key,11.5,Muted));
        var label=ToolButton(Columns("Auto,*",FolderGlyph(folder),labels),name,()=>{if(!focused)FocusFolder(id);});
        label.HorizontalAlignment=label.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        label.Padding=new Thickness(3,6);
        var buttons=Row();buttons.Spacing=0;
        if(!focused)
        {
            bool waiting=chats.Any(c=>c.Prompt!=null||c.Status=="Нужен ответ");
            if(waiting||chats.Any(c=>c.Busy))buttons.Children.Add(Text(waiting?"?":"●",12,waiting?Warn:Accent,true));
            buttons.Children.Add(Single(chats.Length.ToString(),12,Muted,true));
            if(state?.Observer==false)
            {
                var add=ToolButton(Glyph(11,Muted,14),"Новый диалог в группе",()=>NewTab(false,0,true,groupId:id));
                add.Padding=new Thickness(5,6);buttons.Children.Add(add);
            }
        }
        if(folder!=null&&state?.Observer==false)
            buttons.Children.Add(ChatMore("Меню группы",()=>FolderMenu(folder)));
        var row=Columns("Auto,*,Auto",arrow,label,buttons);row.ColumnSpacing=0;row.Background=Brushes.Transparent;
        if(!focused&&state?.Observer==false&&!device)EnableFolderDrop(row,id);
        return row;
    }
}

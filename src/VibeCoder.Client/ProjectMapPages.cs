using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using VibeCoder.Runtime;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    sealed record BoardStart(string Name,string Group,BoardRef[] Refs);
    BoardStart? boardStart;
    string? boardName;
    (BoardPart Source,MapNode Node)? pendingBoardJump;
    void StartBoard(BoardStart? start=null)
    {
        if(host!=this){host.StartBoard(start);return;}
        if(state?.Observer!=false)return;
        section=Maps;NewTab(false,Maps,true,board:start);
        DrawList();DrawShell();
    }

    void BoardList()
    {
        if(lastLibrary!=Maps){libraryFilter="";lastLibrary=Maps;}
        var rows=Stack();
        var add=ToolButton(Glyph(11),"Новая карта",()=>StartBoard());
        add.IsVisible=state?.Observer==false;
        var search=Field("Поиск по названию",libraryFilter);
        void Draw()
        {
            rows.Children.Clear();
            foreach(var info in (state?.Boards??[]).Where(b=>b.Title.Contains(libraryFilter.Trim(),StringComparison.OrdinalIgnoreCase)))
            {
                var group=state?.Library?.Groups.FirstOrDefault(g=>g.Id==info.Group);
                var button=Item(info.Title,(info.Pinned?"Закреплена · ":"")+"Источников "+info.Count+
                    (group!=null&&info.Title!=group.Title?" · "+group.Title:""),
                    ()=>OpenDocument(Maps,info.Id),primary is WorkspaceView w&&w.tab==Maps&&w.selected==info.Id);
                rows.Children.Add(button);
            }
            if(rows.Children.Count==0)rows.Children.Add(Text(libraryFilter!=""?"Карты не найдены":state?.Observer==true?
                "В проекте ещё нет доступных карт.":"Нажмите «＋», чтобы собрать карту из ответов, заметок, задач Jira и файлов.",13,Muted));
        }
        search.TextChanged+=(_,_)=>{libraryFilter=search.Text??"";Draw();};Draw();
        list.Child=Rows("Auto,Auto,*",Columns("*,Auto",Single("Карты",17,Ink,true),add),search,Scroll(rows));
    }

    void OpenKnownBoard(BoardInfo info)
    {
        if(host!=this){host.OpenKnownBoard(info);return;}
        if(state==null)return;
        state=state with{Boards=[info,..(state.Boards??[]).Where(b=>b.Id!=info.Id)]};
        OpenDocument(Maps,info.Id);version="";_=Refresh();
    }

    void BoardDocument()
    {
        if(service==null||state==null)return;
        var info=state.Boards?.FirstOrDefault(b=>b.Id==selected);
        if(selected!=""&&info==null){detail.Child=Text("Карта недоступна.",14,Muted);return;}
        var target=service;
        IBrush BrushFor(string key)=>key switch{"Paper"=>Paper,"Ink"=>Ink,"Tint"=>Tint,"Brand"=>Accent,"Edge"=>Divider,"Error"=>Red,
            "Code"=>CodePaper,"SyntaxKeyword"=>Keyword,"SyntaxString"=>Quoted,"SyntaxNumber" or "SyntaxConstant"=>Warn,
            "SyntaxFunction"=>Function,"SyntaxType" or "SyntaxProperty"=>Accent,_=>Muted};
        detail.Child=new BoardPanel(target,selected,info?.Group??boardStart?.Group??"",boardStart?.Name??"",
            boardStart?.Refs??[],!state.Observer,state.Browse,()=>dark,BrushFor,
            markdown=>Formatted(markdown,null),(part,node)=>host.BoardJump(part,node),updated=>{
                if(disposed||target!=service)return;
                if(updated==null)host.CloseTab(this);
                else
                {
                    selected=updated.Id;boardName=updated.Title;boardStart=null;
                    state=state with{Boards=[updated,..(state.Boards??[]).Where(b=>b.Id!=selected)]};
                }
                host.DrawTabs();host.version="";_=host.Refresh();
            },()=>host.StartBoard(),host.OpenKnownBoard,host.MapLinks,presentationFolder:target==local&&!device?project:"");
    }

    // One set of viewers and one Back/Forward history for all map tabs of the window.
    BoardLinks? mapLinks;
    readonly Dictionary<string,(int First,int Last)> fileRanges=[];
    BoardLinks MapLinks=>mapLinks??=new(){
        OpenCode=(path,first,last)=>{
            if(first>0)fileRanges[path]=(first,Math.Max(first,last));else fileRanges.Remove(path);
            OpenDocument(Files,path);
            if(pages.OfType<WorkspaceView>().FirstOrDefault(w=>w.tab==Files&&w.selected==path&&w.showDetail) is {} view)_=view.Run(view.ShowFile);
        },
        OpenIssue=async (key,title)=>{
            // An issue of "My Jira issues" opens in its tab. Any other bound issue is shown by the map from the computer's answer.
            var issues=(await Call(new("jira")))?.Issues??[];
            if(issues.FirstOrDefault(i=>i.Key.Equals(key,StringComparison.OrdinalIgnoreCase)) is not {} issue)return false;
            OpenDocument(3,issue.Id);
            return true;
        },
        OpenBoard=async id=>{
            if(state?.Boards?.Any(b=>b.Id==id)!=true)
            {
                version="";await Refresh();
                if(state?.Boards?.Any(b=>b.Id==id)!=true)throw new IOException("Карта удалена или недоступна.");
            }
            OpenDocument(Maps,id);
            for(int i=0;i<40;i++)
            {
                if(pages.OfType<WorkspaceView>().FirstOrDefault(w=>w.tab==Maps&&w.selected==id)?.detail.Child is BoardPanel panel)return panel;
                await Task.Delay(50);
            }
            return null;
        }};
    void BoardJump(BoardPart source,MapNode node)
    {
        var item=source.Ref;
        if(item.Kind!="answer")
        {
            OpenDocument(item.Kind switch{"file"=>Files,"note"=>1,_=>3},item.Id);return;
        }
        OpenDocument(0,item.Id);
        if(primary is WorkspaceView chat&&chat.selected==item.Id)
        {
            if(chat.filePane?.IsVisible==true)chat.CloseReference();
            chat.pendingBoardJump=(source,node);
            if(chat.mapBodies.Count>0)chat.ShowBoardFragment();
        }
    }

    void ShowBoardFragment()
    {
        if(pendingBoardJump is not {} pending)return;
        pendingBoardJump=null;
        if(mapBodies.TryGetValue((pending.Source.At,pending.Source.Text),out var body))
            body.Child=Formatted(pending.Source.Text,ShowReference,pending.Node);
        else Notice("Ответ недоступен. Обновите карту.",true);
    }
}

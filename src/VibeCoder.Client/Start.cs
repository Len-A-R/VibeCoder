using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using VibeCoder.Runtime;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    void Welcome()
    {
        var content=new StackPanel{Spacing=15,MaxWidth=760,Margin=new Thickness(0,16)};
        content.VerticalAlignment=VerticalAlignment.Center;
        if(!narrow)content.Margin=new Thickness(10,36,10,36);
        if(narrow||service==null)content.Children.Add(Row(Logo("vibe",34),Text("VibeCoder",24,Ink,true)));
        else content.Children.Add(Text(state?.Observer==true?"Рабочее пространство":"Новый диалог",26,Ink,true));
        if(service==null)
        {
            content.Children.Add(Text("Откройте проект",18,Ink,true));
            var buttons=new WrapPanel();
            if(!device)
            {
                buttons.Children.Add(Click("Открыть папку",OpenFolder,true));
                buttons.Children.Add(ToolButton(Row(Glyph(2),Text("Создать или клонировать Git")),"Git",()=>OpenSettings("git-setup")));
            }
            buttons.Children.Add(Click("Подключить компьютер",()=>OpenSettings("server")));
            content.Children.Add(buttons);
        }
        else
        {
            var location=service==local&&!device?project:state?.Project??"";
            var label=Single(location,13,Muted);ToolTip.SetTip(label,location);
            content.Children.Add(Columns("Auto,*,Auto",Glyph(19),label,
                ToolButton(Text(service==local&&device?"Подключить ПК":"Проекты",13,Accent,true),"Переключить проект",
                service==local&&device?()=>OpenSettings("server"):ChooseProject)));
            if(state is {Observer:false})
            {
                if(narrow)content.Children.Add(Text("Новый диалог",18,Ink,true));
                var agents=new UniformGrid{Columns=3};
                foreach(string name in Protocol.Agents)
                {
                    var mark=Logo(name.ToLowerInvariant(),narrow?29:34);
                    mark.HorizontalAlignment=narrow?HorizontalAlignment.Center:HorizontalAlignment.Left;
                    var info=Stack(mark,Single(name,15,Ink,true));info.Spacing=8;
                    var tool=state.Tools.FirstOrDefault(x=>x.Agent==name);
                    if(!narrow)info.Children.Add(Single(state.Mobile?"Прямой API":tool?.Cli==true?"Локальный агент":"Настроить подключение",12,Muted));
                    var start=Click(info,()=>StartAgent(name));
                    start.HorizontalAlignment=HorizontalAlignment.Stretch;
                    start.HorizontalContentAlignment=narrow?HorizontalAlignment.Center:HorizontalAlignment.Left;
                    start.Padding=new Thickness(narrow?5:18,16);
                    start.Margin=new Thickness(3);start.CornerRadius=new CornerRadius(12);
                    start.Background=Raised;
                    agents.Children.Add(start);
                }
                content.Children.Add(agents);
            }
            var quick=new WrapPanel();
            void Action(int icon,string text,Action run)=>quick.Children.Add(ToolButton(Row(Glyph(icon,Accent,15),Text(text,13,Accent,true)),text,run));
            if(!state!.Observer)Action(1,"Новая заметка",()=>NewTab(false,1,true));
            Action(3,"Задачи Jira",()=>ChooseSection(3));
            Action(4,"Подключения",()=>OpenSidebar(4));
            if(TerminalAvailable)Action(16,"Терминал",()=>OpenTerminal(false));
            content.Children.Add(quick);
            if(service==local&&device&&!state.Tools.Any(x=>x.Api))
            {
                var setup=Stack(Text("Работайте с проектами компьютера",15,Ink,true),
                    Text("Откройте диспетчер устройств на компьютере и скопируйте приглашение. На телефоне доступны также заметки и прямой API.",13,Muted),
                    Click("Подключить компьютер",()=>OpenSettings("server"),true));
                content.Children.Add(Frame(Box(setup,BackgroundColor,15)));
            }
            var recent=Recent(false,"").Take(6).ToArray();
            if(recent.Length>0)
            {
                content.Children.Add(Text("Недавние",16,Ink,true));
                var rows=new StackPanel{Spacing=2};
                foreach(var item in recent)rows.Children.Add(DocumentRow(item));
                content.Children.Add(rows);
            }
        }
        var center=new Grid();center.Children.Add(content);
        var view=Scroll(center);view.SizeChanged+=(_,_)=>center.MinHeight=Math.Max(0,view.Bounds.Height-2);
        detail.Child=view;
    }
    sealed record Document(int Type,string Id,string Title,string Subtitle,string Agent="",ChatInfo? Info=null);
    readonly HashSet<string> stars=[];
    IEnumerable<Document> Recent(bool busyOnly,string query)
    {
        if(state==null)yield break;
        foreach(var chat in state.Chats.Where(x=>(busyOnly||x.Info?.Section!=ChatSection.Archive)&&(!busyOnly||x.Busy||x.Prompt!=null)&&
            (x.Title+" "+x.Agent+" "+x.Model).Contains(query,StringComparison.OrdinalIgnoreCase)))
            yield return new(0,chat.Id,chat.Title,chat.Agent+"  ·  "+(chat.Prompt!=null?"Нужен ответ":chat.Status),chat.Agent,chat.Info);
        if(!busyOnly)
            foreach(var note in state.Notes.Where(x=>(x.Title+" "+x.Body).Contains(query,StringComparison.OrdinalIgnoreCase)))
                yield return new(1,note.Id,note.Title,note.Body.ReplaceLineEndings(" ").Short(64));
    }
    Control DocumentRow(Document doc)
    {
        bool marked=Marked(doc);
        var pin=ToolButton(Glyph(Stars,marked?Accent:Muted,14),marked?"Убрать из избранного":"В избранное",()=>{
            if(doc.Info is {Side:false}&&state?.Observer==false)
            {
                _=Run(()=>ChangeChat(new("favorite",Enabled:!marked),doc.Id));
                return;
            }
            if(!stars.Add(doc.Id))stars.Remove(doc.Id);
            SaveAppearance();DrawList();if(tab==HomePage)Welcome();
        });
        pin.Padding=new Thickness(6);pin.VerticalAlignment=VerticalAlignment.Center;
        var title=Stack(Single(doc.Title,13.5,Ink,true),Single(doc.Subtitle,12,Muted));title.Spacing=3;
        var icon=doc.Agent!=""?Logo(doc.Agent.ToLowerInvariant(),18):Glyph(1,Warn,17);
        var button=ToolButton(Columns("Auto,*",icon,title),doc.Title,()=>OpenDocument(doc.Type,doc.Id),
            primary is WorkspaceView v&&v.selected==doc.Id);
        button.HorizontalAlignment=button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        button.Padding=new Thickness(8,9);
        if(doc.Info is {Side:false}&&state?.Observer==false)
        {
            var more=ChatMore("Меню диалога",()=>ChatMenu(doc.Id));
            var tools=Row(pin,more);tools.Spacing=0;
            if(section==0&&!marked)pin.IsVisible=false;
            var actions=Columns("*,Auto",button,tools);actions.ColumnSpacing=0;
            AddChatGestures(actions,button,doc.Id);
            return actions;
        }
        var row=Columns("*,Auto",button,pin);row.ColumnSpacing=1;return row;
    }
    string libraryFilter="",agentFilter="";
    int lastLibrary=-1,searchGeneration;
    void DrawLibrary()
    {
        if(lastLibrary!=section){libraryFilter="";lastLibrary=section;}
        if(section==0&&state?.Library!=null){DrawChatLibrary(state);return;}
        var rows=new StackPanel{Spacing=2};
        var add=ToolButton(Glyph(11),"Создать",()=>NewTab(false,section,true));
        add.IsVisible=section is 0 or 1&&state is {Observer:false};
        var heading=Columns("*,Auto",Single(Labels[section],17,Ink,true),add);
        var search=Field(section==SearchPage?"Поиск по проекту":"Поиск по списку",libraryFilter);
        var filters=Row();
        void Fill()
        {
            rows.Children.Clear();
            int attempt=++searchGeneration;
            var docs=Recent(section==Running,libraryFilter.Trim()).Where(d=>section switch {
                0=>d.Type==0&&(agentFilter==""||d.Agent==agentFilter),1=>d.Type==1,
                Stars=>Marked(d),_=>true
            }).ToArray();
            if(section==0) ((TextBlock)heading.Children[0]).Text="Диалоги  ·  "+docs.Length;
            foreach(var doc in docs)
            {
                if(section==Running&&state?.Observer==false&&state.Chats.Any(x=>x.Id==doc.Id&&x.Busy))
                {
                    var stop=ToolButton(Glyph(23,Red,14),"Остановить запрос",()=>_=Run(async ()=>{
                        if(await Call(new("stop",Id:doc.Id))!=null)await Refresh();
                    }));
                    rows.Children.Add(Columns("*,Auto",DocumentRow(doc),stop));
                }
                else rows.Children.Add(DocumentRow(doc));
            }
            if(section==SearchPage&&libraryFilter.Trim() is {Length:>0} query)
            {
                var label=Text("Поиск по сообщениям…",13,Muted);rows.Children.Add(label);
                _=Run(async ()=>{
                    await Task.Delay(320);
                    if(disposed||section!=SearchPage||attempt!=searchGeneration||service==null)return;
                    var reply=await service.Call(new("find-messages",Text:query));
                    if(disposed||section!=SearchPage||attempt!=searchGeneration||state==null)return;
                    label.Text=reply.Hits==null?"Для поиска по сообщениям обновите компьютер":$"В переписке  ·  {reply.Hits.Length}";
                    foreach(var hit in reply.Hits??[])
                    {
                        var chat=state.Chats.FirstOrDefault(x=>x.Id==hit.Chat);
                        if(chat==null)continue;
                        var b=Item(chat.Title,hit.Text,()=>OpenDocument(0,chat.Id),agent:chat.Agent);
                        ToolTip.SetTip(b,hit.Text);rows.Children.Add(b);
                    }
                });
                return;
            }
            if(docs.Length==0)
            {
                string empty=libraryFilter!=""?"Совпадений нет":section switch {
                    0=>"Начните диалог с агентом",1=>"Создайте первую заметку",Stars=>"Нажмите звезду рядом с диалогом или заметкой",
                    Running=>"Активных запросов нет",_=>"Здесь появятся диалоги и заметки"
                };
                var msg=Text(empty,13,Muted);msg.Margin=new Thickness(6,9);rows.Children.Add(msg);
            }
        }
        if(section==0)
        {
            var combo=Select(["Все агенты",..Protocol.Agents],Array.IndexOf(Protocol.Agents,agentFilter)+1);
            combo.SelectionChanged+=(_,_)=>{agentFilter=combo.SelectedIndex>0?Protocol.Agents[combo.SelectedIndex-1]:"";Fill();};
            filters.Children.Add(combo);
        }
        search.TextChanged+=(_,_)=>{libraryFilter=search.Text??"";Fill();};
        Fill();
        list.Child=section==0?Rows("Auto,Auto,Auto,*",heading,search,filters,Scroll(rows)):Rows("Auto,Auto,*",heading,search,Scroll(rows));
    }
}

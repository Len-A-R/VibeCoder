using VibeCoder.Runtime;
#if WINDOWS
using System.Windows.Input;
#else
using Avalonia;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using FontWeights=Avalonia.Media.FontWeight;
#endif

namespace VibeCoder;

internal sealed partial class BoardPanel
{
    readonly BoardPanel? parent;
    BoardPanel Root=>parent??this;
    BoardPanel? activeChild;
    BoardPanel ActiveSheet=>activeChild??this;
    readonly Dictionary<string,BoardPanel> openSheets=[];
    internal SheetTab[] Tabs=>Info==null?[]:SheetBook.Of(Info).Tabs;
    internal string SheetId=>id;
    bool switching;
    internal AnswerMapPane? CurrentEditor=>Root.Pane;
    internal void ActivityChanged()=>CurrentEditor?.DrawTabs();
    internal bool Running(string key)=>Root.Page(key)?.editor?.ActiveCount>0;
    BoardPanel? Page(string key)=>key==id?this:openSheets.GetValueOrDefault(key);

    internal void Copied()=>ShowNotice("Ссылка скопирована",temporary:true);
    void Notify()
    {
        if(doc==null)return;
        var home=doc.Document??doc.Info;
        Root.AcceptHome(home);
        Root.changed(home);
    }
    void AcceptHome(BoardInfo home)
    {
        if(doc==null||home.Id!=id)return;
        // Never advance the local edit token of a sheet that has not been reloaded.
        doc=doc with{Info=home with{Version=doc.Info.Version}};
        ActiveSheet.editor?.DrawTabs();
        if(ActiveSheet.editor!=null)ActiveSheet.editor.BoardTitle=home.Title;
    }
    void SyncChild(BoardInfo updated)
    {
        if(Page(updated.Id) is {} panel&&panel.doc?.Info.Version!=updated.Version&&!panel.working&&panel.editor?.Scene.Saving!=true)
            panel.Reload();
    }
    async Task HomeCommand(string action,string title="",bool accept=false)
    {
        if(parent==null)
        {
            if(action=="board-rename")await UpdateBoard(action,title);
            else await Change(action,title,accept:accept);
            return;
        }
        var result=await Fetch(new(action,BoardId:Root.id,Version:Info!.Book?.Tabs.First(t=>t.Id==Root.id).Version??Info.Version,Title:title,Accept:accept));
        if(action=="board-delete"){Root.changed(null);return;}
        if(result.Board==null)return;
        Root.doc=result.Board;Root.Notify();
    }
    internal async Task<MapDocument?> CaptureBook()
    {
        var home=Info!;
        if(home.Book==null)return null;
        var tabs=Tabs.Where(t=>!t.Deleted).ToArray();
        var ids=tabs.Select(t=>t.Id).ToHashSet();
        var all=new List<MapSheetData>();
        foreach(var tab in tabs)
        {
            var data=await Fetch(new("board-open",BoardId:tab.Id));
            if(data.Board==null||data.Map==null||data.Board.Info.Version!=tab.Version)throw new IOException("Лист изменился. Обновите карту перед сохранением.");
            var sheet=MapDocument.Capture(data.Board.Build(),data.Map,tab.Title,ids);
            all.Add(new(tab.Id,tab.Title,sheet.State));
        }
        return new(home.Title,all[0].State,all.ToArray());
    }
    internal async Task<AnswerMapPane> OpenAnalysis()
    {
        if(!writable||Root.switching||Root.doc==null)throw new IOException("Документ занят.");
        var response=await Fetch(new("board-sheet",Id:id,BoardId:Root.id,Version:SheetBook.Of(Root.doc.Info).Revision,Text:"analysis",Accept:true));
        if(response.Board==null||response.Board.Document?.Book?.Tabs.Any(t=>t.Analysis&&t.Id==response.Board.Info.Id)!=true)
            throw new IOException("Служба не поддерживает лист анализа.");
        Root.Activate(response);Root.Notify();
        return Root.ActiveSheet.editor!;
    }
    internal Task TransferAnalysis(string target,int[] ids)=>ActiveSheet.CopyFindings(target,ids);
    internal Task CopyFindings(string target,int[] ids)=>Run(async ()=>{
        if(editor==null||!writable||!Tabs.Any(t=>t.Id==id&&t.Analysis&&!t.Deleted)||
           !Tabs.Any(t=>t.Id==target&&!t.Analysis&&!t.Deleted))throw new IOException("Лист недоступен.");
        var scene=editor.Scene;
        var source=scene.State;
        var nodes=ids.Distinct().Where(n=>n>0&&scene.Valid(n)).Select(n=>scene.Map.Nodes[n]).ToArray();
        if(nodes.Length==0)return;
        var response=await Fetch(new("board-open",BoardId:target));
        var view=response.Board!;
        var map=view.Build();
        var state=response.Map!.Copy();
        foreach(var n in nodes)
        {
            if(scene.State!=source)throw new IOException("Лист изменился. Повторите выбор.");
            string anchor=source.Styles.GetValueOrDefault(n.Id)?.Details?.Anchor??"";
            if(anchor=="")
            {
                anchor=MapBinding.NewId();
                await scene.Edit(new("anchor",n.Id,Label:anchor,Expected:source.Revision));
                source=scene.State;
                if(source.FindAnchor(anchor)!=n.Id)throw new IOException("Не удалось создать ссылку на основание.");
            }
            var back=new MapBinding(MapBinding.NewId(),"map",id,"Основания",Node:anchor);
            if(state.Styles.Values.Any(s=>s.Details?.Bindings?.Any(b=>b.Same(back))==true))continue;
            int next=map.Nodes.Count+state.Parents.Count;
            state.Parents.Add(0);state.AgentKeys[next]=MapBinding.NewId();
            state.Styles[next]=new(n.EditTitle,source.Styles.GetValueOrDefault(n.Id)?.Comment??"",Details:new(Bindings:[back]));
        }
        if(state.Parents.Count==response.Map.Parents.Count)return;
        var result=await Fetch(new("board-edit",BoardId:target,Text:view.Stamp,Version:view.Info.Version,
            Map:new("restore",Snapshot:state,Expected:state.Revision)));
        Root.AcceptHome(result.Board!.Document??result.Board.Info);Root.Notify();
        await GoSheet(target);
    });
    internal async Task GoSheet(string key,MapTrail.Stop? stop=null)
    {
        if(parent!=null){await parent.GoSheet(key,stop);return;}
        if(switching||ActiveSheet.editor?.Scene.Saving==true)return;
        switching=true;ClearNotice();
        try
        {
            if(key!=ActiveSheet.id)
            {
                var response=await Fetch(new("board-open",BoardId:key));
                if((response.Board?.Document??response.Board?.Info)?.Id!=id)throw new IOException("Лист другого документа.");
                Activate(response);
            }
            if(stop!=null)ActiveSheet.Show(stop);
        }
        catch(Exception ex){ShowNotice(ex.Message.Short(180));}
        finally{switching=false;}
    }
    void Activate(Reply response)
    {
        var view=response.Board??throw new IOException("Обновите приложение на компьютере.");
        string key=view.Info.Id;
        var home=view.Document??view.Info;
        if(!SheetBook.Of(home).Tabs.Any(t=>t.Id==key&&!t.Deleted))throw new IOException("Лист в корзине.");
        AcceptHome(home);
        var page=Page(key);
        if(page==null)
        {
            page=new BoardPanel(service,key,group,"",[],writable,files,dark,color,excerpt,jump,changed,createBoard,openBoard,
                links,StartBlank,presentationFolder,this);
            openSheets[key]=page;
        }
        activeChild=page==this?null:page;
        if(page.editor==null||page.doc?.Info.Version!=view.Info.Version||page.doc.Stamp!=view.Stamp)
        {
            if(page.editor?.ActiveCount>0&&response.Map!=null)
            {
                page.doc=view;page.editor.Scene.UpdateState(response.Map);
            }
            else page.Display(response);
        }
        else page.doc=view;
        content.Child=activeChild==null?editor:activeChild;
        page.editor!.BoardTitle=home.Title;
        page.editor.DrawTabs();
        _=page.editor.RefreshLinks(false);
        links.Touch(this);
        // Keep only recent idle surfaces. A running agent always retains its original editor.
        if(activeChild!=null){openSheets.Remove(key);openSheets[key]=page;}
        foreach(var old in openSheets.Values.Where(p=>p!=page&&!p.working&&p.editor is {ActiveCount:0,Scene.Saving:false})
            .Take(Math.Max(0,openSheets.Count-5)).ToArray())openSheets.Remove(old.id);
    }
    internal Task SheetCommand(string op,string target,string title="",int at=-1,int node=0)=>Root.ChangeSheet(op,target,title,at,node);
    async Task ChangeSheet(string op,string key,string title,int at,int node)
    {
        if(!writable||switching||doc==null||ActiveSheet.editor?.Scene.Saving==true)return;
        switching=true;ClearNotice();
        try
        {
            if((op=="delete"||op=="move")&&Running(key))throw new IOException("Сначала завершите задачу агента на листе.");
            var result=await Fetch(new("board-sheet",Id:key,BoardId:id,Version:SheetBook.Of(doc.Info).Revision,
                MapVersion:Page(key)?.doc?.Info.Version??"",Text:op,Title:title,Ticket:at.ToString(),Accept:true,Map:new("sheet",node)));
            Activate(result);
            if(op=="delete")openSheets.Remove(key);
            changed(result.Board!.Document??result.Board.Info);
            if(op=="new")ActiveSheet.editor?.RenameSheet();
        }
        catch(Exception ex){ShowNotice(ex.Message.Short(200));}
        finally{switching=false;}
    }
    internal async Task<IEnumerable<(SheetTab Tab,MapNode Node,MapStyle? Style)>> SearchSheets(string text,CancellationToken cancel)
    {
        var found=new List<(SheetTab,MapNode,MapStyle?)>();
        foreach(var tab in Tabs.Where(s=>!s.Deleted))
        {
            cancel.ThrowIfCancellationRequested();
            var reply=await service.Call(new("board-open",BoardId:tab.Id),cancel);
            if(reply.Board==null||reply.Map==null)continue;
            var map=reply.Board.Build().Edited(reply.Map);
            foreach(var n in map.Nodes.Where(n=>!n.Omitted))
            {
                var style=reply.Map.Styles.GetValueOrDefault(n.Id);
                if(n.Title.Contains(text,StringComparison.OrdinalIgnoreCase)||style?.Details?.Bindings?.Any(b=>b.Kind=="jira"&&b.Target.Contains(text,StringComparison.OrdinalIgnoreCase))==true)
                    found.Add((tab,n,style));
                if(found.Count>=100)return found;
            }
        }
        return found;
    }
}

internal sealed partial class AnswerMapPane
{
    readonly Grid sheetStage;
    BoardPanel? sheetEditor;
    StackPanel? tabLine;
    double stageWidth;
    internal async Task<string> AnalyzeOnSheet(MapTask task)
    {
        if(sheetEditor==null||!task.Native)throw new IOException("Выберите документ проекта и MCP.");
        var context=task.Context;
        var scope=task.Scope==0?null:Scene.Branch(task.Scope);
        if(task.IncludeMap)
            context+="\nИсходный лист\n"+string.Join("\n",Scene.Map.Nodes.Where(n=>!n.Omitted&&(scope==null||scope.Contains(n.Id))).Take(120)
                .Select(n=>n.Parent+" → "+n.Id+" "+n.Title.Short(140)));
        var pane=await sheetEditor.OpenAnalysis();
        return await pane.RunBuild(task with{Scope=0,DirectTree=false,Context=context.Short(48000),
            Instructions=task.Instructions+"\nПубликуй исследование на листе Анализ сразу через MCP. Добавь отдельную ветвь задачи. "+
            "Различай вопросы, факты, гипотезы, проверки, противоречия и выводы. Прикрепляй источники и направленные связи с основаниями. "+
            "Уточняй статус гипотезы по мере проверок. Не удаляй прежние ветви и не публикуй внутренние рассуждения."});
    }
    internal void InstallSheets(BoardPanel panel)
    {
        sheetEditor=panel;
        tabLine=new StackPanel{Orientation=Orientation.Horizontal};
        var dock=ZoomBar(tabLine);
        dock.HorizontalAlignment=HorizontalAlignment.Left;dock.VerticalAlignment=VerticalAlignment.Bottom;
        sheetStage.Children.Add(dock);
        void Resize(double width)
        {
            if(width<=0)return;
            stageWidth=width;
            bool narrow=width<570;
            dock.Margin=new Thickness(10,0,0,narrow?60:10);
            dock.MaxWidth=Math.Max(0,width-(narrow?20:340));
            DrawTabs();
        }
#if WINDOWS
        sheetStage.SizeChanged+=(_,e)=>Resize(e.NewSize.Width);
        Resize(sheetStage.ActualWidth);
#else
        sheetStage.SizeChanged+=(_,e)=>Resize(e.NewSize.Width);
        Resize(sheetStage.Bounds.Width);
#endif
        DrawTabs();
    }
    internal void DrawTabs()
    {
        if(sheetEditor is not {} panel||tabLine==null)return;
        var tabs=panel.Tabs.Where(t=>!t.Deleted).ToArray();
        int at=Array.FindIndex(tabs,t=>t.Id==panel.SheetId);
        if(at<0)return;
        double room=Math.Max(90,stageWidth-(stageWidth<570?116:438));
        var headers=new StackPanel{Orientation=Orientation.Horizontal};
        tabLine.Children.Clear();
        tabLine.Children.Add(IconButton("M3 5H21M3 12H21M3 19H21","Все листы и задачи",AllSheets));
#if WINDOWS
        var scroll=new TabScrollViewer{Content=headers};
#else
        var scroll=Client.WorkspaceView.TabStrip(headers,()=>headers.Children[at]);
#endif
        scroll.MaxWidth=room;
        tabLine.Children.Add(scroll);
        foreach(var tab in tabs)
        {
            bool active=tab.Id==panel.SheetId;
            Button b=null!;
            b=Tool((panel.Running(tab.Id)?"● ":"")+tab.Title.Short(16),tab.Title,()=>{
                if(!active)_=panel.GoSheet(tab.Id);
                else ShowActions(SheetMenu(tab),b,"Лист");
            },active);
            b.MaxWidth=Math.Min(144,room-3);
            b.Padding=new Thickness(7,4,7,4);b.Margin=new Thickness(1,0,1,0);
            b.Content=new TextBlock{Text=b.Content?.ToString()??"",TextTrimming=TextTrimming.CharacterEllipsis,
                FontWeight=active?FontWeights.SemiBold:FontWeights.Normal};
#if WINDOWS
            b.PreviewMouseRightButtonUp+=(_,e)=>{e.Handled=true;ShowActions(SheetMenu(tab),b,"Лист");};
            b.PreviewMouseDoubleClick+=(_,e)=>{if(Scene.Writable){e.Handled=true;RenameSheet(tab);}};
            if(Scene.Writable)
            {
                System.Windows.Point origin=default;
                b.PreviewMouseLeftButtonDown+=(_,e)=>origin=e.GetPosition(b);
                b.PreviewMouseMove+=(_,e)=>{
                    if(e.LeftButton==MouseButtonState.Pressed&&b.IsMouseCaptured&&(origin-e.GetPosition(b)).Length>7)
                        DragDrop.DoDragDrop(b,new DataObject("VibeCoder.Sheet",tab.Id),DragDropEffects.Move);
                };
                b.AllowDrop=true;
                b.Drop+=(_,e)=>{
                    if(e.Data.GetData("VibeCoder.Sheet") is string from&&from!=tab.Id&&panel.Tabs.Any(t=>t.Id==from&&!t.Deleted))
                    {e.Handled=true;_=panel.SheetCommand("reorder",from,at:Array.IndexOf(panel.Tabs,tab));}
                };
            }
#else
            b.ContextRequested+=(_,e)=>{e.Handled=true;ShowActions(SheetMenu(tab),b,"Лист");};
            b.DoubleTapped+=(_,e)=>{if(Scene.Writable){e.Handled=true;RenameSheet(tab);}};
#endif
            headers.Children.Add(b);
#if WINDOWS
            if(active)b.Loaded+=(_,_)=>b.BringIntoView();
#endif
        }
        if(Scene.Writable)tabLine.Children.Add(IconButton("M12 3V21M3 12H21","Добавить лист",()=>_=panel.SheetCommand("new",panel.SheetId)));
    }
    MapAction[] SheetMenu(SheetTab tab)
    {
        var panel=sheetEditor!;
        var tabs=panel.Tabs;
        int pos=Array.IndexOf(tabs,tab);
        int prev=pos-1,next=pos+1;
        while(prev>=0&&tabs[prev].Deleted)prev--;
        while(next<tabs.Length&&tabs[next].Deleted)next++;
        var menu=new List<MapAction>{new("Все листы и задачи…",AllSheets)};
        if(Scene.Writable)
        {
            if(tab.Analysis&&panel.SheetId==tab.Id)
                foreach(var target in tabs.Where(t=>!t.Analysis&&!t.Deleted))
                    menu.Add(new("Перенести выводы → "+target.Title,()=>_=panel.CopyFindings(target.Id,Scene.Selection),Scene.Selection.Any(i=>i>0)));
            menu.Add(new("Переименовать…",()=>RenameSheet(tab)));
            menu.Add(new("Копировать ссылку на лист",()=>_=CopyAddress(tab.Id)));
            menu.Add(new("Дублировать",()=>_=panel.SheetCommand("duplicate",tab.Id)));
            menu.Add(new("Левее",()=>_=panel.SheetCommand("reorder",tab.Id,at:prev),prev>=0));
            menu.Add(new("Правее",()=>_=panel.SheetCommand("reorder",tab.Id,at:next),next<tabs.Length));
            menu.Add(SeparatorAction);
            if(panel.Info?.Book?.UndoMove is {Length:>0})menu.Add(new("Отменить перенос ветви",()=>_=panel.SheetCommand("undo-move",tab.Id)));
            menu.Add(new("Удалить лист…",()=>DeleteSheet(tab),tabs.Count(t=>!t.Deleted)>1&&!panel.Running(tab.Id)));
        }
        return menu.ToArray();
    }
    static string SheetAddress(string home,string sheet,string anchor)=>"vibecoder://sheet/"+home+"/"+sheet+(anchor==""?"":"/"+anchor);
    async Task CopyAddress(string sheet,int node=-1)
    {
        if(sheetEditor?.Info is not {} home)return;
        try
        {
            string anchor="";
            if(node>=0)
            {
                anchor=Scene.State.Styles.GetValueOrDefault(node)?.Details?.Anchor??"";
                if(anchor=="")
                {
                    anchor=MapBinding.NewId();
                    await Scene.Edit(new("anchor",node,Label:anchor,Expected:Scene.State.Revision));
                    if(Scene.State.FindAnchor(anchor)!=node)throw new IOException("Не удалось сохранить адрес узла.");
                }
            }
            var value=SheetAddress(home.Id,sheet,anchor);
#if WINDOWS
            Clipboard.SetText(value);
#else
            var clipboard=TopLevel.GetTopLevel(this)?.Clipboard??throw new IOException("Буфер обмена недоступен.");
            await clipboard.SetTextAsync(value);
#endif
            sheetEditor.Copied();
        }
        catch(Exception ex){Sheet("Ссылка").Children.Add(Label(ex.Message.Short(140),"Error"));}
    }
    async Task PasteAddress(int node)
    {
        if(sheetEditor?.Info is not {} home)return;
        var error=Label("","Error");
        try
        {
#if WINDOWS
            string address=Clipboard.GetText();
#else
            var clipboard=TopLevel.GetTopLevel(this)?.Clipboard??throw new IOException("Буфер обмена недоступен.");
            string address=await clipboard.TryGetTextAsync()??"";
#endif
            var parts=address.Trim().Split('/');
            if(parts.Length is not (5 or 6)||parts[0]!="vibecoder:"||parts[1]!=""||parts[2]!="sheet"||parts[3]!=home.Id||
               !sheetEditor.Tabs.Any(t=>t.Id==parts[4]&&!t.Deleted)||parts.Length==6&&!Guid.TryParseExact(parts[5],"N",out _))
                throw new IOException("Скопируйте ссылку на лист или задачу этого документа.");
            var reply=await LinkCall(new("board-open",BoardId:parts[4]));
            var anchor=parts.Length==6?parts[5]:"";
            var target=anchor==""?0:reply.Map!.FindAnchor(anchor);
            if(target<0)throw new IOException("Задача удалена или перенесена.");
            if(parts[4]==Scene.Board&&target==node)throw new IOException("Выберите другой узел.");
            string title=reply.Board!.Build().Edited(reply.Map!).Nodes[target].Title;
            if(await Bind(node,new(MapBinding.NewId(),"map",parts[4],title.ReplaceLineEndings(" ").Short(80),Node:anchor),null,error))return;
        }
        catch(Exception ex){error.Text=ex.Message.Short(150);}
        Sheet("Вставить ссылку").Children.Add(error);
    }
    internal void RenameSheet(SheetTab? tab=null)
    {
        if(sheetEditor is not {} panel||!Scene.Writable)return;
        tab??=panel.Tabs.First(t=>t.Id==panel.SheetId);
        var form=Sheet("Название листа",340);
        var field=Input("Название листа",tab.Title,100);form.Children.Add(field);
        var error=Label("","Error");form.Children.Add(error);
        void Save()
        {
            var name=field.Text?.Trim()??"";
            if(name==""||panel.Tabs.Any(t=>t.Id!=tab.Id&&name.Equals(t.Title,StringComparison.OrdinalIgnoreCase)))
            {error.Text="Введите уникальное название.";return;}
            CloseOverlay();if(name!=tab.Title)_=panel.SheetCommand("rename",tab.Id,name);
        }
        field.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;Save();}};
        form.Children.Add(Tool("Сохранить","Сохранить название листа",Save,true));
        field.Focus();field.SelectAll();
    }
    void DeleteSheet(SheetTab tab)
    {
        var form=Sheet("Удалить лист?",370);
        form.Children.Add(Label("«"+tab.Title+"» останется в корзине. Входящие ссылки будут недоступны до восстановления."));
        var counts=Label("Проверка ссылок…");form.Children.Add(counts);
        async Task Counts()
        {
            try
            {
                var response=await LinkCall(new("board-open",BoardId:tab.Id));
                var state=response.Map!;
                var tasks=state.Styles.Values.Count(s=>s.Details is {Progress:>=0} or {Issue:not null});
                var incoming=(await LinkCall(new("link-back",BoardId:tab.Id))).Link?.Back?.Length??0;
                counts.Text=$"Входящих ссылок {incoming} · задач {tasks} · шагов показа {state.Scenarios.Items.Sum(s=>s.Steps.Length)}";
            }
            catch(Exception ex){counts.Text=ex.Message.Short(100);}
        }
        _=Counts();
        var row=new WrapPanel();
        row.Children.Add(Tool("Отмена","Закрыть",CloseOverlay));
        row.Children.Add(Tool("В корзину","Удалить лист",()=>{CloseOverlay();_=sheetEditor!.SheetCommand("delete",tab.Id);},true));
        form.Children.Add(row);
    }
    void AllSheets()
    {
        var panel=sheetEditor!;
        var form=Sheet("Листы и задачи",440);
        form.Children.Add(Label("Поиск по листам, узлам и ключам Jira"));
        var search=Input("Поиск по листам, узлам и ключам Jira","",100);form.Children.Add(search);
        var list=new StackPanel();form.Children.Add(list);
        CancellationTokenSource? pending=null;
        var dialog=overlay;
        async Task Draw()
        {
            pending?.Cancel();pending?.Dispose();pending=new();var token=pending.Token;
            list.Children.Clear();var query=search.Text?.Trim()??"";
            foreach(var tab in panel.Tabs.Where(t=>!t.Deleted&&t.Title.Contains(query,StringComparison.OrdinalIgnoreCase)))
            {
                var row=new WrapPanel();
                row.Children.Add(Tool(tab.Title.Short(32),tab.Title,()=>{CloseOverlay();_=panel.GoSheet(tab.Id);},tab.Id==panel.SheetId));
                Button more=null!;more=Tool("⋯","Действия с листом",()=>ShowActions(SheetMenu(tab),more,"Лист"));
                row.Children.Add(more);list.Children.Add(row);
            }
            if(query=="")
            {
                foreach(var tab in panel.Tabs.Where(t=>t.Deleted&&Scene.Writable))
                    list.Children.Add(Tool("Восстановить · "+tab.Title.Short(29),"Восстановить лист",()=>{CloseOverlay();_=panel.SheetCommand("restore",tab.Id);}));
                return;
            }
            try
            {
                await Task.Delay(280,token);
                foreach(var item in await panel.SearchSheets(query,token))
                {
                    if(token.IsCancellationRequested||dialog!=overlay)return;
                    var progress=item.Style?.Details?.Progress??-1;
                    list.Children.Add(Tool(item.Tab.Title.Short(14)+" › "+item.Node.Title.Short(25)+(progress>=0?" · "+progress+"%":""),item.Node.Title,async ()=>{
                        CloseOverlay();await panel.GoSheet(item.Tab.Id);
                        if(panel.CurrentEditor?.Scene is {} scene&&scene.Board==item.Tab.Id&&scene.Valid(item.Node.Id))scene.FindNode(item.Node.Id,false);
                    }));
                }
            }
            catch(OperationCanceledException){}
            catch(Exception ex){if(!token.IsCancellationRequested)list.Children.Add(Label(ex.Message.Short(150),"Error"));}
        }
        search.TextChanged+=(_,_)=>_=Draw();_=Draw();search.Focus();
    }
}

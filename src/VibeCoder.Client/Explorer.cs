using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using VibeCoder.Runtime;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    readonly HashSet<string> expanded=[];
    IWorkspace? fileOwner;
    int treeRevision;
    void Explorer()
    {
        if(fileOwner==service&&fileOwner!=null&&list.Tag as string=="files"&&list.Child!=null)return;
        if(fileOwner!=service)expanded.Clear();
        fileOwner=service;list.Tag="files";
        var projectName=Single(state?.Project??"Проект",13,Ink,true);
        ToolTip.SetTip(projectName,service==local?project:state?.Project);
        var title=Columns("*,Auto",Text("Проводник",17,Ink,true),
            ToolButton(Text("↻",19,Muted),"Обновить",()=>{list.Tag=null;Explorer();}));
        var query=Field("Найти файл или папку");
        var root=Row(Glyph(19,Warn,15),projectName);
        var rows=Stack();rows.Spacing=2;
        var collapse=ToolButton(Text("Свернуть дерево",13,Muted),"Свернуть дерево",()=>{expanded.Clear();list.Tag=null;Explorer();});
        list.Child=Rows("Auto,Auto,Auto,*,Auto",title,query,root,Scroll(rows),collapse);
        if(state?.Browse!=true)
        {
            query.IsEnabled=collapse.IsEnabled=false;
            rows.Children.Add(Text(state?.Mobile==true?"Для доступа к файлам подключите компьютер.":
                "В диспетчере устройств на компьютере включите «Файлы» для этого устройства.",13,Muted));
            rows.Children.Add(Click("Подключения",()=>OpenSidebar(4)));return;
        }
        async Task Populate(StackPanel output,string folder,string search,int depth,int version)
        {
            if(version!=treeRevision||service!=fileOwner)return;
            output.Children.Clear();output.Children.Add(Text("Чтение…",12,Muted));
            var response=await Call(new("folder",Text:folder,Title:search));
            if(version!=treeRevision||service!=fileOwner)return;
            output.Children.Clear();
            if(response?.Entries==null){output.Children.Add(Text("Нет доступа к папке.",13,Warn));return;}
            foreach(var file in response.Entries)
            {
                var path=file.Path;
                var name=Single(Path.GetFileName(path),13,Ink);
                var arrow=new Border{Width=12};
                var icon=Glyph(file.Directory?19:1,file.Directory?Warn:Muted,15);
                Control label=search==""?name:Stack(name,Single(path,11,Muted));
                var row=Columns("12,16,*",arrow,icon,label);row.ColumnSpacing=5;
                var nested=new StackPanel();
                bool open=search==""&&file.Directory&&expanded.Contains(path);
                void Mark()
                {
                    if(file.Directory)arrow.Child=open?Glyph(14,Muted,10):new Avalonia.Controls.Shapes.Path{
                        Width=7,Height=11,Data=Geometry.Parse("M1 1L6 6L1 11"),Stroke=Muted,StrokeThickness=1.4};
                    nested.IsVisible=open;
                }
                var item=ToolButton(row,path,()=>{
                    if(!file.Directory){OpenDocument(Files,path);return;}
                    open=!open;Mark();
                    if(open)
                    {
                        expanded.Add(path);
                        if(nested.Children.Count==0)_=Run(()=>Populate(nested,path,"",depth+1,version));
                    }
                    else expanded.Remove(path);
                });
                item.HorizontalAlignment=item.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                item.MinHeight=phone?38:29;item.Padding=new Thickness(3+Math.Min(depth,8)*13,3,3,3);
                output.Children.Add(item);
                if(file.Directory)
                {
                    output.Children.Add(nested);Mark();
                    if(open)_=Run(()=>Populate(nested,path,"",depth+1,version));
                }
            }
            if(response.Id=="limit")output.Children.Add(Text("Список ограничен. Уточните поиск.",12,Warn));
            if(output.Children.Count==0)output.Children.Add(Text(search==""?"Пустая папка":"Совпадений нет",13,Muted));
        }
        query.TextChanged+=(_,_)=>{
            int version=++treeRevision;
            _=Run(async ()=>{await Task.Delay(275);await Populate(rows,"",query.Text?.Trim()??"",0,version);});
        };
        _=Run(()=>Populate(rows,"","",0,++treeRevision));
    }
    async Task ShowFile()
    {
        int generation=revision;
        var path=selected;
        detail.Child=Text("Загрузка файла…",13,Muted);
        var reply=state?.Browse==true?await Call(new("read-file",Text:path)):null;
        if(disposed||generation!=revision)return;
        if(reply==null){detail.Child=Text(host.notice.Text??"Файл недоступен",14,Warn);return;}
        Control content;
        var range=host.fileRanges.GetValueOrDefault(path);
        var location=new SourceLink(path,range.First,range.Last);
        if(reply.Data!=null)
        {
            using var stream=new MemoryStream(reply.Data);
            content=new Image{Source=new Bitmap(stream),Stretch=Stretch.Uniform};
        }
        else if(location.Selection(reply.Live) is {} marked)
        {
            // A binding opened this file at its lines. They are tinted and scrolled into view.
            int start=marked.Start,end=start+marked.Length;
            var selection=Box(Code(reply.Live[start..end],Ink),Tint,6);
            var lines=Stack(Code(reply.Live[..start].TrimEnd('\r','\n'),Ink),selection,Code(reply.Live[end..].TrimStart('\r','\n'),Ink));
            lines.Spacing=2;content=Scroll(lines);
            Avalonia.Threading.Dispatcher.UIThread.Post(()=>selection.BringIntoView(),Avalonia.Threading.DispatcherPriority.Background);
        }
        else
        {
            var language=Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
            content=Scroll(language=="md"?Formatted(reply.Live):Snippet(reply.Live,language));
        }
        // The reverse scenario: bind this file, or a range of its lines, to the node selected on a map.
        Control? bind=null;
        if(reply.Data==null)
        {
            int total=CodeAnchor.Split(reply.Live).Length;
            var from=Field("с",range.First>0?range.First.ToString():"");var to=Field("по",range.First>0?range.Last.ToString():"");
            from.Width=to.Width=64;
            var target=Text("",12,Muted);
            var flyout=new Flyout();
            async Task Attach()
            {
                if(host.MapLinks.Active is not {} panel||panel.CodeTarget==null){Notice("Выберите один узел на открытой карте.",true);return;}
                int first=0,last=0;
                if(!string.IsNullOrWhiteSpace(from.Text))
                {
                    if(!int.TryParse(from.Text.Trim(),out first)||first<1||first>total){Notice("Первая строка — от 1 до "+total+".",true);return;}
                    last=first;
                    if(!string.IsNullOrWhiteSpace(to.Text)&&(!int.TryParse(to.Text.Trim(),out last)||last<first||last>total))
                    {Notice("Последняя строка — от "+first+" до "+total+".",true);return;}
                }
                string error=await panel.AttachCode(path,reply.Live,first,last);
                flyout.Hide();
                Notice(error==""?"Привязка добавлена к узлу карты.":error,error!="");
            }
            flyout.Content=Stack(Text("Привязать к узлу карты",14,Ink,true),target,
                Row(Text("Строки",13,Muted),from,to),Text("Пустые поля — файл целиком.",12,Muted),Click("Привязать",()=>_=Run(Attach),true));
            flyout.Opening+=(_,_)=>target.Text=host.MapLinks.Active?.CodeTarget is {} node?"Узел: "+node:"Выберите один узел на открытой карте.";
            var open=ToolButton(Glyph(MapGlyph),"Привязать к узлу карты",()=>{});
            open.Flyout=flyout;bind=open;
            var menu=new ContextMenu();
            var entry=new MenuItem{Header="Добавить к узлу карты…"};
            entry.Click+=(_,_)=>flyout.ShowAt(open);
            menu.Items.Add(entry);content.ContextMenu=menu;
        }
        var copy=ToolButton(Glyph(21),"Скопировать относительный путь",()=>_=Run(async ()=>{
            if(TopLevel.GetTopLevel(this)?.Clipboard is {} clipboard)await clipboard.SetTextAsync(path);
        }));
        var caption=Single(path+(range.First>0?"  ·  "+location.Location:""),13,Muted,true);ToolTip.SetTip(caption,path);
        var refresh=ToolButton(Text("↻",19,Muted),"Обновить",()=>_=Run(ShowFile));
        detail.Child=Rows("Auto,*",Columns("*,Auto,Auto,Auto",caption,bind??new Border(),copy,refresh),content);
    }
}

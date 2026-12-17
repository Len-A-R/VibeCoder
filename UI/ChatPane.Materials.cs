using Microsoft.Win32;
using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace VibeCoder;

internal sealed partial class ChatPane
{
    internal Button MaterialsButton {get;private set;}=null!;
    internal Popup MaterialsPopup {get;}=new(){AllowsTransparency=true,StaysOpen=false,Placement=PlacementMode.Bottom,VerticalOffset=6};
    internal ChatMaterials? Materials {get;private set;}
    CancellationTokenSource? materialLoad;
    bool allOutputs,allSources;
    const int PreviewRows=3;
    readonly StackPanel menuBody=new();
    readonly ScrollViewer menuScroll=new(){VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};

    void InitializeMaterials()
    {
        MaterialsButton=Btn("",ToggleMaterials,"","Результаты и источники диалога");
        MaterialsButton.Content=new System.Windows.Shapes.Path{
            Data=Geometry.Parse("M2,5 A2.1,2.1 0 1 1 6.2,5 A2.1,2.1 0 1 1 2,5 Z M10,5 H20 M2,15 A2.1,2.1 0 1 1 6.2,15 A2.1,2.1 0 1 1 2,15 Z M10,15 H17"),
            Stroke=Paint("Ink"),StrokeThickness=1.5,StrokeLineJoin=PenLineJoin.Round,
            StrokeStartLineCap=PenLineCap.Round,StrokeEndLineCap=PenLineCap.Round};
        AutomationProperties.SetName(MaterialsButton,"Результаты и источники диалога");
        MaterialsButton.Width=36;MaterialsButton.Height=32;MaterialsButton.Padding=new Thickness(5,6,5,6);
        MaterialsButton.Margin=new Thickness(4,4,d.MainChat==null?0:10,4);
        MaterialsButton.VerticalAlignment=VerticalAlignment.Center;
        menuScroll.Content=menuBody;
        menuScroll.MaxHeight=Math.Min(535,SystemParameters.WorkArea.Height*.72);
        var frame=PanelBox(menuScroll,"Paper",8);
        frame.Width=320;frame.CornerRadius=new CornerRadius(14);
        frame.PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Escape){CloseMaterials();MaterialsButton.Focus();e.Handled=true;}
            else if(e.Key is Key.Up or Key.Down)
            {
                if(Keyboard.FocusedElement is UIElement element)
                    element.MoveFocus(new TraversalRequest(e.Key==Key.Up?FocusNavigationDirection.Up:FocusNavigationDirection.Down));
                e.Handled=true;
            }
        };
        KeyboardNavigation.SetTabNavigation(frame,KeyboardNavigationMode.Cycle);
        MaterialsPopup.Child=frame;
        MaterialsPopup.PlacementTarget=MaterialsButton;
        MaterialsPopup.Closed+=(_,_)=>{
            CancelMaterials();
            MaterialsButton.Background=Brushes.Transparent;
            menuBody.Children.Clear();Materials=null;
        };
        MaterialsButton.IsVisibleChanged+=(_,_)=>{if(!MaterialsButton.IsVisible)CloseMaterials();};
        Unloaded+=(_,_)=>CloseMaterials();
    }

    void ToggleMaterials()
    {
        if(MaterialsPopup.IsOpen){CloseMaterials();return;}
        allOutputs=allSources=false;
        MaterialsButton.Background=Paint("Tint");
        MaterialsPopup.HorizontalOffset=MaterialsButton.ActualWidth-320;
        menuScroll.ScrollToHome();
        MaterialsPopup.IsOpen=true;
        ReloadMaterials();
    }

    void CancelMaterials()
    {
        materialLoad?.Cancel();materialLoad?.Dispose();materialLoad=null;
    }
    void CloseMaterials()
    {
        CancelMaterials();MaterialsPopup.IsOpen=false;
    }

    async void ReloadMaterials()
    {
        CancelMaterials();
        materialLoad=new();
        var token=materialLoad.Token;
        if(Materials==null)
        {
            menuBody.Children.Clear();
            var loading=Text("Загрузка материалов…",13,"Muted");loading.Margin=new Thickness(10);
            menuBody.Children.Add(loading);
        }
        try
        {
            var next=await ChatMaterials.Read(host,d,token);
            if(token.IsCancellationRequested||!MaterialsPopup.IsOpen)return;
            Materials=next;
            DrawMaterials();
            if(MaterialsButton.IsKeyboardFocused)menuBody.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        }
        catch(Exception ex)
        {
            if(token.IsCancellationRequested)return;
            menuBody.Children.Clear();menuBody.Children.Add(Text(ex.Message.Short(),13,"Warning"));
        }
    }

    void DrawMaterials()
    {
        if(Materials==null)return;
        menuBody.Children.Clear();
        Section("Результаты",Materials.Outputs,false,allOutputs);
        var separator=new Border{Background=Paint("Edge"),Height=1,Margin=new Thickness(10,8,10,7)};
        menuBody.Children.Add(separator);
        Section("Источники",Materials.Sources,true,allSources);
    }

    void Section(string title,List<ChatMaterial> items,bool sources,bool expanded)
    {
        var heading=new DockPanel{Margin=new Thickness(11,0,2,1)};
        if(!d.ReadOnlyHistory)
        {
            var add=MaterialTool("\uE710",sources?"Добавить источники из файлов":"Открыть файл как результат",()=>{
                CloseMaterials();
                if(sources)PickSources();else host.PickResult(d);
            });
            heading.Place(add,Dock.Right);
        }
        var label=Text(title,13,"Muted",true);
        if(items.Count!=0)label.ToolTip="Всего · "+items.Count;
        heading.Children.Add(label);menuBody.Children.Add(heading);
        if(!sources&&!d.ReadOnlyHistory)
            menuBody.Children.Add(ActionRow("Создать результат","\uE70F",()=>{CloseMaterials();CreateResult();}));
        if(items.Count==0&&(sources||d.ReadOnlyHistory))
        {
            var empty=Text(sources?"Пока нет источников":"Пока нет результатов",13,"Muted");
            empty.Margin=new Thickness(11,5,7,9);menuBody.Children.Add(empty);
        }
        foreach(var item in items.Take(expanded?items.Count:PreviewRows))menuBody.Children.Add(MaterialRow(item,sources));
        if(items.Count>PreviewRows)
        {
            var toggle=ActionRow(expanded?"Свернуть":"Показать все  ·  "+items.Count,expanded?"\uE70E":"\uE70D",()=>{
                if(sources)allSources=!allSources;else allOutputs=!allOutputs;
                DrawMaterials();
                if(expanded)menuScroll.ScrollToHome();
            });
            toggle.Tag=sources?"all-sources":"all-results";
            menuBody.Children.Add(toggle);
        }
    }
    static Button MaterialTool(string icon,string tip,Action click)
    {
        var button=Btn(icon,click,"",tip);
        button.FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        button.FontSize=13;button.Foreground=Paint("Muted");button.Width=button.Height=29;
        button.Padding=new Thickness(3);
        AutomationProperties.SetName(button,tip);
        return button;
    }
    static Button ActionRow(string title,string icon,Action click)
    {
        var button=Btn("",click);
        var row=new DockPanel();
        var glyph=Text(icon,13,"Muted");glyph.FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
        glyph.Width=20;glyph.Margin=new Thickness(0,0,7,0);glyph.TextAlignment=TextAlignment.Center;
        row.Place(glyph,Dock.Left);
        row.Children.Add(Text(title,13,"Muted"));
        button.Padding=new Thickness(9,6,9,6);button.Content=row;
        button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        AutomationProperties.SetName(button,title);
        return button;
    }
    FrameworkElement MaterialRow(ChatMaterial item,bool sources)
    {
        var row=new DockPanel();
        var file=item.File;
        var added=sources&&d.ChatSources?.Any(f=>f.Location.Equals(file.Location,StringComparison.OrdinalIgnoreCase))==true;
        if(added&&!d.ReadOnlyHistory)
            row.Place(MaterialTool("\uE711","Убрать из источников, сохранив файл",()=>{
                d.ChatSources!.RemoveAll(f=>f.Location.Equals(file.Location,StringComparison.OrdinalIgnoreCase));
                host.Changed(d);ReloadMaterials();
            }),Dock.Right);
        if(sources&&!browsing&&item.Entry is not <0&&(file.Picture||file.Editable&&file.Location!=""))
            row.Place(MaterialTool("\uE723","Добавить в черновик",()=>{
                CloseMaterials();
                if(file.Picture)AddFiles([file.Location]);else InsertFile(file.Location);
            }),Dock.Right);
        if(sources&&item.Entry is <0)
        {
            var draftLabel=Text("Черновик",11,"Muted");draftLabel.Margin=new Thickness(4,0,9,0);
            row.Place(draftLabel,Dock.Right);
        }
        var content=new DockPanel();
        var type=MainWindow.ResultType(file);
        if(file.Picture)
        {
            var thumbnail=new ChatThumbnail(new(item.Entry??0,file),_=>{},20)
                {Focusable=false,IsHitTestVisible=false,Margin=new Thickness(0,0,5,0)};
            content.Place(thumbnail,Dock.Left);
        }
        else content.Place(new Image{Source=host.TabIcon(type.Symbol),Width=17,Height=17,Margin=new Thickness(4,0,10,0)},Dock.Left);
        var name=Text(item.Title,13);
        name.TextTrimming=TextTrimming.CharacterEllipsis;name.TextWrapping=TextWrapping.NoWrap;
        content.Children.Add(name);
        var open=Btn("",()=>{CloseMaterials();OpenMaterial(item,sources);},"",
            item.Title+"\n"+(file.Location==""?type.Description:file.Location));
        open.Content=content;open.Tag=item;open.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        open.Padding=new Thickness(6,2,7,2);open.MinHeight=32;
        AutomationProperties.SetName(open,item.Title);
        if(item.Document!=null&&!d.ReadOnlyHistory)open.ContextMenu=host.MaterialMenu(item.Document,CloseMaterials);
        row.Children.Add(open);return row;
    }
    internal void OpenMaterial(ChatMaterial item,bool source)
    {
        if(item.Document is {} doc){host.Open(doc);return;}
        if(item.File.Picture&&item.Entry is int index)
        {
            OpenImage(new ChatPicture(index,item.File));return;
        }
        if(item.File.Location!=""&&!File.Exists(item.File.Location))
        {
            host.Info("Файл недоступен · "+item.File.Name);return;
        }
        try
        {
            if(item.File.Location!=""&&Results.InDirectory(item.File.Location,d.Folder))
                OpenSource(new SourceLink(item.File.Location));
            else host.ResultTab(item.File,d,fromSources:source);
        }
        catch(Exception ex){host.Info(ex.Message.Short());}
    }
    void PickSources()
    {
        var picker=new OpenFileDialog{Title="Добавить источники в диалог",Multiselect=true,InitialDirectory=d.Folder,
            Filter="Файлы проекта|*.*"};
        if(picker.ShowDialog(Window.GetWindow(this))==true)
        {
            RememberSources(picker.FileNames);
            if(IsVisible)ToggleMaterials();
        }
    }
    internal void RememberSources(IEnumerable<string> paths)
    {
        foreach(var path in paths)
        {
            if(ChatMaterials.Picked(path,d.Folder) is not {} file)continue;
            var files=d.ChatSources??=[];
            files.RemoveAll(f=>f.Location.Equals(file.Location,StringComparison.OrdinalIgnoreCase));
            files.Add(file);
        }
        host.Changed(d);
    }
}

using VibeCoder.Runtime;
#if WINDOWS
using System.Windows.Input;
using Element=System.Windows.FrameworkElement;
using Shapes=System.Windows.Shapes;
#else
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Controls.Primitives;
using Element=Avalonia.Controls.Control;
using Shapes=Avalonia.Controls.Shapes;
#endif

namespace VibeCoder;

// Pickers for source code, Git objects and other maps. Every list comes from the computer that owns the project.
internal sealed partial class AnswerMapPane
{
    static void Show(Element item,bool visible)
    {
#if WINDOWS
        item.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
#else
        item.IsVisible=visible;
#endif
    }
    Button ListRow(string title,string detail,Action run,double indent=0,Element? icon=null)
    {
        var text=new StackPanel{Margin=new Thickness(icon==null?indent:0,0,0,0)};
        var head=Label(title,"Ink");head.Margin=new Thickness(3,1,3,1);head.TextWrapping=TextWrapping.NoWrap;
        head.TextTrimming=TextTrimming.CharacterEllipsis;text.Children.Add(head);
        if(detail!="")
        {
            var tail=Label(detail);tail.Margin=new Thickness(3,0,3,1);tail.FontSize=11.5;tail.TextWrapping=TextWrapping.NoWrap;
            tail.TextTrimming=TextTrimming.CharacterEllipsis;text.Children.Add(tail);
        }
        var row=Tool("",detail==""?title:title+"\n"+detail,run);
        if(icon==null)row.Content=text;
        else
        {
            var line=new Grid{Margin=new Thickness(indent,0,0,0)};
            line.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            line.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            icon.VerticalAlignment=detail==""?VerticalAlignment.Center:VerticalAlignment.Top;
            icon.Margin=new Thickness(icon.Margin.Left,detail==""?0:3,5,0);
            line.Children.Add(icon);SetColumn(text,1);line.Children.Add(text);
            row.Content=line;
        }row.HorizontalAlignment=HorizontalAlignment.Stretch;row.HorizontalContentAlignment=HorizontalAlignment.Left;
        row.Padding=new Thickness(4,2,4,2);row.MinHeight=detail==""?27:38;
        return row;
    }
    // File icons: a yellow folder, open or closed, and a page tinted by the kind of file.
    static readonly (string Tone,string[] Kinds)[] fileTones=[
        ("#8E4EC6",["cs","csx","vb","fs","razor"]),("#E5484D",["pas","dpr","dpk","inc","dfm","lpr","lfm"]),
        ("#F76B15",["sql","ddl"]),("#3E63DD",["ps1","psm1","psd1","sh","bash","bat","cmd","py"]),
        ("#C29100",["js","mjs","ts","jsx","tsx","json","yml","yaml","toml","ini","env"]),
        ("#12A594",["xml","xaml","axaml","csproj","vbproj","fsproj","props","targets","sln","slnx","resx","config","nuspec","manifest"]),
        ("#30A46C",["jenkins","jenkinsfile","groovy","gradle","dockerfile","makefile","go","rs","java","kt"]),
        ("#D6409F",["html","htm","css","scss","less","svg","png","jpg","jpeg","gif","bmp","ico","webp"]),
        ("#687076",["md","txt","rst","log","csv"])];
    static string FileTone(string name)
    {
        string file=name[(name.LastIndexOf('/')+1)..].ToLowerInvariant();
        string kind=file is "jenkinsfile" or "dockerfile" or "makefile"?file:Path.GetExtension(file).TrimStart('.');
        foreach(var (tone,kinds) in fileTones)if(kinds.Contains(kind))return tone;
        return "#7C8A96";
    }
    static SolidColorBrush Tone(string hex,byte alpha=255)=>new(Color.FromArgb(alpha,Convert.ToByte(hex[1..3],16),
        Convert.ToByte(hex[3..5],16),Convert.ToByte(hex[5..7],16)));
    static Shapes.Path Shape(string data,SolidColorBrush? fill,SolidColorBrush? stroke,double thickness=1.1)
    {
        var shape=new Shapes.Path{Data=Geometry.Parse(data),Fill=fill,Stroke=stroke,StrokeThickness=thickness};
#if WINDOWS
        shape.StrokeLineJoin=PenLineJoin.Round;shape.StrokeStartLineCap=shape.StrokeEndLineCap=PenLineCap.Round;
#else
        shape.StrokeJoin=PenLineJoin.Round;shape.StrokeLineCap=PenLineCap.Round;
#endif
        return shape;
    }
    internal static Element FileIcon(string name,bool folder=false,bool open=false)
    {
        var icon=new Grid{Width=16,Height=16};
        if(folder&&open)
        {
            icon.Children.Add(Shape("M1.5,3.5 H6 L7.5,5 H13.5 V7.5 H1.5 Z",Tone("#E2A93B"),Tone("#B9832A")));
            icon.Children.Add(Shape("M1.5,13.5 L3.6,7.5 H15.3 L13.2,13.5 Z",Tone("#F5CD6A"),Tone("#B9832A")));
        }
        else if(folder)
        {
            icon.Children.Add(Shape("M1.5,3.5 H6 L7.5,5 H14.5 V13.5 H1.5 Z",Tone("#F0BE52"),Tone("#B9832A")));
            icon.Children.Add(Shape("M1.5,6.5 H14.5",null,Tone("#B9832A"),.9));
        }
        else
        {
            string tone=FileTone(name);
            icon.Children.Add(Shape("M3.5,1.5 H9.5 L13,5 V14.5 H3.5 Z",Tone(tone,34),Tone(tone)));
            icon.Children.Add(Shape("M9.5,1.5 V5 H13",null,Tone(tone)));
            icon.Children.Add(Shape("M5.5,8.5 H11 M5.5,11.5 H9.5",null,Tone(tone),1.2));
        }
        return icon;
    }
    // A folder row: the chevron, then the folder. Files leave the chevron's place empty, so names line up.
    Element TreeIcon(string name,bool folder,bool open)
    {
        var line=new StackPanel{Orientation=Orientation.Horizontal};
        var chevron=Label(folder?(open?"▾":"▸"):"");chevron.Width=12;chevron.Margin=new Thickness(0);chevron.FontSize=10;
        chevron.VerticalAlignment=VerticalAlignment.Center;chevron.TextAlignment=TextAlignment.Center;
        line.Children.Add(chevron);line.Children.Add(FileIcon(name,folder,open));
        return line;
    }
    // A search field with a magnifier and a hint while it is empty. The text starts after the magnifier.
    Element SearchBox(TextBox search,string hint)
    {
        search.Margin=new Thickness(0,4,0,6);
        var lens=Shape("M6.5,2 A4.5,4.5 0 1 0 6.51,2 Z M9.8,9.8 L13.5,13.5",null,(SolidColorBrush)color("Muted"),1.4);
        lens.Width=lens.Height=16;lens.IsHitTestVisible=false;lens.VerticalAlignment=VerticalAlignment.Center;
#if WINDOWS
        search.Padding=new Thickness(22,0,2,0);search.VerticalContentAlignment=VerticalAlignment.Center;
        var box=new Grid();box.Children.Add(search);
        lens.HorizontalAlignment=HorizontalAlignment.Left;lens.Margin=new Thickness(10,4,0,6);box.Children.Add(lens);
        var text=Label(hint);text.IsHitTestVisible=false;text.VerticalAlignment=VerticalAlignment.Center;text.Margin=new Thickness(31,4,8,6);
        box.Children.Add(text);
        search.TextChanged+=(_,_)=>Show(text,search.Text=="");
        return box;
#else
        lens.Margin=new Thickness(8,0,2,0);
        search.InnerLeftContent=lens;search.Watermark=hint;
        return search;
#endif
    }
    static ScrollViewer Scroller(Element content,double height)=>new(){Content=content,Height=height,
        VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
    // Typing must not send a request per key. Only the latest pause triggers the search.
    static Action Debounce(Func<Task> run,int delay=320)
    {
        int turn=0;
        return async ()=>{
            int mine=++turn;
            await Task.Delay(delay);
            if(mine==turn)await run();
        };
    }
    static bool Expected(Exception ex)=>ex is IOException or InvalidOperationException or TaskCanceledException or
        System.Net.Http.HttpRequestException or ArgumentException;

    // ---- Source code ----

    // Files bound from this pane, newest first. Together with the code already bound on the map they form «Недавние».
    readonly List<string> recentCode=[];
    static string Fragments(int n)=>n+" "+(n%10==1&&n%100!=11?"фрагмент":n%10 is >=2 and <=4&&(n%100<12||n%100>14)?"фрагмента":"фрагментов");
    static string LineCount(int n)=>n+" "+(n%10==1&&n%100!=11?"строка":n%10 is >=2 and <=4&&(n%100<12||n%100>14)?"строки":"строк");
    static string Lines(int first,int last)=>first==last?"строку "+first:"строки "+first+"–"+last;
    static string FragmentName(MapBinding b)=>b.Target[(b.Target.LastIndexOf('/')+1)..]+(b.First==0?"":":"+b.First+(b.Last>b.First?"–"+b.Last:""));
    static double WidthOf(Element e)=>
#if WINDOWS
        e.ActualWidth;
#else
        e.Bounds.Width;
#endif
    static double HeightOf(Element e)=>
#if WINDOWS
        e.ActualHeight;
#else
        e.Bounds.Height;
#endif

    // Quick Open on the left, the file with line numbers on the right. Lines are chosen like on GitHub: a click,
    // Shift+click or a drag. Fragments collect at the bottom and are bound together in one edit.
    internal void CodePicker(int node,MapBinding? replace=null)
    {
        if(Blocked||Links==null||!Scene.Writable)return;
        if(!Links.Files)
        {
            Sheet("Исходный код",400).Children.Add(Label("На этом устройстве нет права чтения файлов проекта. Его выдаёт владелец компьютера в настройках подключения.","Error"));
            return;
        }
        bool narrow=Scene.ViewWidth<660;
        string topic=Scene.Map.Nodes[node].Title.Short(48);
        var form=Sheet(replace==null?"Привязать код к узлу «"+topic+"»":"Указать фрагмент заново · «"+topic+"»",narrow?520:1000);
        var dialog=overlay;
        double height=Math.Clamp(Scene.ViewHeight-230,220,480);

        var search=Input("Поиск файла по имени","",120);
        var searchBox=SearchBox(search,"Найти файл по имени…   Ctrl+P");
        var tree=new StackPanel();
        var files=new StackPanel();files.Children.Add(searchBox);
        files.Children.Add(Scroller(tree,height-44));

        var folderLabel=Label("");folderLabel.TextWrapping=TextWrapping.NoWrap;folderLabel.TextTrimming=TextTrimming.CharacterEllipsis;
        var nameLabel=Label(replace==null?"Выберите файл слева":"Загрузка…","Ink",true);nameLabel.TextWrapping=TextWrapping.NoWrap;
        var infoLabel=Label("");infoLabel.TextWrapping=TextWrapping.NoWrap;
        var crumbs=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
        var crumbIcon=new Border{Width=16,Height=16,Margin=new Thickness(2,0,4,0),VerticalAlignment=VerticalAlignment.Center};
        crumbs.Children.Add(crumbIcon);crumbs.Children.Add(folderLabel);crumbs.Children.Add(nameLabel);crumbs.Children.Add(infoLabel);
        var jump=Input("Перейти к строкам, например 18–23","",24);
        jump.Width=120;jump.Margin=new Thickness(3,0,3,0);jump.MinHeight=27;Show(jump,false);
#if !WINDOWS
        jump.Watermark="18–23";
#endif
        Action? onJump=null,onWhole=null,onChip=null,onCommit=null;
        var jumpButton=Tool("Строки…","Перейти к строкам · Ctrl+G",()=>onJump?.Invoke());
        var addWhole=Tool("＋ Весь файл","Добавить весь файл в список фрагментов",()=>onWhole?.Invoke());
        Show(addWhole,false);Show(jumpButton,false);
        var head=Columns((crumbs,1),(jump,0),(jumpButton,0),(addWhole,0));
        head.Margin=new Thickness(0,0,0,4);

        var view=new CodeLinesView(color){Height=height-40};
        const string viewName="Содержимое файла. Щелчок выбирает строку, Shift+щелчок или протяжка — диапазон, Enter привязывает.";
#if WINDOWS
        System.Windows.Automation.AutomationProperties.SetName(view,viewName);
#else
        Avalonia.Automation.AutomationProperties.SetName(view,viewName);
#endif
        var chip=Tool("Строки","Добавить выбранные строки",()=>onChip?.Invoke(),true);
        chip.BorderBrush=color("Brand");chip.BorderThickness=new Thickness(1);
        var chipLayer=new Canvas{ClipToBounds=true};
        chipLayer.Children.Add(chip);Show(chip,false);
        var codeArea=new Grid();
        codeArea.Children.Add(view);codeArea.Children.Add(chipLayer);
        var frame=new Border{Child=codeArea,BorderBrush=color("Edge"),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(6),
            Margin=new Thickness(0,0,0,2),ClipToBounds=true};

        var preview=new StackPanel();
        if(narrow)preview.Children.Add(Tool("‹ Файлы","Вернуться к списку файлов",()=>{Show(files,true);Show(preview,false);}));
        preview.Children.Add(head);preview.Children.Add(frame);
        if(narrow){form.Children.Add(files);form.Children.Add(preview);Show(preview,false);}
        else
        {
            files.Width=290;files.Margin=new Thickness(0,0,12,0);
            form.Children.Add(Columns((files,0),(preview,1)));
        }

        var basketRow=new WrapPanel{VerticalAlignment=VerticalAlignment.Center};
        var cancel=Tool("Отмена","Закрыть без изменений",CloseOverlay);
        var primary=Tool("Привязать","Привязать выбранное к узлу",()=>onCommit?.Invoke(),true);
        primary.MinWidth=120;
#if WINDOWS
        primary.FontWeight=FontWeights.SemiBold;
#else
        primary.FontWeight=FontWeight.SemiBold;
#endif
        var footer=Columns((basketRow,1),(cancel,0),(primary,0));
        footer.Margin=new Thickness(0,8,0,0);
        var error=Label("","Error");
        form.Children.Add(footer);form.Children.Add(error);

        string path="",text="";
        bool binary=false;
        var basket=new List<MapBinding>();
        var loaded=new Dictionary<string,ProjectEntry[]>();
        var open=new HashSet<string>{""};
        ProjectEntry[]? hits=null;
        int request=0;

        void Remember(string file)
        {
            recentCode.Remove(file);recentCode.Insert(0,file);
            if(recentCode.Count>12)recentCode.RemoveAt(12);
        }
        string[] Recent()=>recentCode.Concat(Scene.State.Bindings().Where(x=>x.Binding.Kind=="code").Select(x=>x.Binding.Target))
            .Distinct().Take(6).ToArray();
        Button FileRow(string file,string detail,double indent,bool nested=false)
        {
            var row=ListRow(file[(file.LastIndexOf('/')+1)..],detail,()=>_=Select(file),indent,nested?TreeIcon(file,false,false):FileIcon(file));
            if(file==path)row.Background=color("Tint");
            return row;
        }
        void Draw()
        {
            tree.Children.Clear();
            if(hits!=null)
            {
                foreach(var hit in hits.Where(h=>!h.Directory))
                {
                    int cut=hit.Path.LastIndexOf('/');
                    tree.Children.Add(FileRow(hit.Path,cut<0?"":hit.Path[..cut],0));
                }
                if(tree.Children.Count==0)tree.Children.Add(Label("Файлы не найдены."));
                return;
            }
            var recent=Recent();
            if(recent.Length>0)
            {
                tree.Children.Add(Caption("Недавние"));
                foreach(var file in recent)
                {
                    int cut=file.LastIndexOf('/');
                    tree.Children.Add(FileRow(file,cut<0?"":file[..cut],0));
                }
                tree.Children.Add(Caption("Проект"));
            }
            void Add(string directory,int depth)
            {
                if(!loaded.TryGetValue(directory,out var entries))return;
                foreach(var entry in entries)
                {
                    string name=entry.Path[(entry.Path.LastIndexOf('/')+1)..];
                    if(entry.Directory)
                    {
                        bool expanded=open.Contains(entry.Path);
                        tree.Children.Add(ListRow(name,"",()=>_=Toggle(entry.Path),depth*14,TreeIcon(name,true,expanded)));
                        if(expanded)Add(entry.Path,depth+1);
                    }
                    else tree.Children.Add(FileRow(entry.Path,"",depth*14,true));
                }
                if(entries.Length==0)tree.Children.Add(Label("Пусто"));
            }
            Add("",0);
        }
        async Task Fetch(string directory)
        {
            if(loaded.ContainsKey(directory))return;
            loaded[directory]=(await LinkCall(new("folder",Text:directory))).Entries??[];
        }
        async Task Toggle(string directory)
        {
            try
            {
                if(!open.Remove(directory)){await Fetch(directory);open.Add(directory);}
                if(dialog==overlay)Draw();
            }
            catch(Exception ex) when(Expected(ex)){error.Text=ex.Message.Short(200);}
        }
        async Task Find()
        {
            int turn=++request;
            string query=search.Text?.Trim()??"";
            try
            {
                hits=query==""?null:(await LinkCall(new("folder",Text:"",Title:query))).Entries??[];
                if(turn==request&&dialog==overlay)Draw();
            }
            catch(Exception ex) when(Expected(ex)){if(turn==request)error.Text=ex.Message.Short(200);}
        }
        // Collected fragments and the node's own bindings of this file keep a faint mark in the gutter.
        void Mark()
        {
            view.Marked=[..basket.Concat(BindingsOf(node).Where(b=>b.Kind=="code"&&b.Id!=replace?.Id))
                .Where(b=>b.Target==path).Select(b=>(b.First,b.Last))];
            view.InvalidateVisual();
        }
        async Task Select(string file,int first=0,int last=0)
        {
            int turn=++request;
            error.Text="";nameLabel.Text="Загрузка "+file[(file.LastIndexOf('/')+1)..]+"…";folderLabel.Text=infoLabel.Text="";
            if(narrow){Show(files,false);Show(preview,true);}
            try
            {
                var reply=await LinkCall(new("read-file",Text:file));
                if(turn!=request||dialog!=overlay)return;
                path=file;
                int cut=file.LastIndexOf('/');
                folderLabel.Text=cut<0?"":file[..cut].Replace("/"," › ")+" › ";
                nameLabel.Text=file[(cut+1)..];crumbIcon.Child=FileIcon(file);
                binary=reply.Data!=null||reply.Live.Contains('\0');
                if(binary)
                {
                    text="";infoLabel.Text="  ·  двоичный файл";
                    view.ShowMessage("Двоичный файл. Его можно привязать только целиком.");
                }
                else
                {
                    text=reply.Live;
                    var rows=CodeAnchor.Split(text);
                    infoLabel.Text="  ·  "+LineCount(rows.Length);
                    view.Load(rows,file);
                    if(first>0)view.Select(first,last);
                }
                Show(jumpButton,!binary);Show(jump,false);
                Mark();Refresh();
                if(!narrow)Draw();
                view.Focus();
            }
            catch(Exception ex) when(Expected(ex)){if(turn==request){nameLabel.Text=file;error.Text=ex.Message.Short(200);}}
        }
        bool Chosen()=>path!=""&&!binary&&view.First>0;
        MapBinding Capture(bool whole)=>whole||binary?CodeAnchor.Capture(path,"",0,0):CodeAnchor.Capture(path,text,view.First,view.Last);
        void Add(bool whole)
        {
            error.Text="";
            if(path==""){error.Text="Сначала выберите файл.";return;}
            if(!whole&&!Chosen()){error.Text="Выделите строки или добавьте весь файл.";return;}
            MapBinding binding;
            try{binding=Capture(whole);}
            catch(IOException ex){error.Text=ex.Message;return;}
            if(basket.Any(b=>b.Same(binding))){error.Text="Этот фрагмент уже в списке.";return;}
            if(BindingsOf(node).Any(b=>b.Same(binding))){error.Text="Такая привязка уже есть на этом узле.";return;}
            if(BindingsOf(node).Length+basket.Count>=MapBinding.PerNode){error.Text=$"На узле может быть не больше {MapBinding.PerNode} привязок.";return;}
            basket.Add(binding);
            view.Clear();Mark();Refresh();view.Focus();
        }
        async Task Commit()
        {
            error.Text="";
            if(path==""&&basket.Count==0){error.Text="Сначала выберите файл.";return;}
            MapBinding? current=null;
            if(path!=""&&(Chosen()||basket.Count==0||replace!=null))
            {
                try{current=Capture(!Chosen());}
                catch(IOException ex){error.Text=ex.Message;return;}
            }
            if(replace!=null)
            {
                if(current!=null&&await Bind(node,current,replace,error))Remember(current.Target);
                return;
            }
            var items=basket.ToList();
            if(current!=null&&!items.Any(b=>b.Same(current)))items.Add(current);
            if(items.Count==1)
            {
                if(await Bind(node,items[0],null,error))Remember(items[0].Target);
                return;
            }
            var known=BindingsOf(node);
            if(items.FirstOrDefault(i=>known.Any(b=>b.Same(i))) is {} twice){error.Text="Уже привязано к узлу: "+FragmentName(twice)+".";return;}
            if(known.Length+items.Count>MapBinding.PerNode){error.Text=$"На узле может быть не больше {MapBinding.PerNode} привязок.";return;}
            if(editorBusy||Scene.Saving)return;
            editorBusy=true;
            try{await Scene.Edit(new("bind",node,Style:new(Details:new(Bindings:items.ToArray()))));}
            finally{editorBusy=false;}
            if(Scene.Error!=""){error.Text=Scene.Error;return;}
            foreach(var item in items)Remember(item.Target);
            CloseOverlay();
        }
        Element Chip(MapBinding binding)
        {
            var row=new StackPanel{Orientation=Orientation.Horizontal};
            var name=Tool(FragmentName(binding),"Показать фрагмент "+FragmentName(binding),()=>_=Select(binding.Target,binding.First,binding.Last));
            name.MinHeight=24;name.Padding=new Thickness(8,1,2,1);
            var remove=Tool("×","Убрать из списка "+FragmentName(binding),()=>{basket.Remove(binding);Mark();Refresh();});
            remove.MinHeight=remove.MinWidth=24;remove.Padding=new Thickness(2,0,6,1);remove.FontSize=13;
            row.Children.Add(name);row.Children.Add(remove);
            return new Border{Child=row,Background=color("Tint"),CornerRadius=new CornerRadius(12),Margin=new Thickness(2,2,4,2)};
        }
        void Refresh()
        {
            int first=view.First,last=view.Last;
            basketRow.Children.Clear();
            if(basket.Count>0)
            {
                var caption=Label("Фрагменты:");caption.VerticalAlignment=VerticalAlignment.Center;
                basketRow.Children.Add(caption);
                foreach(var binding in basket)basketRow.Children.Add(Chip(binding));
            }
            else basketRow.Children.Add(Label(path==""?"Выберите файл слева или найдите его по имени.":
                binary?"Двоичный файл привязывается целиком.":
                replace!=null?"Щёлкните строку, Shift+щелчок или протяжка выделяют диапазон. Ctrl+G — перейти к строкам.":
                "Щёлкните строку, Shift+щелчок или протяжка выделяют диапазон. Ctrl+G — перейти к строкам. Несколько фрагментов собирайте кнопкой «Добавить»."));
            string label;
            if(replace!=null)label=path==""?"Заменить фрагмент":Chosen()?"Заменить на "+Lines(first,last):"Заменить на весь файл";
            else if(basket.Count==0)label=path==""?"Привязать":Chosen()?"Привязать "+Lines(first,last):"Привязать весь файл";
            else
            {
                bool extra=Chosen()&&!basket.Any(b=>b.Target==path&&b.First==first&&b.Last==last);
                label="Привязать "+Fragments(basket.Count+(extra?1:0));
            }
            primary.Content=label;primary.IsEnabled=path!=""||basket.Count>0;
            chip.Content=(first==last?"Строка "+first:"Строки "+first+"–"+last)+(replace!=null?"  ·  Заменить":"  ·  Добавить");
            Show(addWhole,replace==null&&path!="");
            Place();
        }
        // The hint follows the selection: under its last line, or above its first line near the bottom edge.
        void Place()
        {
            double w=WidthOf(view),h=HeightOf(view);
            if(!Chosen()||w<1){Show(chip,false);return;}
            var (top,_)=view.LineBox(view.First);
            var (_,bottom)=view.LineBox(view.Last);
            if(bottom<0||top>h){Show(chip,false);return;}
            Show(chip,true);
            chip.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
            double cw=chip.DesiredSize.Width,ch=chip.DesiredSize.Height;
            double y=bottom+4;
            if(y+ch>h-12)y=top-ch-4;
            Canvas.SetTop(chip,Math.Clamp(y,4,Math.Max(4,h-ch-12)));
            Canvas.SetLeft(chip,Math.Max(8,w-cw-26));
        }
        void OpenJump()
        {
            if(path==""||binary)return;
            Show(jump,true);Show(jumpButton,false);
            jump.Text=view.First==0?"":view.First==view.Last?view.First.ToString():view.First+"–"+view.Last;
            jump.Focus();jump.SelectAll();
        }
        void CloseJump()
        {
            Show(jump,false);Show(jumpButton,path!=""&&!binary);view.Focus();
        }
        onJump=OpenJump;onWhole=()=>Add(true);onChip=()=>{if(replace!=null)_=Commit();else Add(false);};onCommit=()=>_=Commit();
        view.SelectionChanged+=Refresh;
        view.Scrolled+=Place;
        view.Commit=()=>_=Commit();
        codeArea.SizeChanged+=(_,_)=>Place();
        jump.KeyDown+=(_,e)=>{
            if(e.Key==Key.Escape){CloseJump();e.Handled=true;}
            else if(e.Key==Key.Enter)
            {
                e.Handled=true;
                var match=System.Text.RegularExpressions.Regex.Match(jump.Text??"",@"^\s*(\d+)\s*(?:[-–—:.,]+\s*(\d+))?\s*$");
                if(!match.Success||!int.TryParse(match.Groups[1].Value,out int a)||a<1||a>view.Count)
                {error.Text="Укажите строки от 1 до "+view.Count+", например 18–23.";return;}
                int b=match.Groups[2].Success&&int.TryParse(match.Groups[2].Value,out int end)?Math.Min(end,view.Count):a;
                error.Text="";
                view.Select(Math.Min(a,b),Math.Max(a,b));CloseJump();
            }
        };
        form.KeyDown+=(_,e)=>{
#if WINDOWS
            bool ctrl=Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
#else
            bool ctrl=(e.KeyModifiers&(KeyModifiers.Control|KeyModifiers.Meta))!=0;
#endif
            if(!ctrl)return;
            if(e.Key==Key.G){OpenJump();e.Handled=true;}
            else if(e.Key==Key.P){search.Focus();search.SelectAll();e.Handled=true;}
        };
        var find=Debounce(Find);
        search.TextChanged+=(_,_)=>find();
        Refresh();
        _=Start();
        async Task Start()
        {
            try
            {
                await Fetch("");
                if(dialog!=overlay)return;
                if(replace!=null)
                {
                    // Open the folders down to the bound file, so that its neighbours are at hand.
                    var parts=replace.Target.Split('/');
                    for(int i=1;i<parts.Length;i++)
                    {
                        string directory=string.Join('/',parts.Take(i));
                        try{await Fetch(directory);open.Add(directory);}catch(IOException){break;}
                    }
                    var state=Scene.LinkOf(replace.Id);
                    await Select(replace.Target,state is {First:>0}?state.First:replace.First,state is {First:>0}?state.Last:replace.Last);
                }
                else search.Focus();
                if(dialog==overlay)Draw();
            }
            catch(Exception ex) when(Expected(ex)){tree.Children.Add(Label(ex.Message.Short(200),"Error"));}
        }
    }

    async Task Reanchor(int node,MapBinding binding,int first,int last)
    {
        if(Blocked||Links==null)return;
        try
        {
            var reply=await LinkCall(new("read-file",Text:binding.Target));
            var moved=CodeAnchor.Capture(binding.Target,reply.Live,first,last,binding.Id);
            await Scene.Edit(new("rebind",node,Binding:moved));
            if(Scene.Error!="")throw new IOException(Scene.Error);
        }
        catch(Exception ex) when(Expected(ex)){Sheet("Исходный код",400).Children.Add(Label(ex.Message.Short(240),"Error"));}
    }

    // A fingerprint decides where the fragment is now. When it cannot, the user decides, never the program.
    async Task FollowCode(int node,MapBinding binding)
    {
        if(!Links!.Files)throw new IOException("На этом устройстве нет права чтения файлов проекта.");
        if(Links.OpenCode==null)throw new IOException("Просмотр файлов недоступен в этом окне.");
        Action? fix=Scene.Writable?()=>CodePicker(node,binding):null;
        var reply=await Links.Call(new("read-file",Text:binding.Target));
        if(reply.Error!="")
        {
            if(reply.Error.Contains("1 МБ")){Links.OpenCode(binding.Target,binding.First,binding.Last);return;}
            Broken(node,binding,binding.Target+"\nФайл удалён, переименован или недоступен.",fix);return;
        }
        if(binding.First==0||reply.Data!=null){Links.OpenCode(binding.Target,0,0);return;}
        var place=CodeAnchor.Locate(binding,reply.Live);
        if(place.State is "exact" or "moved"){Links.OpenCode(binding.Target,place.First,place.Last);return;}
        bool unsure=place.State=="ambiguous";
        var form=Sheet(unsure?"Фрагмент найден в нескольких местах":"Фрагмент изменён",500);
        form.Children.Add(Label(binding.Target+" · строки "+binding.Lines,"Ink",true));
        form.Children.Add(Label(unsure?"Одинаковый текст встречается в файле несколько раз (найдено: "+place.Found+"). Выберите нужное место."+
                (place.Found>place.Candidates.Length?" В списке "+place.Candidates.Length+" из них: сначала с совпадающим окружением и ближе к прежнему месту.":""):
            place.Candidates.Length>0?"Текст фрагмента изменился. Ниже — место между прежними соседними строками.":
            "Текст фрагмента изменился, и найти его по окружению не удалось."));
        var rows=new StackPanel();
        foreach(var candidate in place.Candidates)
            rows.Children.Add(ListRow("Строки "+candidate.First+"–"+candidate.Last,candidate.Preview,()=>{
                CloseOverlay();
                Links.OpenCode(binding.Target,candidate.First,candidate.Last);
                if(Scene.Writable)_=Reanchor(node,binding,candidate.First,candidate.Last);
            }));
        if(rows.Children.Count>0)form.Children.Add(new ScrollViewer{Content=rows,MaxHeight=260,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        if(rows.Children.Count>0&&Scene.Writable)form.Children.Add(Label("Выбранное место будет запомнено в привязке."));
        var actions=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
        actions.Children.Add(Tool("Открыть файл","Открыть файл без перехода к строкам",()=>{CloseOverlay();Links.OpenCode(binding.Target,0,0);}));
        if(fix!=null)actions.Children.Add(Tool("Указать фрагмент заново…","Выбрать строки в файле",fix,true));
        actions.Children.Add(Tool("Закрыть","Закрыть",CloseOverlay));
        form.Children.Add(actions);
    }

    // ---- Cards of picker lists ----

    static string Ago(DateTimeOffset at)
    {
        var span=DateTimeOffset.Now-at;
        if(span.TotalMinutes<1)return "только что";
        if(span.TotalHours<1)return (int)span.TotalMinutes+" мин назад";
        if(span.TotalDays<1)return (int)span.TotalHours+" ч назад";
        if(at.LocalDateTime.Date==DateTime.Today.AddDays(-1))return "вчера";
        if(span.TotalDays<7)return (int)Math.Ceiling(span.TotalDays)+" дн. назад";
        return at.LocalDateTime.ToString("dd.MM.yyyy");
    }
    static string Ago(DateTime at)=>at==default?"":Ago(new DateTimeOffset(at.Kind==DateTimeKind.Unspecified?DateTime.SpecifyKind(at,DateTimeKind.Utc):at));
    static readonly FontFamily monoFont=new(OperatingSystem.IsWindows()?"Cascadia Mono, Consolas":"Cascadia Mono, Menlo, DejaVu Sans Mono, monospace");
    // A small rounded label: a status, the current branch, a short hash.
    Border Pill(string text,string? tone=null,bool mono=false)
    {
        var label=new TextBlock{Text=text,FontSize=mono?11.5:10.5,TextWrapping=TextWrapping.NoWrap,
            Foreground=tone==null?color("Muted"):Tone(tone),VerticalAlignment=VerticalAlignment.Center};
        if(mono)label.FontFamily=monoFont;
#if WINDOWS
        else label.FontWeight=FontWeights.SemiBold;
#else
        else label.FontWeight=FontWeight.SemiBold;
#endif
        return new Border{Child=label,Background=tone==null?color("Code"):Tone(tone,34),CornerRadius=new CornerRadius(4),
            Padding=new Thickness(5,0,5,1),Margin=new Thickness(0,0,6,0),VerticalAlignment=VerticalAlignment.Center};
    }
    TextBlock CardText(string text,string tone="Ink",bool strong=false,double size=12.5)
    {
        var label=Label(text,tone,strong);label.Margin=new Thickness(0,0,6,0);label.FontSize=size;
        label.TextWrapping=TextWrapping.NoWrap;label.TextTrimming=TextTrimming.CharacterEllipsis;label.VerticalAlignment=VerticalAlignment.Center;
        return label;
    }
    TextBlock CardTitle(string text,int lines=2)
    {
        var title=Label(text.ReplaceLineEndings(" "),"Ink");title.FontSize=13;title.Margin=new Thickness(0,3,0,0);
        title.TextTrimming=TextTrimming.CharacterEllipsis;
        if(lines==1)title.TextWrapping=TextWrapping.NoWrap;
#if WINDOWS
        else title.MaxHeight=19*lines;
#else
        else title.MaxLines=lines;
#endif
        return title;
    }
    // One entry of a picker: an icon, a head line with badges and grey details on the right, then an optional second line.
    // A taken entry stays visible, dimmed and marked, so the user sees why it cannot be chosen.
    Button CardRow(Element icon,IEnumerable<Element> head,string meta,Element? second,string name,bool taken,Action pick)
    {
        var grid=new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        icon.VerticalAlignment=VerticalAlignment.Top;icon.Margin=new Thickness(0,2,9,0);
        grid.Children.Add(icon);
        var body=new StackPanel();SetColumn(body,1);grid.Children.Add(body);
        var top=new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        top.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
        var line=new StackPanel{Orientation=Orientation.Horizontal,ClipToBounds=true};
        foreach(var item in head)line.Children.Add(item);
        if(taken)line.Children.Add(CardText("✓ уже привязана","Brand",false,11.5));
        top.Children.Add(line);
        if(meta!="")
        {
            var right=CardText(meta,"Muted",false,11.5);right.Margin=new Thickness(10,0,0,0);
            SetColumn(right,1);top.Children.Add(right);
        }
        body.Children.Add(top);
        if(second!=null)body.Children.Add(second);
        var row=Tool("",name+(taken?"  ·  уже привязана":""),pick);
        row.Content=grid;row.HorizontalAlignment=HorizontalAlignment.Stretch;row.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        row.Padding=new Thickness(10,7,10,7);row.Margin=new Thickness(0,1,6,1);row.IsEnabled=!taken;
        // The card shows everything already; a tooltip would only cover the next entries.
#if WINDOWS
        row.ToolTip=null;
#else
        ToolTip.SetTip(row,null);
#endif
        return row;
    }
    TextBlock Caption(string title)
    {
        var caption=Label(title.ToUpperInvariant(),"Muted",true);caption.FontSize=10.5;caption.Margin=new Thickness(4,8,3,2);
        return caption;
    }
    // Git icons in the colours of their kind: a branch, a remote branch, a tag, a commit, a repository.
    static Element GitIcon(string kind)
    {
        var icon=new Grid{Width=16,Height=16};
        string tone=kind switch{"branch"=>"#12A594","remote"=>"#7C8A96","tag"=>"#C29100","commit"=>"#8E4EC6",_=>"#F76B15"};
        var ink=Tone(tone);
        switch(kind)
        {
            case "branch" or "remote":
                icon.Children.Add(Shape("M5,4.5 V11.5 M5,10 C5,7.5 11,8.5 11,5.5",null,ink,1.4));
                icon.Children.Add(Shape("M3.4,3.2 A1.6,1.6 0 1 0 6.6,3.2 A1.6,1.6 0 1 0 3.4,3.2 Z M3.4,12.8 A1.6,1.6 0 1 0 6.6,12.8 A1.6,1.6 0 1 0 3.4,12.8 Z M9.4,4 A1.6,1.6 0 1 0 12.6,4 A1.6,1.6 0 1 0 9.4,4 Z",Tone(tone,60),ink,1.2));
                break;
            case "tag":
                icon.Children.Add(Shape("M2.5,2.5 H8 L13.5,8 L8,13.5 L2.5,8 Z",Tone(tone,40),ink,1.2));
                icon.Children.Add(Shape("M4.6,5.2 A0.9,0.9 0 1 0 6.4,5.2 A0.9,0.9 0 1 0 4.6,5.2 Z",ink,null));
                break;
            case "commit":
                icon.Children.Add(Shape("M1.5,8 H4.8 M11.2,8 H14.5",null,ink,1.4));
                icon.Children.Add(Shape("M4.8,8 A3.2,3.2 0 1 0 11.2,8 A3.2,3.2 0 1 0 4.8,8 Z",Tone(tone,40),ink,1.4));
                break;
            default:
                icon.Children.Add(Shape("M3.5,12 V3.5 A1,1 0 0 1 4.5,2.5 H12.5 V10.5 H5 A1.5,1.5 0 0 0 3.5,12 A1.5,1.5 0 0 0 5,13.5 H12.5 V10.5",Tone(tone,40),ink,1.2));
                break;
        }
        return icon;
    }
    // A segmented switch: one of a few buttons is active. The callback gets the index of the pressed one.
    StackPanel Segments(string[] titles,int active,Action<int> pick)
    {
        var line=new StackPanel{Orientation=Orientation.Horizontal};
        var buttons=new List<Button>();
        for(int i=0;i<titles.Length;i++)
        {
            int index=i;
            var b=Tool(titles[i],titles[i],()=>{
                for(int j=0;j<buttons.Count;j++){buttons[j].Background=j==index?color("Tint"):Brushes.Transparent;buttons[j].Foreground=color(j==index?"Brand":"Ink");}
                pick(index);
            },i==active);
            buttons.Add(b);line.Children.Add(b);
        }
        return line;
    }

    // ---- Git ----

    internal void GitPicker(int node,string kind,MapBinding? replace=null)
    {
        if(Blocked||Links==null||!Scene.Writable)return;
        string what=kind switch{"branch"=>"ветку","commit"=>"коммит","tag"=>"тег",_=>"репозиторий"};
        var form=Sheet("Привязать "+what+" Git к узлу «"+Scene.Map.Nodes[node].Title.Short(40)+"»",620);
        var dialog=overlay;
        var status=Label("Поиск репозиториев…");status.VerticalAlignment=VerticalAlignment.Center;status.Margin=new Thickness(0,3,3,3);
        var repoBox=new StackPanel();form.Children.Add(repoBox);
        var search=Input(kind=="commit"?"Хеш, текст сообщения или автор":"Поиск по названию","",200);
        var rows=new StackPanel();
        var error=Label("","Error");
        if(kind!="repo")form.Children.Add(SearchBox(search,kind switch{
            "commit"=>"Хеш, слова из сообщения или автор","tag"=>"Название тега, например v1.4",_=>"Название ветки, например develop или OKP-8233"}));
        int scope=0;
        Action<int>? onScope=null;
        Element side=kind=="branch"?Segments(["Все","Локальные","Удалённые"],0,i=>onScope?.Invoke(i)):new Border();
        var graphRow=new StackPanel{Orientation=Orientation.Horizontal};
        if(kind=="commit")side=graphRow;
        var bar=Columns((status,1),(side,0));bar.Margin=new Thickness(0,0,0,4);
        form.Children.Add(bar);
        form.Children.Add(Scroller(rows,Math.Clamp(Scene.ViewHeight-300,180,420)));
        form.Children.Add(error);
        RepoLink[] repos=[];
        RepoLink? repo=null;
        RefLink[] refs=[];
        int request=0;
        void Pick(MapBinding binding)=>_=Bind(node,binding,replace,error);
        bool Taken(string type,string target,string where)=>BindingsOf(node).Any(b=>b.Id!=replace?.Id&&b.Kind==type&&b.Target==target&&b.Repo==where);
        // The full graph of the window: branches, merges, details and the filter of the Git section.
        void OpenGraph()
        {
            if(repo==null||Links?.PickCommit==null)return;
            string title=Scene.Map.Nodes[node].Title;
            string caption=title.ReplaceLineEndings(" ").Short(40);
            var chosenRepo=repo.Id;
            if(!Links.PickCommit(chosenRepo,caption,async (hash,subject)=>{
                if((uint)node>=Scene.Map.Nodes.Count||Scene.Map.Nodes[node].Title!=title)return "Карта изменилась. Откройте выбор коммита заново.";
                var sink=Label("","Error");
                return await Bind(node,new(MapBinding.NewId(),"commit",hash,subject.ReplaceLineEndings(" ").Short(72),chosenRepo),replace,sink)?"":
                    sink.Text is {Length:>0} text?text:"Не удалось привязать коммит.";
            }))return;
            CloseOverlay();
        }
        Element HashLine(string hash,string subject)
        {
            var line=new Grid{Margin=new Thickness(0,3,0,0)};
            line.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            line.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            line.Children.Add(Pill(hash[..Math.Min(7,hash.Length)],null,true));
            var text=CardText(subject.ReplaceLineEndings(" "),"Muted");SetColumn(text,1);line.Children.Add(text);
            return line;
        }
        Button RefRow(RefLink item)
        {
            var probe=new MapBinding(MapBinding.NewId(),item.Kind,item.Name,Repo:repo!.Id);
            string name=probe.ShortTarget;
            var head=new List<Element>();
            int slash=item.Kind=="remote"?name.IndexOf('/'):-1;
            if(slash>0)head.Add(CardText(name[..(slash+1)],"Muted",false,13));
            var title=CardText(slash>0?name[(slash+1)..]:name,"Ink",true,13);
            if(slash>0)title.Margin=new Thickness(0,0,6,0);
            head.Add(title);
            if(item.Kind=="branch"&&repo.Branch!=""&&item.Name=="refs/heads/"+repo.Branch)head.Add(Pill("ТЕКУЩАЯ","#12A594"));
            return CardRow(GitIcon(item.Kind),head,Ago(item.At),item.Hash==""?null:HashLine(item.Hash,item.Subject),
                name+"  ·  "+item.Subject.Short(120),Taken(item.Kind,item.Name,repo.Id),()=>Pick(probe));
        }
        void DrawRefs()
        {
            rows.Children.Clear();
            string query=search.Text?.Trim()??"";
            bool current(RefLink r)=>r.Kind=="branch"&&repo!.Branch!=""&&r.Name=="refs/heads/"+repo.Branch;
            var shown=refs.Where(r=>(kind=="tag"?r.Kind=="tag":r.Kind!="tag")&&(kind!="branch"||scope==0||(scope==1)==(r.Kind=="branch"))&&
                r.Name.Contains(query,StringComparison.OrdinalIgnoreCase)).OrderByDescending(current).ThenByDescending(r=>r.At).Take(300).ToArray();
            foreach(var group in shown.GroupBy(r=>r.Kind).OrderBy(g=>g.Key=="branch"?0:1))
            {
                if(kind=="branch")rows.Children.Add(Caption((group.Key=="branch"?"Локальные":"Удалённые")+" · "+group.Count()));
                foreach(var item in group)rows.Children.Add(RefRow(item));
            }
            status.Text=shown.Length==0?(kind=="tag"?"Теги не найдены.":"Ветки не найдены."):
                kind=="tag"?"Теги · "+shown.Length:"Привязка не переключает рабочую копию.";
        }
        async Task Load()
        {
            int turn=++request;
            if(repo==null)return;
            rows.Children.Clear();error.Text="";
            try
            {
                if(kind=="repo")
                {
                    foreach(var item in repos)
                    {
                        var head=new List<Element>{CardText(item.Name,"Ink",true,13)};
                        if(item.Branch!="")head.Add(Pill(item.Branch,"#12A594"));
                        string id=item.Id==""?item.Name:"";
                        rows.Children.Add(CardRow(GitIcon("repo"),head,"",null,item.Name+(item.Branch==""?"":"  ·  "+item.Branch),
                            BindingsOf(node).Any(b=>b.Id!=replace?.Id&&b.Kind=="repo"&&b.Repo==item.Id&&b.Label==id),
                            ()=>Pick(new(MapBinding.NewId(),"repo","",id,item.Id))));
                    }
                    status.Text="Репозитории проекта · "+repos.Length;return;
                }
                status.Text="Загрузка…";
                if(kind=="commit")
                {
                    if(Links?.PickCommit!=null&&graphRow.Children.Count==0)
                        graphRow.Children.Add(Tool("Выбрать в графе коммитов…","Открыть граф коммитов этого репозитория и выбрать коммит в нём",()=>OpenGraph(),true));
                    var found=(await LinkCall(new("link-commits",Link:new(Repo:repo.Id,Text:search.Text?.Trim()??"")))).Revisions??[];
                    if(turn!=request||dialog!=overlay)return;
                    foreach(var c in found)
                    {
                        var head=new List<Element>{Pill(c.Hash[..Math.Min(7,c.Hash.Length)],null,true)};
                        foreach(var label in c.Labels.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries).Take(3))
                            head.Add(Pill(label.Replace("HEAD -> ","").Replace("tag: ",""),label.StartsWith("tag:")?"#C29100":"#12A594"));
                        rows.Children.Add(CardRow(GitIcon("commit"),head,string.Join("  ·  ",new[]{c.Author,Ago(c.At)}.Where(t=>t!="")),CardTitle(c.Subject),
                            c.Hash+"  "+c.Subject.Short(160),Taken("commit",c.Full,repo.Id),
                            ()=>Pick(new(MapBinding.NewId(),"commit",c.Full,c.Subject.ReplaceLineEndings(" ").Short(72),repo.Id))));
                    }
                    status.Text=found.Length==0?"Коммиты не найдены.":(search.Text?.Trim()==""?"Последние коммиты всех веток":"Найдено")+" · "+found.Length;
                    return;
                }
                refs=(await LinkCall(new("link-refs",Link:new(Repo:repo.Id)))).Link?.Refs??[];
                if(turn==request&&dialog==overlay)DrawRefs();
            }
            catch(Exception ex) when(Expected(ex)){if(turn==request){status.Text="";error.Text=ex.Message.Short(240);}}
        }
        onScope=i=>{scope=i;if(repo!=null)DrawRefs();};
        var find=Debounce(Load);
        search.TextChanged+=(_,_)=>{if(kind=="commit")find();else if(repo!=null)DrawRefs();};
        search.KeyDown+=(_,e)=>{
            if(e.Key==Key.Down&&rows.Children.OfType<Button>().FirstOrDefault(b=>b.IsEnabled) is {} first){e.Handled=true;first.Focus();}
        };
        _=Start();
        async Task Start()
        {
            try
            {
                repos=(await LinkCall(new("link-repos"))).Link?.Repos??[];
                if(dialog!=overlay)return;
                if(repos.Length==0){status.Text="В проекте не найдено репозиториев Git.";return;}
                repo=repos.FirstOrDefault(r=>r.Id==replace?.Repo)??repos[0];
                if(repos.Length>1&&kind!="repo")
                {
                    var choice=SelectValue("Репозиторий",repos.Select(r=>r.Name+(r.Branch==""?"":"  ·  "+r.Branch)).ToArray(),Array.IndexOf(repos,repo),_=>{});
                    choice.SelectionChanged+=(_,_)=>{
                        if(choice.SelectedIndex<0||repos[choice.SelectedIndex]==repo)return;
                        repo=repos[choice.SelectedIndex];_=Load();
                    };
                    repoBox.Children.Add(Columns((Label("Репозиторий"),0),(choice,1)));
                }
                await Load();
                if(kind!="repo")search.Focus();
            }
            catch(Exception ex) when(Expected(ex)){status.Text="";error.Text=ex.Message.Short(240);}
        }
    }

    // ---- Other maps of the project ----

    internal void MapPicker(int node,MapBinding? replace=null,bool sheets=false)
    {
        if(Blocked||Links==null||!Scene.Writable)return;
        sheets|=replace!=null&&sheetEditor?.Tabs.Any(t=>t.Id==replace.Target)==true;
        var form=Sheet(sheets?"Лист или задача":replace==null?"Привязать другую карту":"Исправить ссылку на карту",540);
        var dialog=overlay;
        form.Children.Add(Label("Узел: "+Scene.Map.Nodes[node].Title.Short(70)));
        var head=new WrapPanel();form.Children.Add(head);
        var search=Input("Поиск","",100);form.Children.Add(search);
#if !WINDOWS
        search.Watermark="Поиск по названию";
#endif
        var status=Label("Загрузка карт проекта…");form.Children.Add(status);
        var rows=new StackPanel();
        form.Children.Add(Scroller(rows,Math.Clamp(Scene.ViewHeight-300,160,360)));
        var error=Label("","Error");form.Children.Add(error);
        BoardInfo[] boards=[];
        Reply? opened=null;
        MapNode[] nodes=[];
        void Boards()
        {
            opened=null;head.Children.Clear();rows.Children.Clear();
            string query=search.Text?.Trim()??"";
            foreach(var board in boards.Where(b=>b.Title.Contains(query,StringComparison.OrdinalIgnoreCase)))
                rows.Children.Add(ListRow(board.Title,sheets?"Выбрать лист или узел":(board.Pinned?"Закреплена · ":"")+board.Updated.ToLocalTime().ToString("dd.MM.yyyy HH:mm"),()=>_=Open(board)));
            status.Text=boards.Length==0?"В проекте нет других карт.":rows.Children.Count==0?"Совпадений нет.":"Выберите карту";
        }
        void Nodes()
        {
            rows.Children.Clear();
            string query=search.Text?.Trim()??"";
            foreach(var n in nodes.Where(n=>(sheets||n.Id!=0)&&(n.Title.Contains(query,StringComparison.OrdinalIgnoreCase)||
                opened?.Map?.Styles.GetValueOrDefault(n.Id)?.Details?.Bindings?.Any(b=>b.Kind=="jira"&&b.Target.Contains(query,StringComparison.OrdinalIgnoreCase))==true)).Take(400))
                rows.Children.Add(ListRow(n.Title.ReplaceLineEndings(" ").Short(90),"",()=>_=PickNode(n),query==""?Math.Clamp(n.Depth-1,0,8)*14:0));
            status.Text=rows.Children.Count==0?"Узлы не найдены.":"Или выберите узел этой карты";
        }
        async Task Open(BoardInfo board)
        {
            try
            {
                error.Text="";status.Text="Загрузка карты…";
                var reply=await LinkCall(new("board-open",BoardId:board.Id));
                if(dialog!=overlay||reply.Board==null||reply.Map==null)return;
                opened=reply;
                var map=reply.Board.Build().Edited(reply.Map);
                var order=new List<MapNode>();
                void Visit(int id)
                {
                    if(map.Nodes[id].Omitted)return;
                    order.Add(map.Nodes[id]);
                    foreach(int child in map.Nodes[id].Children)Visit(child);
                }
                Visit(0);nodes=order.ToArray();
                head.Children.Clear();
                head.Children.Add(Tool(sheets?"‹ Листы":"‹ Карты","Вернуться к списку",()=>{search.Text="";Boards();}));
                head.Children.Add(Tool((sheets?"Весь лист «":"Вся карта «")+board.Title.Short(30)+"»","Привязать целиком",
                    ()=>_=Bind(node,new(MapBinding.NewId(),"map",board.Id,board.Title),replace,error),true));
                search.Text="";Nodes();
            }
            catch(Exception ex) when(Expected(ex)){error.Text=ex.Message.Short(240);Boards();}
        }
        async Task PickNode(MapNode target)
        {
            if(opened?.Board is not {} view||opened.Map is not {} state||editorBusy)return;
            try
            {
                error.Text="";
                string anchor=state.Styles.GetValueOrDefault(target.Id)?.Details?.Anchor??"";
                if(anchor=="")
                {
                    // The target node gets a permanent address. Its number would change with the structure.
                    anchor=MapBinding.NewId();
                    var saved=await LinkCall(new("board-edit",BoardId:view.Info.Id,Map:new("anchor",target.Id,Label:anchor,Expected:state.Revision),
                        Text:view.Stamp,Version:view.Info.Version));
                    if(saved.Board!=null)Links!.Touched?.Invoke(saved.Board.Info);
                    opened=null;
                }
                if(dialog!=overlay)return;
                await Bind(node,new(MapBinding.NewId(),"map",view.Info.Id,target.Title.ReplaceLineEndings(" ").Short(80),Node:anchor),replace,error);
            }
            catch(Exception ex) when(Expected(ex)){error.Text=ex.Message.Short(240);}
        }
        search.TextChanged+=(_,_)=>{if(opened==null)Boards();else Nodes();};
        _=Start();
        async Task Start()
        {
            try
            {
                boards=sheets&&sheetEditor?.Info is {} home?
                    sheetEditor.Tabs.Where(t=>!t.Deleted&&t.Id!=Links!.Board).Select(t=>home with{Id=t.Id,Title=t.Title}).ToArray():
                    ((await LinkCall(new("board-list"))).Boards??[]).Where(b=>b.Id!=(sheetEditor?.Info?.Id??Links!.Board)).ToArray();
                if(dialog==overlay){Boards();search.Focus();}
            }
            catch(Exception ex) when(Expected(ex)){status.Text="";error.Text=ex.Message.Short(240);}
        }
    }

    void BranchSheet(int node)
    {
        if(Blocked||Links?.Branch==null||!Scene.Writable||node==0)return;
        var form=Sheet("Создать карту из ветви",420);
        var source=Scene.Map.Nodes[node];
        form.Children.Add(Label("Ветвь «"+source.Title.Short(60)+"» будет скопирована в новую карту проекта вместе с привязками. Узел получит ссылку на неё."));
        var title=Input("Название новой карты",source.Title.ReplaceLineEndings(" ").Short(100).Trim(),100);
        form.Children.Add(title);
        var error=Label("","Error");form.Children.Add(error);
        async Task Create()
        {
            if(editorBusy)return;
            string name=title.Text?.Trim()??"";
            if(name==""||name.Any(char.IsControl)){error.Text="Введите название карты.";return;}
            var children=source.Children.Where(c=>!Scene.Map.Nodes[c].Omitted).ToArray();
            BoardInfo info;
            editorBusy=true;
            try
            {
                var piece=Scene.Map.CopyBranches(Scene.State,children.Length>0?children:[node]);
                info=await Links.Branch(name,piece);
            }
            catch(Exception ex) when(Expected(ex)){error.Text=ex.Message.Short(240);return;}
            finally{editorBusy=false;}
            var binding=new MapBinding(MapBinding.NewId(),"map",info.Id,info.Title);
            if(await Bind(node,binding,null,error))_=Follow(node,binding);
            else error.Text="Карта «"+info.Title+"» создана, но ссылку добавить не удалось: "+error.Text;
        }
        var row=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
        row.Children.Add(Tool("Отмена","Не создавать карту",CloseOverlay));
        row.Children.Add(Tool("Создать","Создать карту из ветви",()=>_=Create(),true));
        form.Children.Add(row);
        title.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;_=Create();}};
        title.Focus();title.SelectAll();
    }
}

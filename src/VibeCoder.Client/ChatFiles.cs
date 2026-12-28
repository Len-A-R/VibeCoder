using System.Net;
using System.Text;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using VibeCoder.Runtime;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    readonly Dictionary<(IWorkspace Service,string Id),List<byte[]>> attachments=[];
    readonly Dictionary<string,Bitmap> thumbnails=[];
    readonly SemaphoreSlim loading=new(2);
    readonly Border gallery=new(){IsVisible=false,Background=BackgroundColor,Padding=new Thickness(10)};
    int galleryRevision;
    static bool Picture(Material file)=>file.Format is "png" or "jpg" or "gif" or "webp";
    static Bitmap Thumbnail(byte[] data)=>Bitmap.DecodeToWidth(new MemoryStream(data),160);
    void CloseGallery()
    {
        galleryRevision++;gallery.IsVisible=false;gallery.Child=null;
    }
    void ForgetFiles(IWorkspace connection)
    {
        foreach(var key in attachments.Keys.Where(k=>k.Service==connection).ToArray())attachments.Remove(key);
        ClearThumbnails();
    }
    void ClearThumbnails()
    {
        CloseGallery();
        foreach(var item in thumbnails.Values)item.Dispose();
        thumbnails.Clear();
    }
    Action<bool>? arrangeComposer;
    Control Attach(List<byte[]> files,TextBox editor,TextBlock status,Button send)
    {
        var strip=Row();strip.Spacing=6;
        void Draw()
        {
            strip.Children.Clear();
            foreach(var data in files)
            {
                var image=new Image{Source=Thumbnail(data),Width=40,Height=37};
                var remove=Click(Row(image,Text("×")),()=>{files.Remove(data);Draw();});
                remove.Padding=new Thickness(4);ToolTip.SetTip(remove,"Удалить изображение");
                strip.Children.Add(remove);
            }
            strip.IsVisible=files.Count>0;
            if(wasBusy&&message==editor)UpdateSendButton(files.Count>0);
        }
        void Add(byte[] data)
        {
            if(files.Count>=4||files.Sum(f=>f.Length)+data.Length>Materials.Limit)
                throw new IOException("До четырёх изображений общим размером до 8 МБ.");
            if(Materials.ImageFormat(data)==null)throw new IOException("Поддерживаются PNG, JPEG, GIF и WebP.");
            using var check=Thumbnail(data);
            files.Add(data);Draw();
        }
        async Task Pick()
        {
            var top=TopLevel.GetTopLevel(this);
            if(top==null)return;
            var picked=await top.StorageProvider.OpenFilePickerAsync(new(){Title="Добавить изображения",AllowMultiple=true,
                FileTypeFilter=[FilePickerFileTypes.ImageAll]});
            foreach(var item in picked)
            {
                await using var stream=await item.OpenReadAsync();
                using var buffer=new MemoryStream();
                var block=new byte[65536];
                while(await stream.ReadAsync(block) is int n&&n>0)
                {
                    if(buffer.Length+n>Materials.Limit)throw new IOException("Размер изображения превышает 8 МБ.");
                    buffer.Write(block,0,n);
                }
                Add(buffer.ToArray());
            }
        }
        async Task Paste()
        {
            if(TopLevel.GetTopLevel(this)?.Clipboard is not {} clipboard)return;
            using var bitmap=await clipboard.TryGetBitmapAsync();
            if(bitmap==null){Notice("В буфере обмена нет изображения.",true);return;}
            using var bytes=new MemoryStream();bitmap.Save(bytes);Add(bytes.ToArray());
        }
        Draw();
        var pick=ToolButton(Glyph(11,Ink),"Добавить изображения",()=>_=Run(Pick));ToolTip.SetTip(pick,"Добавить изображения");
        var pasteIcon=new Avalonia.Controls.Shapes.Path{Width=17,Height=17,Stroke=Ink,StrokeThickness=1.5,Stretch=Stretch.Uniform,
            Data=Geometry.Parse("M5 6H2V22H20V6H17M7 3H15V8H7ZM5 19L10 13L14 17L16 15L19 19")};
        var paste=ToolButton(pasteIcon,"Из буфера",()=>_=Run(Paste));ToolTip.SetTip(paste,"Вставить изображение из буфера обмена");
        var tools=Formatting(editor,singleRow:true);tools.IsVisible=false;
        var style=ToolButton(Text("Aa",13,Ink,true),"Форматирование",()=>tools.IsVisible=!tools.IsVisible);
        var actions=Columns("Auto,Auto,Auto,Auto,*,Auto",style,pick,paste,ResearchButton(editor),status,send);actions.ColumnSpacing=3;
        var selected=new ScrollViewer{Content=strip,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};
        editor.BorderThickness=new Thickness(0);editor.Background=Brushes.Transparent;editor.Padding=new Thickness(6,5);
        var line=new Grid();
        line.Children.Add(editor);line.Children.Add(actions);
        var composer=Stack(selected,tools,line);composer.Spacing=3;
        var frame=Frame(Box(composer,Paper,9));
        arrangeComposer=shortView=>{
            line.ColumnDefinitions=new ColumnDefinitions(shortView?"*,Auto":"*");
            line.RowDefinitions=new RowDefinitions(shortView?"Auto":"Auto,Auto");
            Grid.SetRow(actions,shortView?0:1);Grid.SetColumn(actions,shortView?1:0);
            status.IsVisible=!shortView;
            editor.MinHeight=shortView?35:67;editor.MaxHeight=shortView?60:144;
            frame.Padding=new Thickness(shortView?3:9);
        };
        arrangeComposer(compact&&surface.Bounds.Height<300);
        return frame;
    }
    void AddMaterials(StackPanel entry,string id,Material[] files,Material[] all,int view)
    {
        var group=new WrapPanel();
        foreach(var file in files)group.Children.Add(MaterialButton(id,file,all,view,false));
        entry.Children.Add(group);
    }

    Button MaterialButton(string id,Material file,Material[] all,int view,bool inline)
    {
        void Show()=>OpenMaterial(id,all,Array.IndexOf(all,file));
        var open=Click(Single(file.Name,13,Accent),Show);
        async Task<byte[]> ContentBytes()=>(await Call(new("material",Id:id,Text:file.Key)))?.Data??
            throw new IOException("Материал недоступен.");
        var menu=LinkMenu(open);
        LinkItem(menu,Picture(file)?"Открыть изображение":"Открыть материал",()=>{Show();return Task.CompletedTask;});
        LinkItem(menu,"Сохранить как…",async ()=>await SaveLink(file.Name,await ContentBytes()));
        var copies=LinkCopies(menu);
        if(!Picture(file))LinkItem(copies,"Содержимое",async ()=>await CopyLink(Encoding.UTF8.GetString(await ContentBytes())));
        LinkItem(copies,"Имя",()=>CopyLink(file.Name));
        open.Margin=new Thickness(0,4,6,0);open.MaxWidth=inline?760:240;
        if(inline)
        {
            open.HorizontalAlignment=HorizontalAlignment.Left;
            open.Padding=new Thickness(2);ToolTip.SetTip(open,file.Name);
        }
        if(Picture(file))
        {
            async Task Load()
            {
                string key=inline?"preview/"+file.Key:file.Key;
                await loading.WaitAsync();
                try
                {
                    if(disposed||view!=revision||open.Parent==null)return;
                    if(!thumbnails.TryGetValue(key,out var bitmap))
                    {
                        var result=await Call(new("material",Id:id,Text:file.Key));
                        if(view!=revision||result?.Data==null)return;
                        bitmap=inline?Bitmap.DecodeToWidth(new MemoryStream(result.Data),1024):Thumbnail(result.Data);
                        if(thumbnails.Count<(inline?18:48))thumbnails[key]=bitmap;
                        else open.Unloaded+=(_,_)=>bitmap.Dispose();
                    }
                    open.Content=new Image{Source=bitmap,Stretch=Stretch.Uniform,MaxWidth=inline?740:150,MaxHeight=inline?380:108};
                }
                finally{loading.Release();}
            }
            open.Loaded+=(_,_)=>_=Run(Load);
        }
        return open;
    }
    void OpenMaterial(string id,Material[] all,int index)
    {
        if(index<0||index>=all.Length)return;
        var file=all[index];
        int view=++galleryRevision;
        var left=Click("‹",()=>OpenMaterial(id,all,index-1));left.IsEnabled=index>0;
        var right=Click("›",()=>OpenMaterial(id,all,index+1));right.IsEnabled=index+1<all.Length;
        var controls=Row(left,Text($"{index+1} / {all.Length}",12,Muted),right);
        var content=new Border{Child=Text("Загрузка…",14,Muted)};
        var tools=Row();
        gallery.Child=Rows("Auto,*,Auto",Columns("*,Auto",Single(file.Name,15,Ink,true),Click("Закрыть",CloseGallery)),
            content,Columns("Auto,*,Auto",controls,new Border(),tools));
        gallery.IsVisible=true;
        _=Run(async ()=>{
            var result=await Call(new("material",Id:id,Text:file.Key));
            if(view!=galleryRevision)return;
            if(result?.Data is not {} data){content.Child=Text("Не удалось открыть материал.",14,Warn);return;}
            if(Picture(file))
            {
                var bitmap=new Bitmap(new MemoryStream(data));
                var image=new Image{Source=bitmap,Stretch=Stretch.Uniform};
                var viewport=new ScrollViewer{Content=image,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,
                    VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
                double scale=1;
                void Zoom(double factor)
                {
                    scale=Math.Clamp(scale*factor,1,6);
                    image.Width=Math.Max(1,content.Bounds.Width*scale-12);
                    image.Height=Math.Max(1,content.Bounds.Height*scale-12);
                }
                content.Child=viewport;
                viewport.SizeChanged+=(_,_)=>Zoom(1);
                tools.Children.Add(Click("−",()=>Zoom(1/1.35)));tools.Children.Add(Click("+",()=>Zoom(1.35)));
            }
            else
            {
                var source=Encoding.UTF8.GetString(data);
                content.Child=Scroll(Snippet(source,file.Format));
                if(file.Format is "html" or "svg" or "mermaid" or "chart"&&PortableApp.Preview is {} show)
                    tools.Children.Add(Click("Открыть",()=>_=Run(async ()=>{
                        try{await show(await Task.Run(()=>PreviewPage(file.Format,source)));}
                        catch(Exception ex){content.Child=Scroll(Stack(Text(ex.Message,14,Warn),Snippet(source,file.Format)));}
                    }),true));
            }
        });
    }
    internal static string PreviewPage(string format,string source)
    {
        // Only the inner, opaque-origin frame may run scripts. Source is never inserted into the host document.
        var body=format=="html"?ResultVariants.Preview(source):source;
        if(format is "chart" or "mermaid")
        {
            var name=format=="chart"?"chart-4.6.3.js":"mermaid-12.4.1.js";
            using var stream=typeof(WorkspaceView).Assembly.GetManifestResourceStream("VibeCoder.Plot."+name)!;
            using var reader=new StreamReader(stream);
            var script=reader.ReadToEnd().Replace("</script","<\\/script",StringComparison.OrdinalIgnoreCase);
            var input=JsonSerializer.Serialize(source);
            body="<script>"+script+"</script>"+(format=="chart"?
                "<canvas id=\"plot\"></canvas><script>new Chart(document.getElementById('plot'),JSON.parse("+input+"))</script>":
                "<pre class=\"mermaid\"></pre><script>document.querySelector('pre').textContent="+input+
                ";mermaid.initialize({securityLevel:'strict',startOnLoad:true})</script>");
        }
        const string csp="default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; img-src data: blob:; "+
            "font-src data:; media-src data: blob:; form-action 'none'; base-uri 'none'; frame-src about:; connect-src 'none'";
        return "<!doctype html><meta charset=utf-8><meta name=viewport content=\"width=device-width, initial-scale=1\">"+
            "<meta http-equiv=\"Content-Security-Policy\" content=\""+csp+"\">"+
            "<style>body{margin:0;background:white}iframe{border:0;width:100%;height:100%;position:absolute}</style>"+
            "<iframe sandbox=\"allow-scripts\" referrerpolicy=\"no-referrer\" srcdoc=\""+WebUtility.HtmlEncode(body)+"\"></iframe>";
    }
}

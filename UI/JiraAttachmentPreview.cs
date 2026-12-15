using System.Windows.Automation;
using System.Windows.Media.Imaging;

namespace VibeCoder;

internal sealed class JiraAttachmentPreview : Button
{
    readonly JiraAttachment file;
    readonly Func<JiraAttachment,CancellationToken,Task<byte[]?>> load;
    readonly CancellationToken lifetime;
    CancellationTokenSource? active;
    bool complete;

    internal BitmapSource? Thumbnail {get;private set;}
    internal Task Loading {get;private set;}=Task.CompletedTask;
    internal static string Extension(string name)
    {
        var ext=System.IO.Path.GetExtension(name).TrimStart('.').ToUpperInvariant();
        return ext.Length==0?"FILE":ext;
    }

    internal JiraAttachmentPreview(JiraAttachment file,bool previewable,CancellationToken lifetime,
        Func<JiraAttachment,CancellationToken,Task<byte[]?>> load,Action activate)
    {
        this.file=file;this.load=load;this.lifetime=lifetime;
        Style=(Style)Application.Current.FindResource(typeof(Button));
        VerticalAlignment=VerticalAlignment.Center;
        HorizontalContentAlignment=HorizontalAlignment.Stretch;
        Padding=new Thickness(1);Margin=new Thickness(0,0,13,0);
        ToolTip=(previewable?"Открыть ":"Сохранить ")+file.Name;
        AutomationProperties.SetName(this,(string)ToolTip);
        Click+=(_,_)=>activate();
        Resize(false);
        if(!file.IsImage){Content=DocumentIcon(file.Name);return;}
        Background=Paint("Paper");BorderBrush=Paint("Edge");
        var placeholder=Text("\uEB9F",22,"Muted");
        placeholder.HorizontalAlignment=HorizontalAlignment.Center;
        placeholder.FontFamily=new FontFamily("Segoe Fluent Icons");Content=placeholder;
        Loaded+=(_,_)=>Update();
        IsVisibleChanged+=(_,_)=>Update();
        Unloaded+=(_,_)=>Cancel();
    }

    internal void Resize(bool narrow)
    {
        Width=narrow?70:114;
        Height=narrow?54:68;
    }

    void Cancel()
    {
        var old=active;active=null;old?.Cancel();
    }
    void Update()
    {
        if(!IsLoaded||!IsVisible){Cancel();return;}
        if(active!=null||complete||lifetime.IsCancellationRequested)return;
        active=CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        active.CancelAfter(TimeSpan.FromSeconds(25));
        Loading=LoadAsync(active);
    }

    async Task LoadAsync(CancellationTokenSource request)
    {
        try
        {
            var bytes=await load(file,request.Token);
            if(bytes is {Length:>0})
            {
                var image=await Task.Run(()=>Decode(bytes),request.Token);
                if(active!=request||request.IsCancellationRequested)return;
                Thumbnail=image;
                var small=new Image{Source=image,Stretch=Stretch.Uniform,Margin=new Thickness(2)};
                RenderOptions.SetBitmapScalingMode(small,BitmapScalingMode.HighQuality);
                Content=small;
                ToolTip=new ToolTip{Content=new Image{Source=image,MaxWidth=260,MaxHeight=180,
                    Stretch=Stretch.Uniform,StretchDirection=StretchDirection.DownOnly},Padding=new Thickness(4)};
            }
        }
        catch(Exception ex) when(ex is not OutOfMemoryException)
        {
            // A missing thumbnail or an unsupported codec must not disable download.
            if(active==request)ToolTip="Миниатюра недоступна · "+file.Name;
        }
        finally
        {
            if(active==request)
            {
                active=null;complete=true;
                if(Thumbnail==null)Content=DocumentIcon(file.Name);
            }
            request.Dispose();
        }
    }

    internal static BitmapSource Decode(byte[] bytes)
    {
        using var stream=new MemoryStream(bytes,false);
        var frame=BitmapFrame.Create(stream,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.None);
        var w=frame.PixelWidth;var h=frame.PixelHeight;
        if(w<=0||h<=0||(long)w*h>80_000_000)throw new InvalidDataException("Недопустимый размер изображения.");
        stream.Position=0;
        var image=new BitmapImage();
        image.BeginInit();
        image.CacheOption=BitmapCacheOption.OnLoad;
        image.CreateOptions=BitmapCreateOptions.IgnoreColorProfile;
        if(w>=h)image.DecodePixelWidth=Math.Min(260,w);
        else image.DecodePixelHeight=Math.Min(180,h);
        image.StreamSource=stream;
        image.EndInit();image.Freeze();
        return image;
    }

    static FrameworkElement DocumentIcon(string name)
    {
        var ext=Extension(name);
        var role=ext switch
        {
            "PDF" or "PPT" or "PPTX"=>"Error",
            "XLS" or "XLSX" or "CSV" or "ODS"=>"Green",
            "DOC" or "DOCX" or "ODT" or "MD" or "MARKDOWN" or "RTF"=>"SyntaxFunction",
            "ZIP" or "7Z" or "RAR" or "TAR" or "GZ"=>"Warning",
            "CS" or "PAS" or "SQL" or "XML" or "JSON" or "JS" or "HTML" or "CSS"=>"SyntaxKeyword",
            "TXT" or "LOG" or "FILE"=>"Muted",_=>"Brand"
        };
        var color=Paint(role);
        var grid=new Grid{Width=64,Height=48,HorizontalAlignment=HorizontalAlignment.Center};
        var paper=Geometry.Parse("M19,2 H37 L49,14 V42 Q49,46 45,46 H19 Q15,46 15,42 V6 Q15,2 19,2 Z");
        grid.Children.Add(new System.Windows.Shapes.Path{Data=paper,Fill=color,Opacity=.09});
        grid.Children.Add(new System.Windows.Shapes.Path{Data=paper,Stroke=color,StrokeThickness=1.35,
            StrokeLineJoin=PenLineJoin.Round,Opacity=.75});
        grid.Children.Add(new System.Windows.Shapes.Path{Data=Geometry.Parse("M37,2 V11 Q37,14 40,14 H49"),
            Stroke=color,StrokeThickness=1.4,Opacity=.75});
        var mark=Text(ext,11.5,"Paper",true);
        mark.TextWrapping=TextWrapping.NoWrap;mark.TextAlignment=TextAlignment.Center;
        var badge=new Border{Background=color,CornerRadius=new CornerRadius(4),
            Padding=new Thickness(5,2,5,2),MinWidth=32,MaxWidth=62,HorizontalAlignment=HorizontalAlignment.Center,
            VerticalAlignment=VerticalAlignment.Top,Margin=new Thickness(0,21,0,0),
            Child=new Viewbox{Stretch=Stretch.Uniform,StretchDirection=StretchDirection.DownOnly,Child=mark}};
        grid.Children.Add(badge);
        return grid;
    }
}

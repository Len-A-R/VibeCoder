using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using Microsoft.Win32;

namespace VibeCoder;

internal partial class ChatGallery : UserControl
{
    readonly MainWindow host;
    readonly PageState chat;
    readonly Grid layer;
    readonly IInputElement? priorFocus=Keyboard.FocusedElement;
    readonly CancellationTokenSource lifetime=new();
    CancellationTokenSource? loading;
    ResultBrowser? browser;
    FrameworkElement visual;
    List<ChatPicture> pictures=[];
    int current;
    bool closed,fit=true;
    double zoom=1,width,height;
    Vector offset,initial;
    Point? anchor;
    internal ResultFile FileShown=>pictures[current].File;
    internal int Count=>pictures.Count;
    internal double Scale=>zoom;
    internal bool LoadedImage=>width>0;
    internal event Action? Closed;

    internal ChatGallery(MainWindow host,PageState chat,Grid layer)
    {
        this.host=host;this.chat=chat;this.layer=layer;
        InitializeComponent();
        visual=Picture;
        WindowChrome.SetIsHitTestVisibleInChrome(this,true);
        Grid.SetRowSpan(this,Math.Max(1,layer.RowDefinitions.Count));
        Grid.SetColumnSpan(this,Math.Max(1,layer.ColumnDefinitions.Count));
        Panel.SetZIndex(this,int.MaxValue);
        Viewport.SizeChanged+=(_,_)=>LayoutImage();
        Unloaded+=(_,_)=>Close();
    }

    internal async void Show(ChatPicture selected,IReadOnlyDictionary<int,List<Entry>>? snapshots=null)
    {
        pictures=selected.Index<0?chat.DraftImages.Select((file,i)=>new ChatPicture(-1-i,file)).ToList():[selected];
        if(pictures.Count==0)pictures.Add(selected);
        layer.Children.Add(this);
        Focus();
        Select(selected.Index<0?Math.Min(-1-selected.Index,pictures.Count-1):0);
        if(selected.Index<0)return;
        var entries=chat.History.ToArray();
        var agent=chat.Agent;var folder=chat.Folder;
        var token=lifetime.Token;
        try
        {
            var photos=await Task.Run(()=>ChatPicture.Collect(entries,agent,folder,token,snapshots,selected),token);
            if(token.IsCancellationRequested)return;
            int index=photos.FindIndex(p=>p.Index==selected.Index&&p.File.Location.Equals(selected.File.Location,StringComparison.OrdinalIgnoreCase));
            if(index<0)
            {
                index=photos.FindLastIndex(p=>p.Index<=selected.Index&&p.File.Location.Equals(selected.File.Location,StringComparison.OrdinalIgnoreCase));
                if(index<0)
                {
                    index=photos.TakeWhile(p=>p.Index<selected.Index).Count();
                    photos.Insert(index,selected);
                }
            }
            pictures=photos;current=index;
            ShowControls();
        }
        catch(OperationCanceledException){}
        catch(Exception ex){if(!closed)Dimensions.Text=ex.Message.Short();}
    }

    void ShowControls()
    {
        Focus();
        Caption.Text=FileShown.Name;Caption.ToolTip=FileShown.Location;
        Position.Text=$"{current+1} / {Count}";
        Previous.Visibility=current==0?Visibility.Collapsed:Visibility.Visible;
        Next.Visibility=current+1==Count?Visibility.Collapsed:Visibility.Visible;
        Strip.Children.Clear();
        if(Count<2)return;
        int start=Math.Clamp(current-3,0,Math.Max(0,Count-7));
        for(int i=start;i<Math.Min(start+7,Count);i++)
        {
            int target=i;
            Strip.Children.Add(new ChatThumbnail(pictures[i],_=>Select(target),46,i==current));
        }
    }

    void StopReading()
    {
        loading?.Cancel();loading?.Dispose();loading=null;
        if(browser!=null){Stage.Children.Remove(browser);browser.Dispose();browser=null;}
        Picture.Source=null;
        visual=Picture;
    }

    internal async void Select(int index)
    {
        if(closed||index<0||index>=Count)return;
        StopReading();
        Viewport.ReleaseMouseCapture();
        current=index;
        ShowControls();
        fit=true;offset=default;anchor=null;width=height=0;
        var file=FileShown;
        Percent.Content="—";Feedback.Text="Загрузка…";Dimensions.Text="";
        CopyButton.IsEnabled=Plus.IsEnabled=Minus.IsEnabled=Fit.IsEnabled=Percent.IsEnabled=false;
        OpenButton.IsEnabled=SaveButton.IsEnabled=File.Exists(file.Location);
        loading=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var token=loading.Token;
        try
        {
            BitmapSource? bitmap=null;
            try{bitmap=await ChatPicture.Read(file,false,token);}
            catch(Exception) when(file.Format=="webp"&&File.Exists(file.Location)&&!token.IsCancellationRequested){}
            if(token.IsCancellationRequested)return;
            Picture.Source=bitmap;
            CopyButton.IsEnabled=bitmap!=null;
            double naturalWidth=bitmap?.PixelWidth??0,naturalHeight=bitmap?.PixelHeight??0;
            // Keep animated images live without opening a separate document.
            if(file.Format is "gif" or "webp")
            {
                var web=browser=new ResultBrowser(file,"",true){Width=1,Height=1,IsHitTestVisible=false};
                Stage.Children.Add(web);
                if(await web.LoadedPage&&web.Core is {} core&&!token.IsCancellationRequested)
                {
                    var metrics=await core.ExecuteScriptAsync("(()=>{const img=document.images[0];img.parentNode.style.padding='0';img.style.width='100%';img.style.height='100%';return [img.naturalWidth,img.naturalHeight]})()");
                    if(token.IsCancellationRequested)return;
                    if(System.Text.Json.JsonSerializer.Deserialize<int[]>(metrics) is [>0,>0] dimensions)
                    {
                        naturalWidth=dimensions[0];naturalHeight=dimensions[1];visual=web;
                    }
                }
                if(token.IsCancellationRequested)return;
                if(visual!=web){Stage.Children.Remove(web);web.Dispose();browser=null;}
            }
            width=naturalWidth;height=naturalHeight;
            if(width<=0||height<=0)throw new IOException("Формат файла не поддерживается.");
            Picture.Visibility=visual==Picture?Visibility.Visible:Visibility.Collapsed;
            Fit.IsEnabled=Percent.IsEnabled=true;
            Dimensions.Text=$"{width} × {height}   ·   {file.Format.ToUpperInvariant()}";
            Feedback.Text="";
            LayoutImage();
        }
        catch(Exception ex)
        {
            if(token.IsCancellationRequested)return;
            StopReading();width=height=0;
            Feedback.Text=File.Exists(file.Location)?"Не удалось открыть изображение.\n"+ex.Message.Short():"Файл изображения недоступен.";
        }
    }

    Point Center=>new(Viewport.ActualWidth/2,Viewport.ActualHeight/2);
    void LayoutImage()
    {
        if(!LoadedImage||Viewport.ActualWidth<=0||Viewport.ActualHeight<=0)return;
        var dpi=VisualTreeHelper.GetDpi(Viewport);
        double w=width/dpi.DpiScaleX,h=height/dpi.DpiScaleY;
        if(fit)zoom=Math.Min(1,Math.Min(Math.Max(1,Viewport.ActualWidth-128)/w,Math.Max(1,Viewport.ActualHeight-16)/h));
        w*=zoom;h*=zoom;
        double dx=Math.Max(0,w/2-Center.X),dy=Math.Max(0,h/2-Center.Y);
        offset=new(Math.Clamp(offset.X,-dx,dx),Math.Clamp(offset.Y,-dy,dy));
        visual.Width=w;visual.Height=h;
        Canvas.SetLeft(visual,Center.X-w/2+offset.X);Canvas.SetTop(visual,Center.Y-h/2+offset.Y);
        Percent.Content=Math.Max(1,Math.Round(zoom*100))+" %";
        Plus.IsEnabled=zoom<8;Minus.IsEnabled=zoom>.025;
        Viewport.Cursor=dx>0||dy>0?Cursors.SizeAll:Cursors.Arrow;
    }

    void Zoom(double factor,Point point)
    {
        if(!LoadedImage)return;
        double next=Math.Clamp(factor,.025,8);
        var distance=point-Center;
        offset=distance-(distance-offset)*(next/zoom);
        fit=false;zoom=next;LayoutImage();
    }
    void FitImage(){fit=true;offset=default;LayoutImage();}
    void ZoomClick(object sender,RoutedEventArgs e)
    {
        if(sender==Fit)FitImage();
        else Zoom(sender==Percent?1:zoom*(sender==Plus?1.25:.8),Center);
    }
    void Wheel(object sender,MouseWheelEventArgs e)
    {
        e.Handled=true;
        Zoom(zoom*Math.Pow(1.2,e.Delta/120d),e.GetPosition(Viewport));
    }
    bool Inside(Point point)
    {
        if(!LoadedImage||double.IsNaN(Canvas.GetLeft(visual)))return false;
        return new Rect(Canvas.GetLeft(visual),Canvas.GetTop(visual),visual.Width,visual.Height).Contains(point);
    }
    void StartDrag(object sender,MouseButtonEventArgs e)
    {
        var point=e.GetPosition(Viewport);
        if(!Inside(point))return;
        if(e.ClickCount==2)
        {
            if(!fit)FitImage();else Zoom(zoom<1?1:2,point);
        }
        anchor=point;initial=offset;Viewport.CaptureMouse();e.Handled=true;
    }
    void Drag(object sender,MouseEventArgs e)
    {
        if(anchor is not {} start||!Viewport.IsMouseCaptured||e.LeftButton!=MouseButtonState.Pressed)return;
        offset=initial+(e.GetPosition(Viewport)-start);
        LayoutImage();
    }
    void EndDrag(object sender,MouseButtonEventArgs e)
    {
        bool close=anchor==null&&!Inside(e.GetPosition(Viewport));
        anchor=null;Viewport.ReleaseMouseCapture();e.Handled=true;
        if(close)Close();
    }
    void Dismiss(object sender,MouseButtonEventArgs e){if(e.OriginalSource==Backdrop)Close();}
    void DismissClick(object sender,RoutedEventArgs e)=>Close();
    void StepClick(object sender,RoutedEventArgs e)=>Select(current+(sender==Next?1:-1));
    void CopyClick(object sender,RoutedEventArgs e)
    {
        if(Picture.Source is not BitmapSource bitmap)return;
        try{Clipboard.SetImage(bitmap);Dimensions.Text="Изображение скопировано";}
        catch(Exception ex){Dimensions.Text=ex.Message.Short();}
    }
    void SaveClick(object sender,RoutedEventArgs e)
    {
        var file=FileShown;
        if(!SaveButton.IsEnabled)return;
        var dialog=new SaveFileDialog{FileName=Path.GetFileName(file.Name),DefaultExt=file.Extension,
            Filter=$"Изображение {file.Format.ToUpperInvariant()}|*{file.Extension}|Все файлы|*.*"};
        if(dialog.ShowDialog(Window.GetWindow(this))!=true)return;
        try
        {
            if(!dialog.FileName.Equals(file.Location,StringComparison.OrdinalIgnoreCase))File.Copy(file.Location,dialog.FileName,true);
            Dimensions.Text="Оригинал сохранён";
        }
        catch(Exception ex){Dimensions.Text=ex.Message.Short();}
    }
    void OpenClick(object sender,RoutedEventArgs e)
    {
        var file=FileShown;
        var index=pictures[current].Index;
        bool fromSources=index<0||index<chat.History.Count&&chat.History[index].Role=="Вы";
        var items=new List<(string,Action)>{
            ("Открыть во вкладке",()=>{Close();host.ResultTab(file,chat,fromSources:fromSources);}),
            ("Открыть в приложении Windows",()=>{
                try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file.Location){UseShellExecute=true});}
                catch(Exception ex){Dimensions.Text=ex.Message.Short();}
            })
        };
        items.Add(("-",()=>{}));
        foreach(var agent in MainWindow.Agents)
            items.Add(("Передать в "+agent,()=>{Close();ResultPane.Forward(host,chat,file,agent,"");}));
        Popup(OpenButton,items);
    }
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        switch(e.Key)
        {
            case Key.Escape:Close();break;
            case Key.Left:Select(current-1);break;
            case Key.Right:Select(current+1);break;
            case Key.Home:Select(0);break;
            case Key.End:Select(Count-1);break;
            case Key.OemPlus:case Key.Add:Zoom(zoom*1.25,Center);break;
            case Key.OemMinus:case Key.Subtract:Zoom(zoom*.8,Center);break;
            case Key.D0:case Key.NumPad0:FitImage();break;
            case Key.D1:case Key.NumPad1:Zoom(1,Center);break;
            case Key.C when Keyboard.Modifiers==ModifierKeys.Control:CopyClick(this,e);break;
            case Key.S when Keyboard.Modifiers==ModifierKeys.Control:SaveClick(this,e);break;
            default:return;
        }
        e.Handled=true;
    }
    internal void Close()
    {
        if(closed)return;
        closed=true;
        Viewport.ReleaseMouseCapture();
        lifetime.Cancel();StopReading();lifetime.Dispose();
        layer.Children.Remove(this);
        Closed?.Invoke();
        if(priorFocus is UIElement {IsVisible:true})Keyboard.Focus(priorFocus);
    }
}

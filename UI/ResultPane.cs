using Microsoft.Win32;
using System.Windows.Media.Imaging;
using System.Windows.Input;

namespace VibeCoder;

public partial class MainWindow
{
    internal PageState ResultTab(ResultFile file,PageState? related=null,bool source=false,bool fromSources=false,int[]? variants=null)
    {
        var parent=related?.Kind==Kind.Chat?related.Id:related?.ParentChat??"";
        var existing=ProjectPages.FirstOrDefault(x=>x.Kind==Kind.Result&&x.ParentChat==parent&&x.Result==file);
        if(existing==null)
        {
            string body;
            try{body=file.ReadSource();}
            catch(Exception ex)
            {
                if(fromSources)throw;
                Info(ex.Message);body="";
            }
            existing=Add(new PageState{Kind=Kind.Result,Title=file.Name,Result=file,Body=body,
                ParentChat=parent,Ticket=related?.Ticket??"",IsChatSource=fromSources});
        }
        else if(!fromSources&&existing.IsChatSource){existing.IsChatSource=false;Changed(existing);}
        Open(existing);
        if(open.GetValueOrDefault(existing.Id)?.Content is ResultPane pane)
        {
            if(source)pane.Edit(true);
            else if(variants is {Length:>0})pane.SelectVariants(variants);
        }
        return existing;
    }

    internal void PickResult(PageState? related=null)
    {
        if(related==null&&Dock.ActiveContent is ChatPane pane)related=pane.FocusedConversation;
        var dialog=new OpenFileDialog{Title="Открыть результат",InitialDirectory=Pref.Folder,
            Filter="Макеты, графики, документы и медиа|*.md;*.txt;*.html;*.htm;*.js;*.css;*.svg;*.mmd;*.mermaid;*.chart.json;*.pdf;*.png;*.jpg;*.jpeg;*.bmp;*.tiff;*.webp;*.gif;*.mp4;*.webm;*.mov;*.wav;*.mp3;*.ogg"};
        if(dialog.ShowDialog(this)==true&&ChatMaterials.Picked(dialog.FileName,Pref.Folder) is {} f)
            ResultTab(f,related);
    }
}

internal sealed class ResultPane : DockPanel
{
    readonly MainWindow host;
    readonly PageState page;
    readonly ResultFile file;
    readonly bool inline;
    readonly Grid stage=new(){ClipToBounds=true};
    readonly WrapPanel controls=new();
    readonly Button preview;
    readonly Button? edit,resetZoom;
    int[]? pendingVariants;
    readonly TextBox? editor;
    readonly StackPanel zoom=new(){Orientation=Orientation.Horizontal};
    ResultBrowser? web;
    ScrollViewer? scroll;
    Image? image;
    double factor=1;
    bool showing;
    bool editing;
    int revision;
    internal ResultBrowser? Browser=>web;
    internal string SourceText=>inline?file.ReadSource():page.Body;

    public ResultPane(MainWindow host,PageState page,ResultFile file,bool inline)
    {
        this.host=host;this.page=page;this.file=file;this.inline=inline;
        Background=Paint("Paper");
        var header=new StackPanel{Margin=inline?new Thickness(3):new Thickness(14,11,14,9)};
        var line=new DockPanel();
        var title=Text(file.Name,inline?13:15,"Ink",true);
        title.Margin=new Thickness(6,0,9,0);title.TextWrapping=TextWrapping.NoWrap;title.TextTrimming=TextTrimming.CharacterEllipsis;
        title.ToolTip=file.Location!=""?file.Location:file.Name;
        var kind=Text(file.Format.ToUpperInvariant(),11,"Brand",true);
        kind.Margin=new Thickness(6,0,8,0);line.Place(kind,System.Windows.Controls.Dock.Left);
        line.Children.Add(title);
        header.Children.Add(line);
        preview=Btn("Просмотр",()=>Edit(false));
        controls.Margin=new Thickness(0,6,0,0);
        controls.Children.Add(preview);
        if(inline)controls.Children.Add(Btn("Во вкладке",()=>_=OpenInTab(),"","Открыть выбранный вариант во вкладке"));
        else if(page.ParentChat!=""&&host.Conversations.FirstOrDefault(c=>c.Id==page.ParentChat&&MainWindow.SameFolder(c.Folder,page.Folder)) is {} chat)
            controls.Children.Add(Btn("К диалогу",()=>host.Open(chat)));
        if(file.Editable)
        {
            edit=Btn("Исходник",()=>{if(inline)host.ResultTab(file,page,true);else Edit(true);});
            controls.Children.Add(edit);
            if(!inline)
            {
                editor=Box("",true);editor.AcceptsTab=true;editor.Padding=new Thickness(17);editor.BorderThickness=new Thickness(0);
                editor.FontFamily=new FontFamily("Cascadia Mono, Consolas");editor.FontSize=14;
                editor.TextWrapping=TextWrapping.NoWrap;editor.HorizontalScrollBarVisibility=ScrollBarVisibility.Auto;
                Bind(editor,TextBox.TextProperty,page,"Body",true);
                editor.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Enter&&Keyboard.Modifiers==ModifierKeys.Control){e.Handled=true;Edit(false);}};
            }
        }
        controls.Children.Add(Btn("Сохранить…",Save));
        controls.Children.Add(MenuButton("Передать",()=>MainWindow.Agents.Select(a=>(a,(Action)(()=>Forward(a))))));
        if(!inline&&file.Editable&&file.Location!="")controls.Children.Add(Btn("Перечитать",Reload));
        if(!inline||file.Picture||file.Format=="html")
        {
            zoom.Children.Add(Btn("−",()=>Zoom(factor/1.2),"","Уменьшить"));
            zoom.Children.Add(resetZoom=Btn("100 %",()=>Zoom(1),"","Исходный масштаб"));
            zoom.Children.Add(Btn("＋",()=>Zoom(factor*1.2),"","Увеличить"));
            controls.Children.Add(zoom);
        }
        foreach(var b in controls.Children.OfType<Button>().Concat(zoom.Children.OfType<Button>()))
        {
            b.Padding=new Thickness(7,5,7,5);b.FontSize=inline?12:13;b.Foreground=Paint("Muted");
        }
        header.Children.Add(controls);this.Place(header);
        this.Place(new Border{Height=1,Background=Paint("Edge")});
        Children.Add(stage);
        showing=!inline||file.Picture||file.Format is "mermaid" or "chart";
        Loaded+=(_,_)=>{if(HasPreview()&&stage.Children.Count==0)Render();else UpdateButtons();};
        Unloaded+=(_,_)=>Reset();
    }
    bool HasPreview()=>showing||editing;

    void UpdateButtons()
    {
        preview.Content=inline&&showing?"Свернуть":"Просмотр";
        preview.Background=showing&&!editing?Paint("Tint"):Brushes.Transparent;
        preview.Foreground=showing&&!editing?Paint("Brand"):Paint("Muted");
        if(edit!=null)edit.Background=editing?Paint("Tint"):Brushes.Transparent;
        zoom.Visibility=editing||!showing||file.Format is "pdf" or "markdown" or "text"?Visibility.Collapsed:Visibility.Visible;
        stage.Visibility=HasPreview()?Visibility.Visible:Visibility.Collapsed;
        if(inline)stage.Height=file.Picture?285:360;
    }

    internal async Task OpenInTab()
    {
        var request=revision;
        var variants=web==null?null:await web.SelectedVariants();
        if(request==revision)host.ResultTab(file,page,variants:variants);
    }

    internal void SelectVariants(int[] variants)
    {
        pendingVariants=variants;
        if(editing)Edit(false);
        else if(web?.LoadedPage.IsCompletedSuccessfully==true)_=RestoreVariants(web);
    }

    async Task RestoreVariants(ResultBrowser browser)
    {
        if(pendingVariants is not {} indices)return;
        pendingVariants=null;
        await browser.SelectVariants(indices);
    }

    internal void Edit(bool source)
    {
        if(source&&editor==null)return;
        editing=source;
        showing=inline?!showing:!source;
        Render();
    }
    void ResizeVariants(object? sender=null,SizeChangedEventArgs? e=null)
    {
        stage.Height=Math.Clamp(host.ActualHeight*.8,360,760);
    }
    void Reset()
    {
        host.SizeChanged-=ResizeVariants;
        revision++;
        web?.Dispose();web=null;scroll=null;image=null;
        stage.Children.Clear();
    }
    async void Render()
    {
        Reset();UpdateButtons();
        int request=revision;
        if(!HasPreview()||!IsLoaded)return;
        if(editing)
        {
            stage.Children.Add(editor!);editor!.Focus();return;
        }
        try
        {
            if(file.Format=="markdown")
            {
                stage.Children.Add(new MarkdownView(SourceText){Margin=new Thickness(22,16,16,16)});
                return;
            }
            if(file.Format=="text")
            {
                var text=Box(SourceText,true);text.FontFamily=new FontFamily("Cascadia Mono, Consolas");
                text.IsReadOnly=true;text.BorderThickness=new Thickness(0);text.Margin=new Thickness(12);
                stage.Children.Add(text);return;
            }
            if(file.Format is "png" or "jpg" or "bmp" or "tiff")
            {
                var picture=await Task.Run(()=>{
                    using var stream=File.OpenRead(file.Location);
                    var bmp=new BitmapImage();
                    bmp.BeginInit();bmp.CacheOption=BitmapCacheOption.OnLoad;
                    bmp.StreamSource=stream;bmp.DecodePixelWidth=inline?1400:3500;
                    bmp.EndInit();bmp.Freeze();return bmp;
                });
                if(revision!=request)return;
                image=new Image{Source=picture,Stretch=Stretch.Uniform};
                scroll=new ScrollViewer{Content=image,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
                stage.Children.Add(scroll);
                scroll.SizeChanged+=(_,_)=>Zoom(factor);
                image.MouseLeftButtonUp+=(_,_)=>{if(inline)host.ResultTab(file,page);else Zoom(factor==1?1.8:1);};
                image.Cursor=Cursors.Hand;Zoom(factor);
                return;
            }
            if(!file.Editable&&!File.Exists(file.Location))throw new FileNotFoundException("Файл больше не доступен. "+file.Location);
            var source=SourceText;
            if(inline&&file.Format=="html"&&ResultVariants.HasVariants(source))
            {
                ResizeVariants();
                host.SizeChanged+=ResizeVariants;
            }
            var browser=web=new ResultBrowser(file,source,host.Pref.Dark);
            stage.Children.Add(browser);
            if(await browser.LoadedPage&&request==revision)
            {
                Zoom(factor);
                await RestoreVariants(browser);
            }
        }
        catch(Exception ex)
        {
            if(request!=revision)return;
            Reset();
            stage.Children.Add(Text("Не удалось отобразить результат. "+ex.Message,13,"Error"));
        }
    }

    void Zoom(double scale)
    {
        factor=Math.Clamp(scale,.25,4);
        if(resetZoom!=null)resetZoom.Content=factor.ToString("P0");
        web?.Zoom(factor);
        if(image!=null&&scroll!=null)
        {
            image.Width=Math.Max(1,scroll.ActualWidth-14)*factor;
            image.Height=Math.Max(1,scroll.ActualHeight-14)*factor;
        }
    }
    void Reload()
    {
        try
        {
            var original=file.ReadSource();
            if(original!=page.Body&&MessageBox.Show(host,"Заменить текущий текст версией из файла?","VibeCoder",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)return;
            page.Body=original;Edit(false);
        }
        catch(Exception e){host.Info(e.Message);}
    }
    internal void SaveTo(string path)
    {
        if(file.Editable)File.WriteAllText(path,SourceText,new System.Text.UTF8Encoding(false));
        else if(!path.Equals(file.Location,StringComparison.OrdinalIgnoreCase))File.Copy(file.Location,path,true);
    }
    void Save()
    {
        var name=string.Concat(file.Name.Split(Path.GetInvalidFileNameChars()));
        var dialog=new SaveFileDialog{FileName=Path.HasExtension(name)?name:name+file.Extension,
            DefaultExt=file.Extension,Filter=$"{file.Format.ToUpperInvariant()}|*{file.Extension}|Все файлы|*.*"};
        if(dialog.ShowDialog()!=true)return;
        try{SaveTo(dialog.FileName);host.Info("Сохранено в "+dialog.FileName);}
        catch(Exception ex){host.Info(ex.Message);}
    }
    internal void Forward(string agent)=>Forward(host,page,file,agent,SourceText);
    internal static void Forward(MainWindow host,PageState page,ResultFile file,string agent,string source)
    {
        try
        {
            var fence=new string((char)96,3);
            var prompt=file.Editable?$"{file.Name}\n\n{fence}{file.Language}\n{source}\n{fence}":
                file.CanAttach?"Посмотри приложенное изображение.":"Посмотри локальный файл:\n"+file.Location;
            var draft=host.Chat(agent,prompt,page.Ticket);
            if(file.CanAttach)draft.Attachment=file;
            host.Info("Черновик для "+agent+" готов. Отправка вручную.");
        }
        catch(Exception ex){host.Info(ex.Message);}
    }
}

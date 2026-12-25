using Microsoft.Win32;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;

namespace VibeCoder;

internal sealed partial class MarkdownView
{
    ChatPane? ParentChat()
    {
        DependencyObject? parent=VisualTreeHelper.GetParent(this);
        while(parent!=null&&parent is not ChatPane)parent=VisualTreeHelper.GetParent(parent);
        return parent as ChatPane;
    }

    // The RichTextBox's built-in editor menu otherwise consumes right clicks
    // on runs nested inside the hyperlink. Keep its menu for ordinary text.
    void BindMenu(Hyperlink link,Func<ContextMenu?> create)
    {
        void Show(bool keyboard)
        {
            if(link.ContextMenu?.IsOpen==true||create() is not {} menu)return;
            link.ContextMenu=menu;
            menu.Closed+=(_,_)=>{if(link.ContextMenu==menu)link.ClearValue(ContextMenuProperty);};
            menu.PlacementTarget=this;
            menu.Placement=keyboard?PlacementMode.RelativePoint:PlacementMode.MousePoint;
            if(keyboard)
            {
                var rect=link.ContentStart.GetCharacterRect(LogicalDirection.Forward);
                if(!rect.IsEmpty){menu.HorizontalOffset=rect.Left;menu.VerticalOffset=rect.Bottom;}
            }
            menu.IsOpen=true;
        }
        link.PreviewMouseRightButtonDown+=(_,e)=>e.Handled=true;
        link.PreviewMouseRightButtonUp+=(_,e)=>{e.Handled=true;Show(false);};
        link.ContextMenuOpening+=(_,e)=>{e.Handled=true;Show(e.CursorLeft<0);};
    }
    void BindSourceMenu(Hyperlink link,SourceLink target,string caption)=>
        BindMenu(link,()=>ParentChat()?.SourceMenu(target,caption,()=>NavigateChatLink(link,_=>OpenSource?.Invoke(target))));

    void BindUrlMenu(Hyperlink link,Uri uri)=>BindMenu(link,()=>{
        var chat=ParentChat();
        var menu=new LinkMenuItems(chat);
        if(uri.Scheme=="mailto")
        {
            menu.Add("Написать письмо","\uE715",()=>OpenExternal(uri));
            menu.Copy("Адрес почты",uri.GetLeftPart(UriPartial.Path)["mailto:".Length..]);
        }
        else
        {
            if(chat!=null)menu.Add("Открыть в боковом браузере","\uE774",
                ()=>NavigateChatLink(link,c=>c.OpenWeb(uri,ModifierKeys.None,OpenExternal)));
            menu.Add("Открыть во внешнем браузере","\uE8A7",()=>OpenExternal(uri));
            if(SourceLink.IssueKey(uri) is {} key)
            {
                if(chat?.MatchesJira(uri)==true)menu.Add("Открыть задачу "+key,"\uE8FD",()=>chat.ShowIssue(key));
                menu.Copy("Ключ задачи",key);
            }
        }
        menu.Copy("Ссылку",uri.AbsoluteUri);
        menu.Copy("Текст ссылки",new TextRange(link.ContentStart,link.ContentEnd).Text);
        return menu.Menu;
    });
}

internal sealed class LinkMenuItems(ChatPane? chat)
{
    internal readonly ContextMenu Menu=new();
    internal void Separate()=>Menu.Items.Add(new Separator());
    internal MenuItem Add(string title,string icon,Action run,ItemsControl? parent=null)=>
        Async(title,icon,()=>{run();return Task.CompletedTask;},parent);
    internal MenuItem Async(string title,string icon,Func<Task> run,ItemsControl? parent=null)
    {
        var item=new MenuItem{Header=title,HeaderTemplate=MenuLabel};
        if(icon!="")item.Icon=new TextBlock{Text=icon,FontSize=14,FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets")};
        item.Click+=async (_,e)=>{
            if(e.OriginalSource!=item||item.HasItems)return;
            e.Handled=true;
            try{await run();}
            catch(Exception ex)
            {
                if(chat!=null)chat.LinkError(ex.Message);
                else MessageBox.Show(ex.Message,"Ссылка");
            }
        };
        (parent??Menu).Items.Add(item);
        return item;
    }
    MenuItem? copies;
    internal MenuItem Copies=>copies??=Add("Копировать","\uE8C8",()=>{});
    internal void Copy(string label,string text)
    {
        if(!string.IsNullOrEmpty(text))Add(label,"",()=>Clipboard.SetText(text),Copies);
    }
}

internal sealed partial class ChatPane
{
    internal void LinkError(string text)=>host.Info(text.Short(200));
    internal bool MatchesJira(Uri uri)
    {
        if(host.Pref.Jira=="")return false;
        try{return Jira.Site(host.Pref.Jira).IsBaseOf(uri);}
        catch(ArgumentException){return false;}
    }
    internal void ShowIssue(string key)=>host.OpenIssue(key,key);
    internal async void OpenSheetAddress((string Document,string Sheet,string Anchor) target)
    {
        try
        {
            if(!MainWindow.SameFolder(d.Folder,host.Pref.Folder)||host.MapLinks.OpenBoard==null)return;
            var panel=await host.MapLinks.OpenBoard(target.Document)??throw new IOException("Карта недоступна.");
            await panel.GoSheet(target.Sheet,new(target.Sheet,target.Anchor));
        }
        catch(Exception ex){LinkError(ex.Message);}
    }

    internal ContextMenu SourceMenu(SourceLink target,string caption,Action open,ChatPicture? image=null)
    {
        var menu=new LinkMenuItems(this);
        var project=d.Folder;
        async Task<string> FileName()
        {
            if(!MainWindow.SameFolder(project,d.Folder))throw new IOException("Изменился проект.");
            if(image!=null&&File.Exists(image.File.Location))return image.File.Location;
            return await ResolveSource(target);
        }
        void FileAction(string title,string icon,Action<string> action,ItemsControl? group=null)=>
            menu.Async(title,icon,async ()=>action(await FileName()),group);
        menu.Add(target.IsFolder?"Открыть папку":image!=null?"Открыть изображение":"Открыть файл",
            target.IsFolder?"\uE8B7":"\uE8A5",open);
        if(!target.IsFolder)
        {
            if(target.IsMap)
                menu.Async("Открыть копию в редакторе карт","\uE8F1",async ()=>{
                    string file=await FileName();
                    await using var stream=File.OpenRead(file);
                    await host.ImportBoardDocument(project,await AnswerMapPane.ReadDocument(stream,file));
                });
            else if(image==null)
                FileAction("Открыть во вкладке","\uE8A7",path=>host.OpenFile(path,target.First,target.Last));
            if(target.IsPicture&&image==null)
                FileAction("Открыть в галерее","\uEB9F",path=>{
                    if(Results.Local(path,project) is {Picture:true} photo)OpenImage(new(0,photo));
                });
            FileAction("Открыть в приложении по умолчанию","\uE8A7",path=>{
                if(!PassiveDocument(path)&&MessageBox.Show(host,"Открытие файла может запустить программу.\n"+path,
                    "Открыть файл",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
                Process.Start(new ProcessStartInfo(path){UseShellExecute=true,Verb="open"});
            });
            var apps=menu.Add("Открыть с помощью","\uE8E5",()=>{});
            if(!target.IsMap&&!target.IsPicture)
                FileAction("Блокнот","\uE70F",path=>StartFileTool(Environment.SystemDirectory,"notepad.exe",path),apps);
            FileAction("Выбрать приложение…","\uE712",path=>{
                var info=new OpenAs{File=path,Flags=4}; // OAIF_EXEC, no default-association change
                int result=SHOpenWithDialog(new System.Windows.Interop.WindowInteropHelper(host).Handle,ref info);
                if(result<0&&result!=unchecked((int)0x800704C7))Marshal.ThrowExceptionForHR(result);
            },apps);
            menu.Separate();
            menu.Async("Сохранить как…","\uE792",async ()=>{
                var file=await FileName();
                var picker=new SaveFileDialog{FileName=Path.GetFileName(file),DefaultExt=Path.GetExtension(file),OverwritePrompt=true};
                if(picker.ShowDialog(host)!=true)return;
                var source=await FileName();
                if(!StringComparer.OrdinalIgnoreCase.Equals(file,source))throw new IOException("Исходный файл изменился.");
                await SaveLinkedFile(source,picker.FileName);
            });
        }
        var copies=menu.Copies;
        FileAction("Путь","\uE8C8",Clipboard.SetText,copies);
        if(image==null)FileAction("Относительный путь","",p=>Clipboard.SetText(Path.GetRelativePath(project,p)),copies);
        if(target.First>0)
        {
            FileAction("Путь со строкой","",path=>Clipboard.SetText(path+"#L"+target.First+
                (target.Last>target.First?"-L"+target.Last:"")),copies);
            menu.Async("Указанные строки","\uE8C8",async ()=>{
                var text=await LinkedText(await FileName());
                if(target.Selection(text) is not {} span)throw new IOException("Указанные строки не найдены.");
                Clipboard.SetText(text.Substring(span.Start,span.Length));
            },copies);
        }
        if(!target.IsFolder)
        {
            if(target.IsPicture)
                menu.Async("Изображение","\uEB9F",async ()=>{
                    var file=await FileName();
                    var photo=image?.File??Results.Local(file,project)??throw new IOException("Изображение недоступно.");
                    Clipboard.SetImage(await ChatPicture.Read(photo,false,CancellationToken.None));
                },copies);
            else menu.Async("Содержимое файла","\uE8C8",async ()=>{
                var file=await FileName();
                var text=target.IsMap?await Task.Run(()=>MapAsText(file)):await LinkedText(file);
                Clipboard.SetText(text);
            },copies);
            FileAction("Файл","",p=>Clipboard.SetFileDropList(new(){p}),copies);
        }
        menu.Copy("Текст ссылки",caption);
        menu.Separate();
        FileAction("Открыть в Проводнике","\uE8B7",path=>{
            var args=target.IsFolder?new[]{path}:new[]{"/select,",path};
            StartFileTool(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe",args);
        });
        return menu.Menu;
    }

    Task<string> LinkedText(string file)
    {
        int page=FileEncodingPicker.Saved(host.Db,file);
        return Task.Run(()=>Platform.ReadTextFile(file,page).Text);
    }
    static string MapAsText(string file)
    {
        using var stream=File.OpenRead(file);
        var doc=MapFiles.Load(MapFiles.ReadBounded(stream),Path.GetExtension(file),out _);
        return string.Join("\n\n",(doc.Sheets??[new("",doc.Title,doc.State)]).Select(s=>
            Encoding.UTF8.GetString(AnswerMapScene.Export(AnswerMap.Project(s.Title,[],[]),s.State,"md"))));
    }
    static bool PassiveDocument(string path)=>Path.GetExtension(path).ToLowerInvariant() is
        ".txt" or ".md" or ".log" or ".cs" or ".pas" or ".json" or ".xml" or ".pdf" or ".png" or ".jpg" or ".jpeg" or
        ".gif" or ".bmp" or ".webp" or ".vmap" or ".xmind" or ".mm" or ".zip" or ".7z" or ".mp4" or ".mp3";
    static void StartFileTool(string directory,string exe,params string[] args)
    {
        var info=new ProcessStartInfo(Path.Combine(directory,exe)){UseShellExecute=false};
        foreach(var arg in args)info.ArgumentList.Add(arg);
        Process.Start(info);
    }
    internal static async Task SaveLinkedFile(string source,string destination)
    {
        if(StringComparer.OrdinalIgnoreCase.Equals(Path.GetFullPath(source),Path.GetFullPath(destination)))
            throw new IOException("Выберите другое имя или папку для копии.");
        // Finish the copy before replacing anything the user chose in the dialog.
        var temp=Path.Combine(Path.GetDirectoryName(destination)!,".vibecoder-"+Guid.NewGuid().ToString("N")+".tmp");
        try
        {
            await using(var input=File.OpenRead(source))
            await using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,81920,true))
                await input.CopyToAsync(output);
            File.Move(temp,destination,true);
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
    }

    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct OpenAs {public string File;public string? Class;public uint Flags;}
    [DllImport("shell32.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
    static extern int SHOpenWithDialog(IntPtr owner,ref OpenAs info);
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using VibeCoder.Runtime;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    static ContextMenu LinkMenu(Button button)
    {
        var menu=new ContextMenu();
        button.ContextMenu=menu;
        Gestures.SetIsHoldingEnabled(button,true);
        button.Holding+=(_,e)=>{
            if(e.HoldingState!=HoldingState.Started)return;
            e.Handled=true;
            if(!menu.IsOpen)menu.Open(button);
        };
        return menu;
    }

    static MenuItem LinkCopies(ContextMenu menu)
    {
        var copies=new MenuItem{Header="Копировать"};
        menu.Items.Add(copies);
        return copies;
    }

    void LinkItem(ItemsControl menu,string caption,Func<Task> run)
    {
        var item=new MenuItem{Header=caption};
        item.Click+=(_,_)=>_=Run(run);
        menu.Items.Add(item);
    }
    TopLevel LinkWindow()=>TopLevel.GetTopLevel(this)??throw new IOException("Окно закрыто.");
    async Task CopyLink(string value)
    {
        var clipboard=LinkWindow().Clipboard??throw new IOException("Буфер обмена недоступен.");
        await clipboard.SetTextAsync(value);Notice("Скопировано");
    }
    async Task SaveLink(string name,byte[] data)
    {
        using var target=await LinkWindow().StorageProvider.SaveFilePickerAsync(new(){
            Title="Сохранить как…",SuggestedFileName=Path.GetFileName(name),ShowOverwritePrompt=true});
        if(target==null)return;
        await using var output=await target.OpenWriteAsync();
        if(output.CanSeek)output.SetLength(0);
        await output.WriteAsync(data);
        Notice("Файл сохранён");
    }

    Button FileLinkButton(SourceLink file,string title,double size,Action<SourceLink> open)
    {
        var button=ToolButton(Text("↗ "+title,size,Accent,true),file.Path,()=>open(file));
        var menu=LinkMenu(button);
        var target=service;
        async Task<Reply> Read(bool bytes)
        {
            if(service!=target||state?.Browse!=true)throw new IOException("Нет доступа к файлам проекта.");
            return await Call(new("read-reference",Text:file.Path,Title:bytes?"download":""))??
                throw new IOException(host.notice.Text??"Файл недоступен.");
        }
        async Task<byte[]> Bytes()=>(await Read(true)).Data??
            throw new IOException("Для сохранения исходного файла обновите VibeCoder на компьютере.");
        async Task<string> Content()
        {
            if(!file.IsMap)return (await Read(false)).Live;
            var bytes=await Bytes();
            return await Task.Run(()=>{
                var doc=MapFiles.Load(bytes,Path.GetExtension(file.Path),out _);
                return string.Join("\n\n",(doc.Sheets??[new("",doc.Title,doc.State)]).Select(sheet=>
                    System.Text.Encoding.UTF8.GetString(AnswerMapScene.Export(AnswerMap.Project(sheet.Title,[],[]),sheet.State,"md"))));
            });
        }
        LinkItem(menu,file.IsFolder?"Открыть папку":file.IsMap?"Открыть карту":"Открыть файл",()=>{open(file);return Task.CompletedTask;});
        if(!device&&target==local&&state?.Browse==true&&(file.IsFolder||file.IsPicture||file.IsMap||
            Path.GetExtension(file.Path).ToLowerInvariant() is ".txt" or ".md" or ".sql" or ".pdf" or ".csv" or ".cs" or ".pas" or ".json" or ".xml"))
        {
            LinkItem(menu,file.IsFolder?"Открыть в файловом менеджере":"Открыть в приложении по умолчанию",async ()=>{
                if(target!=service)throw new IOException("Изменился проект.");
                var resolved=await ProjectFiles.LocalPath(project,file);
                var top=LinkWindow();
                using IStorageItem? item=file.IsFolder?await top.StorageProvider.TryGetFolderFromPathAsync(new Uri(resolved)):
                    await top.StorageProvider.TryGetFileFromPathAsync(new Uri(resolved));
                if(item==null||!await top.Launcher.LaunchFileAsync(item))throw new IOException("Не удалось открыть выбранный объект.");
            });
        }
        bool readable=!file.IsFolder&&state?.Browse==true;
        if(readable)LinkItem(menu,"Сохранить как…",async ()=>await SaveLink(file.Path,await Bytes()));
        var copies=LinkCopies(menu);
        LinkItem(copies,"Путь",()=>CopyLink(file.Path));
        if(readable)
        {
            if(!file.IsPicture)LinkItem(copies,"Содержимое файла",async ()=>await CopyLink(await Content()));
            if(file.First>0)LinkItem(copies,"Указанные строки",async ()=>{
                var text=await Content();
                if(file.Selection(text) is not {} range)throw new IOException("Указанные строки не найдены.");
                await CopyLink(text.Substring(range.Start,range.Length));
            });
        }
        LinkItem(copies,"Текст ссылки",()=>CopyLink(title));
        return button;
    }

    Button? ExternalButton(string? address,string title,double size)
    {
        var uri=SourceLink.External(address);
        var target=SourceLink.SheetAddress(address);
        if(uri==null&&target==null)return null;
        async Task Open()
        {
            if(target is {} sheet)
            {
                if(host.MapLinks.OpenBoard==null||await host.MapLinks.OpenBoard(sheet.Document) is not {} board)
                    throw new IOException("Карта недоступна.");
                await board.GoSheet(sheet.Sheet,new(sheet.Sheet,sheet.Anchor));return;
            }
            if(!await LinkWindow().Launcher.LaunchUriAsync(uri!))throw new IOException("Не удалось открыть ссылку.");
        }
        var link=ToolButton(Text(title,size,Accent,true),address!,()=>_=Run(Open));
        var menu=LinkMenu(link);
        LinkItem(menu,target!=null?target.Value.Anchor==""?"Открыть лист карты":"Перейти к узлу карты":
            uri!.Scheme=="mailto"?"Написать письмо":"Открыть в браузере",Open);
        var copies=LinkCopies(menu);
        if(uri!=null&&SourceLink.IssueKey(uri) is {} key)LinkItem(copies,"Ключ задачи",()=>CopyLink(key));
        if(uri?.Scheme=="mailto")LinkItem(copies,"Адрес почты",()=>CopyLink(uri.GetLeftPart(UriPartial.Path)["mailto:".Length..]));
        LinkItem(copies,"Ссылку",()=>CopyLink(uri?.AbsoluteUri??address!));
        LinkItem(copies,"Текст ссылки",()=>CopyLink(title));
        return link;
    }

    Control MapReferencePreview(MapDocument document)
    {
        var sheets=document.Sheets??[new MapSheetData("",document.Title,document.State)];
        var choose=Select(sheets.Select(s=>s.Title),0);
        choose.IsVisible=sheets.Length>1;
        var panel=new Border();
        AnswerMapScene? scene=null;
        void Show()
        {
            if(choose.SelectedIndex<0)return;
            var sheet=sheets[choose.SelectedIndex];
            scene=new AnswerMapScene(AnswerMap.Project(sheet.Title,[],[]),sheet.State,false,_=>throw new NotSupportedException());
            scene.OpenProjectLink=ShowReference;
            var canvas=new AnswerMapCanvas(scene,()=>dark);
            canvas.Loaded+=(_,_)=>scene.FitMap();
            panel.Child=canvas;
        }
        choose.SelectionChanged+=(_,_)=>Show();Show();
        return Rows("Auto,Auto,*",choose,Row(Mini("−",()=>scene?.Zoom(1/1.2)),Mini("+",()=>scene?.Zoom(1.2)),
            Mini("Вписать",()=>scene?.FitMap())),panel);
    }
}

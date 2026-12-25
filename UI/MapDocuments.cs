using VibeCoder.Runtime;
#if WINDOWS
using Element=System.Windows.FrameworkElement;
#else
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Element=Avalonia.Controls.Control;
#endif

namespace VibeCoder;

internal sealed partial class AnswerMapPane
{
    Func<MapDocument,Task>? importDocument;
    Func<Task<MapVersionInfo[]>>? versions;
    Func<string,Task>? restore;

    internal void DocumentCommands(Func<MapDocument,Task> import,Func<Task<MapVersionInfo[]>> history,Func<string,Task>? restoreVersion=null)
    {
        importDocument=import;versions=history;
        restore=restoreVersion??(async key=>{
            await Scene.Edit(new("restore-version",Label:key));
            if(Scene.Error!="")throw new IOException(Scene.Error);
        });
    }

    internal static async Task<MapDocument?> PickDocument(Element owner)
    {
        const string title="Открыть файл карты";
#if WINDOWS
        var dialog=new Microsoft.Win32.OpenFileDialog{Title=title,CheckFileExists=true,
            Filter="Карты (*.vmap, *.xmind, *.mm)|*.vmap;*.xmind;*.mm|VibeCoder|*.vmap|XMind|*.xmind|FreeMind|*.mm"};
        if(dialog.ShowDialog(Window.GetWindow(owner))!=true)return null;
        string name=dialog.FileName;
        await using var stream=File.OpenRead(name);
#else
        var storage=TopLevel.GetTopLevel(owner)?.StorageProvider??throw new IOException("Хранилище недоступно.");
        using var file=(await storage.OpenFilePickerAsync(new(){Title=title,AllowMultiple=false,
            FileTypeFilter=[new FilePickerFileType("VibeCoder, XMind, FreeMind"){Patterns=["*.vmap","*.xmind","*.mm"]},FilePickerFileTypes.All]})).FirstOrDefault();
        if(file==null)return null;
        string name=file.Name;
        await using var stream=await file.OpenReadAsync();
#endif
        return await ReadDocument(stream,name);
    }

    internal static Task<MapDocument> ReadDocument(Stream stream,string name)
    {
        return Task.Run(async ()=>{
            var document=MapFiles.Load(MapFiles.ReadBounded(stream),System.IO.Path.GetExtension(name),out var data);
            if(data.Count==0)return document;
            var files=new Dictionary<string,MapAsset>();
            foreach(var asset in document.Assets)
            {
                using var input=new MemoryStream(data[asset.Id],false);
                files[asset.Id]=await MapMedia.Store(input,asset.Name,asset.Kind);
            }
            return document.WithAssets(files);
        });
    }

    internal byte[] DocumentBytes(MapDocument? book=null)
    {
        var doc=book??MapDocument.Capture(Scene.Map,Scene.State,boardTitle);
        return MapFiles.Native(doc,asset=>{
            var path=MapMedia.FilePath(asset);
            if(!File.Exists(path))throw new IOException("Вложение «"+asset.Name+"» доступно только на исходном устройстве.");
            using var stream=File.OpenRead(path);
            return MapFiles.ReadBounded(stream,24*1024*1024);
        });
    }

    async Task ImportDocument()
    {
        if(editorBusy||importDocument==null||!Scene.Writable)return;
        CloseOverlay();editorBusy=true;
        try
        {
            var document=await PickDocument(this);
            if(document!=null)await importDocument(document);
        }
        catch(Exception ex){Sheet("Ошибка открытия карты").Children.Add(Label(ex.Message.Short(210),"Error"));}
        finally{editorBusy=false;}
    }

    async Task SaveAs()
    {
        if(Blocked)return;
        var form=Sheet("Сохранить как…",396);
        form.Children.Add(Label("Файл .vmap содержит все листы карты, внутренние ссылки и вложения. Автосохранение продолжится в проекте."));
        var message=Label("","Brand");form.Children.Add(message);
        await SaveMap("vmap","application/octet-stream",message);
        if(string.IsNullOrEmpty(message.Text))CloseOverlay();
    }

    internal async Task ShowVersions()
    {
        if(Blocked||versions==null||restore==null)return;
        var form=Sheet("История версий",440);
        var dialog=overlay;
        var status=Label("Загрузка…");form.Children.Add(status);
        try
        {
            var items=await versions();
            if(dialog!=overlay)return;
            status.Text=items.Length==0?"Пока нет предыдущих версий.":"Последние версии перед изменениями. Текущее состояние сохранится при восстановлении.";
            foreach(var version in items)
            {
                var action=version.Action switch{
                    "board-rename"=>"переименование","board-append"=>"добавление источников","board-remove"=>"исключение источника",
                    "board-save"=>"сохранение","board-restore" or "restore-version"=>"восстановление","style"=>"изменение текста",
                    "delete-set" or "delete" or "delete-objects"=>"удаление","reparent" or "detach"=>"перенос ветви",
                    "arrange" or "layout"=>"изменение структуры","appearance" or "format"=>"оформление",
                    "child" or "sibling" or "create" or "paste"=>"добавление узлов","bind"=>"добавление привязки","rebind"=>"изменение привязки","unbind"=>"снятие привязки",
                    "scenarios"=>"сценарии презентации","anchor"=>"ссылка из другой карты","board-branch"=>"карта из ветви",_=>"правка карты"};
                string time=version.At.ToLocalTime().ToString("dd.MM.yyyy  HH:mm:ss");
                var label=new StackPanel();
                label.Children.Add(Label(time+"  ·  "+version.Title.Short(35),"Ink",true));
                label.Children.Add(Label("Редакция "+version.Revision+"  ·  "+action));
                var button=Tool("Восстановить","Версия "+version.Id,()=>ConfirmVersion(version,time));
                button.Padding=new Thickness(5,3,5,3);
                form.Children.Add(Columns((label,1),(button,0)));
                form.Children.Add(new Border{Height=1,Background=color("Edge"),Margin=new Thickness(3)});
            }
        }
        catch(Exception ex){status.Text=ex.Message.Short(180);}
    }

    void ConfirmVersion(MapVersionInfo version,string time)
    {
        var form=Sheet("Восстановить версию?",388);
        form.Children.Add(Label(version.Title+" · "+time,"Ink",true));
        form.Children.Add(Label("Текущее состояние останется в истории. Привязанные материалы будут заново прочитаны из проекта."));
        var error=Label("","Error");form.Children.Add(error);
        var buttons=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
        buttons.Children.Add(Tool("Отмена","Отменить восстановление",CloseOverlay));
        buttons.Children.Add(Tool("Восстановить","Подтвердить восстановление",()=>_=FileChange(()=>restore!(version.Id),error),true));
        form.Children.Add(buttons);
    }
}

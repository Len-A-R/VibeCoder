#if !WINDOWS
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
#endif
using System.Text.Json;

namespace VibeCoder;

internal sealed partial class AnswerMapPane
{
    internal Func<int,bool> IsAnswerSource {get;set;}=i=>i>=0;
    sealed record LocalTarget(string Path,string? Bookmark);
    static string TargetPath(string key)=>System.IO.Path.Combine(Platform.DataDirectory,"MapLinks",Guid.ParseExact(key,"N").ToString("N")+".json");
    static LocalTarget? ReadTarget(MapReference? link)
    {
        if(link?.Kind is not ("file" or "folder")||!Guid.TryParseExact(link.Key,"N",out _))return null;
        try{return JsonSerializer.Deserialize<LocalTarget>(File.ReadAllText(TargetPath(link.Key)));}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException){return null;}
    }
    static MapReference SaveTarget(string kind,LocalTarget local)
    {
        var key=Guid.NewGuid().ToString("N");
        string path=TargetPath(key);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        File.WriteAllText(path,JsonSerializer.Serialize(local));
        return new(kind,Key:key);
    }
    async Task<LocalTarget?> PickTarget(bool folder)
    {
#if WINDOWS
        await Task.CompletedTask;
        if(folder)
        {
            var choose=new Microsoft.Win32.OpenFolderDialog{Title="Выберите папку"};
            return choose.ShowDialog(Window.GetWindow(this))==true?new(choose.FolderName,null):null;
        }
        var file=new Microsoft.Win32.OpenFileDialog{Title="Выберите файл",CheckFileExists=true};
        return file.ShowDialog(Window.GetWindow(this))==true?new(file.FileName,null):null;
#else
        var storage=TopLevel.GetTopLevel(this)?.StorageProvider??throw new IOException("Хранилище недоступно.");
        using IStorageItem? item=folder?(await storage.OpenFolderPickerAsync(new(){Title="Выберите папку"})).FirstOrDefault():
            (await storage.OpenFilePickerAsync(new(){Title="Выберите файл"})).FirstOrDefault();
        if(item==null)return null;
        return new(item.Path.AbsoluteUri,item.CanBookmark?await item.SaveBookmarkAsync():null);
#endif
    }

    async Task FollowReference(int id)
    {
        var data=Data(id);
        if(data.Reference is not {} link)
        {
            if(data.PendingUrl){if(Scene.Writable)LinkDialog();return;}
            await OpenUrl(data.Url);return;
        }
        try
        {
            if(link.Kind=="node"){await Scene.Reveal(link.Node);return;}
            if(link.Kind=="source"){Scene.ShowSource();return;}
            var local=ReadTarget(link)??throw new IOException("Ссылка создана на другом устройстве. Выберите местный файл или папку в меню «Ссылка».");
            bool folder=link.Kind=="folder";
#if WINDOWS
            if(!(folder?Directory.Exists(local.Path):File.Exists(local.Path)))throw new IOException("Объект не найден. Проверьте путь в меню «Ссылка».");
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(local.Path){UseShellExecute=true});
#else
            var top=TopLevel.GetTopLevel(this)??throw new IOException("Окно недоступно.");
            var storage=top.StorageProvider;
            IStorageItem? target=null;
            if(local.Bookmark is {} bookmark)
                target=folder?await storage.OpenFolderBookmarkAsync(bookmark):await storage.OpenFileBookmarkAsync(bookmark);
            target??=folder?await storage.TryGetFolderFromPathAsync(new Uri(local.Path)):await storage.TryGetFileFromPathAsync(new Uri(local.Path));
            using(target)
                if(target==null||!await top.Launcher.LaunchFileAsync(target))throw new IOException("Не удалось открыть выбранный объект. Проверьте доступ к нему.");
#endif
        }
        catch(Exception e){contextItems.Children.Add(Label(e.Message.Short(150),"Error"));}
    }

    internal void LinkDialog()
    {
        if(Blocked||!Scene.Writable||Scene.SelectionCount!=1)return;
        var id=Scene.Selected;var data=Data(id);
        var form=Sheet("Ссылка");
        var types=new List<(string Key,string Name)>{("web","Веб-ссылка"),("file","Локальный файл"),
            ("folder","Локальная папка"),("node","Ссылка на узел")};
        if(IsAnswerSource(Scene.Current.SourceIndex))types.Add(("source","Источник ответа ИИ"));
        string type=data.Reference?.Kind??"web";
        var body=new StackPanel();
        var url=Input("Веб-адрес",data.Url,2048);
        var choices=Scene.Map.Nodes.Where(n=>n.Id!=id&&!n.Omitted).ToArray();
        string Name(MapNode n)=>n.Title.Short(40)+(n.Parent<0?"":"  ·  "+Scene.Map.Nodes[n.Parent].Title.Short(26))+"  #"+n.Id;
        var nodes=new ComboBox{ItemsSource=choices.Select(Name).ToArray(),MaxDropDownHeight=280,
            SelectedIndex=Array.FindIndex(choices,n=>n.Id==data.Reference?.Node),Margin=new Thickness(3),
            HorizontalAlignment=HorizontalAlignment.Stretch};
        var selected=ReadTarget(data.Reference);
        var error=Label("","Error");
        void Render()
        {
            body.Children.Clear();error.Text="";
            if(type=="web")
            {
                body.Children.Add(Label("Адрес страницы"));body.Children.Add(url);url.Focus();url.SelectAll();
            }
            else if(type=="node")
            {
                body.Children.Add(Label(choices.Length==0?"На карте пока нет других узлов.":"К какому узлу перейти"));
                body.Children.Add(nodes);
            }
            else if(type=="source")body.Children.Add(Label(Scene.Map.Excerpt(Scene.Current).Short(220),"Ink"));
            else
            {
                bool folder=type=="folder";
                string title=folder?"Выбрать папку…":"Выбрать файл…";
                body.Children.Add(Label(selected?.Path??"Объект доступен на устройстве, где вы его выбрали."));
                body.Children.Add(Tool(title,title,async ()=>{
                    try
                    {
                        var target=await PickTarget(folder);
                        if(target!=null){selected=target;Render();}
                    }
                    catch(Exception ex){error.Text=ex.Message.Short(140);}
                },true));
            }
        }
        int index=Math.Max(0,types.FindIndex(t=>t.Key==type));type=types[index].Key;
        var choice=new ComboBox{ItemsSource=types.Select(t=>t.Name).ToArray(),SelectedIndex=index,Margin=new Thickness(3),
            HorizontalAlignment=HorizontalAlignment.Stretch};
#if WINDOWS
        System.Windows.Automation.AutomationProperties.SetName(choice,"Тип ссылки");
        System.Windows.Automation.AutomationProperties.SetName(nodes,"Узел назначения");
#else
        Avalonia.Automation.AutomationProperties.SetName(choice,"Тип ссылки");
        Avalonia.Automation.AutomationProperties.SetName(nodes,"Узел назначения");
#endif
        choice.SelectionChanged+=(_,_)=>{
            if(choice.SelectedIndex<0)return;
            type=types[choice.SelectedIndex].Key;selected=type==data.Reference?.Kind?ReadTarget(data.Reference):null;Render();
        };
        form.Children.Add(choice);form.Children.Add(body);form.Children.Add(error);Render();
        MapEdit Set(string address="",MapReference? reference=null)=>new("metadata",id,Style:new(Details:
            data with{Url=address,PendingUrl=false,Reference=reference}));
        MapEdit Save()
        {
            if(type=="source")return Set(reference:new("source"));
            if(type=="node")
            {
                if(nodes.SelectedIndex<0)throw new IOException("Выберите узел.");
                return Set(reference:new("node",choices[nodes.SelectedIndex].Id));
            }
            if(type=="web")
            {
                string address=url.Text?.Trim()??"";
                if(!Uri.TryCreate(address,UriKind.Absolute,out var uri)||uri.Scheme is not ("http" or "https"))
                    throw new IOException("Введите адрес с http:// или https://.");
                return Set(address);
            }
            if(selected==null)throw new IOException("Сначала выберите объект.");
            return Set(reference:selected==ReadTarget(data.Reference)?data.Reference:SaveTarget(type,selected));
        }
        FormActions(form,Scene.State.Revision,Save,()=>Set());
    }
}

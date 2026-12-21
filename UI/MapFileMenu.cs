using VibeCoder.Runtime;
#if WINDOWS
using System.Windows.Input;
#else
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Controls.Primitives;
#endif

namespace VibeCoder;

internal sealed partial class AnswerMapPane
{
    Button fileButton=null!;
    Action? fileNew,fileSave;
    Action<BoardInfo>? fileOpen;
    Func<Task<BoardInfo[]>>? fileList;
    Func<string,Task>? fileRename;
    Func<Task>? fileDelete;
    string boardTitle="";
    internal string BoardTitle {get=>boardTitle;set=>boardTitle=value;}

    internal void FileCommands(Action create,Func<Task<BoardInfo[]>> list,Action<BoardInfo> open,Action save,
        string title="",Func<string,Task>? rename=null,Func<Task>? delete=null)
    {
        fileNew=create;fileList=list;fileOpen=open;fileSave=save;
        boardTitle=title;fileRename=rename;fileDelete=delete;
    }

    internal MapAction[] FileActions()
    {
        var items=new List<MapAction>();
        if(Scene.Writable&&fileNew!=null)items.Add(new("Создать карту…",fileNew));
        if(fileList!=null)items.Add(new("Открыть карту…",()=>_=ChooseBoard()));
        if(importDocument!=null&&Scene.Writable)items.Add(new("Импорт…",()=>_=ImportDocument()));
        if(items.Count>0)items.Add(SeparatorAction);
        if(Scene.Writable&&fileSave!=null)items.Add(new(project?"Сохранить":"Сохранить в карты проекта…",fileSave));
        items.Add(new("Сохранить как…",()=>_=SaveAs()));
        if(Scene.Writable&&fileRename!=null)items.Add(new("Переименовать…",RenameBoard));
        items.Add(new("Экспорт…",ExportMenu));
        if(Scene.Writable&&LoadOperations!=null)items.Add(new("История действий…",()=>_=ActivityHistory()));
        if(Scene.Writable&&versions!=null)items.Add(new("История версий…",()=>_=ShowVersions()));
        if(Scene.Writable&&fileDelete!=null)
        {
            items.Add(SeparatorAction);
            items.Add(new("Удалить карту…",DeleteBoard));
        }
        return items.ToArray();
    }

    void ShowFileMenu()
    {
        if(!Blocked)ShowActions(FileActions(),fileButton,"Файл");
    }

    async Task ChooseBoard()
    {
        if(Blocked||fileList==null||fileOpen==null)return;
        var form=Sheet("Открыть карту");
        if(importDocument!=null&&Scene.Writable)form.Children.Add(Tool("Открыть файл…","Открыть .vmap, .xmind или .mm",()=>_=ImportDocument(),true));
        var dialog=overlay;
        var search=Input("Поиск по названию карты","",100);
        form.Children.Add(search);
        var status=Label("Загрузка карт проекта…");form.Children.Add(status);
        var rows=new StackPanel();
        form.Children.Add(new ScrollViewer{Content=rows,MaxHeight=320,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        search.Focus();
        try
        {
            var boards=await fileList();
            if(dialog!=overlay)return;
            void Draw()
            {
                rows.Children.Clear();
                foreach(var board in boards.Where(b=>b.Title.Contains(search.Text?.Trim()??"",StringComparison.OrdinalIgnoreCase)))
                {
                    var row=Tool("",board.Title,()=>{CloseOverlay();fileOpen(board);});
                    row.HorizontalAlignment=HorizontalAlignment.Stretch;row.HorizontalContentAlignment=HorizontalAlignment.Stretch;
                    var info=new StackPanel();
                    info.Children.Add(Label(board.Title,"Ink",true));
                    info.Children.Add(Label((board.Pinned?"Закреплена · ":"")+board.Updated.ToLocalTime().ToString("dd.MM.yyyy HH:mm")+" · Источников "+board.Count));
                    row.Content=info;rows.Children.Add(row);
                }
                status.Text=boards.Length==0?"В этом проекте ещё нет карт.":rows.Children.Count==0?"Совпадений нет.":"Карты проекта";
            }
            search.TextChanged+=(_,_)=>Draw();
            search.KeyDown+=(_,e)=>{
                if(e.Key!=Key.Enter||rows.Children.Count!=1)return;
                var match=boards.Single(b=>b.Title.Contains(search.Text?.Trim()??"",StringComparison.OrdinalIgnoreCase));
                e.Handled=true;CloseOverlay();fileOpen(match);
            };
            Draw();
        }
        catch(Exception ex){status.Text=ex.Message.Short(180);}
    }

    void RenameBoard()
    {
        if(Blocked||fileRename==null)return;
        var form=Sheet("Переименовать карту",368);
        var title=Input("Название карты",boardTitle,100);
        form.Children.Add(title);
        var error=Label("","Error");form.Children.Add(error);
        var row=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
        async Task Save()
        {
            if(editorBusy)return;
            var value=title.Text?.Trim()??"";
            if(value.Length==0||value.Any(char.IsControl)){error.Text="Введите название карты.";title.Focus();return;}
            if(value==boardTitle){CloseOverlay();return;}
            if(await FileChange(()=>fileRename(value),error))boardTitle=value;
        }
        row.Children.Add(Tool("Отмена","Отменить переименование",CloseOverlay));
        row.Children.Add(Tool("Сохранить","Сохранить название",()=>_=Save(),true));
        form.Children.Add(row);
        title.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;_=Save();}};
        title.Focus();title.SelectAll();
    }

    void DeleteBoard()
    {
        if(Blocked||fileDelete==null)return;
        var form=Sheet("Удалить карту?",380);
        form.Children.Add(Label("Карта «"+boardTitle+"» будет удалена из проекта. Исходные материалы сохранятся.","Ink"));
        var error=Label("","Error");form.Children.Add(error);
        var row=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
        row.Children.Add(Tool("Отмена","Оставить карту",CloseOverlay));
        var remove=Tool("Удалить","Подтвердить удаление карты",()=>_=FileChange(fileDelete,error));
        remove.Foreground=color("Error");row.Children.Add(remove);form.Children.Add(row);
    }

    async Task<bool> FileChange(Func<Task> run,TextBlock error)
    {
        if(editorBusy)return false;
        editorBusy=true;
        try{await run();}
        catch(Exception ex){error.Text=ex.Message.Short(160);return false;}
        finally{editorBusy=false;}
        CloseOverlay();return true;
    }
}

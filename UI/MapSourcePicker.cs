using VibeCoder.Runtime;
#if !WINDOWS
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
#endif

namespace VibeCoder;

internal sealed partial class AnswerMapPane
{
    List<MapMaterial> SourcePicker(StackPanel form)
    {
        var selected=new List<MapMaterial>();
        var picks=new StackPanel();var choices=new StackPanel();
        var error=Label("","Error");
        var query=Input("Фильтр материалов","",160);
        var path=Input("Путь в проекте или ключ Jira","",1024);
        var first=Input("Первая строка","",8);var last=Input("Последняя строка","",8);
        var repo=Input("Репозиторий относительно проекта","",512);
        var picker=new StackPanel();
        picker.Children.Add(Label("Выберите конкретные материалы. Перед отправкой проверьте содержимое на секреты."));
        var modes= new[]{"Диалоги","Заметки","Jira","Файлы и Markdown","Структура каталога","История Git","Карты"};
        var type=new ComboBox{ItemsSource=modes,SelectedIndex=0,HorizontalAlignment=HorizontalAlignment.Stretch,MinHeight=32};
        picker.Children.Add(type);picker.Children.Add(query);picker.Children.Add(path);
        var range=Columns((Label("Строки"),1),(first,1),(last,1));picker.Children.Add(range);
        picker.Children.Add(repo);
        int generation=0;bool opened=false;
        var commands=new WrapPanel();
        commands.Children.Add(Tool("Загрузить список","Получить доступные материалы",()=>_=List()));
        var use=Tool("Добавить","Добавить указанный материал",()=>_=Pick(new(type.SelectedIndex switch{2=>"issue",3=>"file",4=>"folder",_=>"git"},
            (type.SelectedIndex==5?repo.Text:path.Text)?.Trim()??"",query.Text?.Trim()??"")),true);
        commands.Children.Add(use);picker.Children.Add(commands);picker.Children.Add(error);
        picker.Children.Add(new ScrollViewer{Content=choices,MaxHeight=180,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        void Toggle()
        {
            opened=!opened;Show(picker,opened);
            if(opened)RefreshSource();
        }
        void RefreshSource()
        {
            generation++;int i=type.SelectedIndex;
            choices.Children.Clear();error.Text="";
            Show(path,i is 2 or 3 or 4);Show(range,i==3);Show(repo,i==5);Show(use,i is >=2 and <=5);
            if(i==2)error.Text="Ключ Jira или сохранённая задача";
            if(i is 3 or 4)error.Text="Путь от корня проекта. Пустой диапазон означает весь файл.";
            if(i==5)error.Text="Фильтр коммитов и путь к репозиторию. Оставьте путь пустым для корня.";
            if(i is 0 or 1 or 6)_=List();
        }
        type.SelectionChanged+=(_,_)=>{path.Text=first.Text=last.Text=query.Text="";RefreshSource();};
        void Draw()
        {
            picks.Children.Clear();
            foreach(var item in selected.ToArray())
                picks.Children.Add(Columns((Label(item.Title.Short(48)+" · "+item.Text.Length+" симв.","Brand"),1),
                    (Tool("×","Убрать материал",()=>{selected.Remove(item);Draw();}),0)));
        }
        async Task Pick(BoardRef item)
        {
            if(BuildService==null)return;
            try
            {
                static int Number(string? text)=>string.IsNullOrWhiteSpace(text)?0:int.TryParse(text,out int n)&&n>0?n:throw new IOException("Проверьте номера строк.");
                var data=await MapMaterial.Load(BuildService,item,Number(first.Text),Number(last.Text));
                if(selected.Count>=32||selected.Sum(s=>s.Text.Length)+data.Text.Length>2_000_000)throw new IOException("Выберите меньше материалов или укажите диапазон.");
                if(data.Text.Length==0)throw new IOException("Нет данных по этому запросу.");
                if(!selected.Contains(data))selected.Add(data);
                error.Text="";Draw();
            }
            catch(Exception e){error.Text=e.Message.Short(180);}
        }
        async Task List()
        {
            if(BuildService==null)return;
            int id=++generation;int mode=type.SelectedIndex;
            string filter=query.Text?.Trim()??"";
            choices.Children.Clear();
            try
            {
                Request request=mode switch{
                    3 or 4=>new("folder",Text:path.Text?.Trim()??"",Title:filter),5=>new("link-repos"),
                    6=>new("board-list"),_=>new("board-options")};
                var reply=await BuildService.Call(request);
                if(id!=generation)return;
                if(reply.Error!="")throw new IOException(reply.Error);
                void Option(string caption,Action run)
                {
                    if(!caption.Contains(filter,StringComparison.OrdinalIgnoreCase)&&mode!=5)return;
                    var row=Tool(caption.Short(56),caption,run);row.HorizontalAlignment=HorizontalAlignment.Stretch;
                    row.HorizontalContentAlignment=HorizontalAlignment.Left;choices.Children.Add(row);
                }
                foreach(var option in reply.Options??[])
                    if(option.Ref.Kind==(mode==0?"chat":mode==1?"note":"jira"))Option(option.Title,()=>_=Pick(option.Ref));
                foreach(var board in reply.Boards??[])if(board.Id!=BuildKey)Option(board.Title,()=>_=Pick(new("board",board.Id)));
                foreach(var entry in reply.Entries??[])
                {
                    if(!MapMaterial.SafePath(entry.Path)||mode==4&&!entry.Directory)continue;
                    Option(entry.Path,()=>{
                        path.Text=entry.Path;
                        if(entry.Directory)_=List();
                    });
                }
                foreach(var item in reply.Link?.Repos??[])Option(item.Name,()=>repo.Text=item.Id);
                if(choices.Children.Count==0)choices.Children.Add(Label("Нет доступных материалов"));
            }
            catch(Exception ex){if(id==generation)error.Text=ex.Message.Short(160);}
        }
        var toggle=Tool("＋ Материалы проекта","Выбрать материалы для анализа",Toggle,true);
        form.Children.Add(toggle);form.Children.Add(picks);form.Children.Add(picker);
        Show(picker,false);return selected;
    }
}

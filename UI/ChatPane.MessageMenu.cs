using VibeCoder.Runtime;

namespace VibeCoder;

internal sealed partial class ChatPane
{
    LinkMenuItems MessageMenu(Entry entry,Func<string> selection)
    {
        var menu=new LinkMenuItems(this);
        if(d.Research?.LastOrDefault(e=>e.Item.Message==entry.At) is {} found)
            menu.Add("Карта анализа","\uE8FD",()=>ShowAnalysis(found.Item));
        if(IsAction(entry))
        {
            menu.Add("Объяснить","\uE946",()=>ExplainAction(entry));
            menu.Separate();
        }
        menu.Add("Копировать","\uE8C8",()=>Clipboard.SetText(selection()));
        var notes=menu.Add("В заметку","\uE70F",()=>{});
        menu.Add("Создать заметку","\uE710",()=>host.Note(selection(),d.Ticket,d.Title.Short(48)),notes);
        notes.SubmenuOpened+=(_,_)=>{
            while(notes.Items.Count>1)notes.Items.RemoveAt(1);
            foreach(var note in host.Pages.Where(x=>x.Kind==Kind.Note&&x.Folder==d.Folder).OrderByDescending(x=>x.Updated))
                menu.Add(note.Title.Short(55),"",()=>{
                    note.Body+="\n\n"+d.Agent+"  ·  "+d.Title+"\n"+selection();
                    host.Open(note);
                },notes);
        };
        var forward=menu.Add("Передать","\uE72A",()=>{});
        foreach(var name in MainWindow.Agents)
            menu.Add(name,"",()=>host.Chat(name,selection(),d.Ticket),forward).Icon=Logo(name,16);
        return menu;
    }

    void ExplainAction(Entry entry)
    {
        var info=ActionExplanation.From(entry.Role,entry.Text,entry.RunningTool,entry.ImportedPictures?.Length??0);
        var engine=MapEngine.For(d);
        var dialog=Dialog(Window.GetWindow(this),"Объяснение действия",640,450);
        var stop=new CancellationTokenSource();
        dialog.Closed+=(_,_)=>{stop.Cancel();stop.Dispose();};
        var layout=new DockPanel();
        var buttons=new DockPanel{Margin=new Thickness(0,12,0,0)};
        buttons.Place(Btn("Закрыть",dialog.Close,"Tile"),System.Windows.Controls.Dock.Right);
        var ask=Btn("Подробнее у "+engine.Agent,()=>{},"Solid","Отправить показанный фрагмент для отдельного разбора · "+engine.Caption);
        ask.HorizontalAlignment=HorizontalAlignment.Left;
        buttons.Children.Add(ask);layout.Place(buttons,System.Windows.Controls.Dock.Bottom);
        var body=new StackPanel();
        body.Children.Add(Text("Что делает команда",16,"Ink",true));
        var summary=Text(info.Summary,14);summary.Margin=new Thickness(0,6,0,8);body.Children.Add(summary);
        body.Children.Add(Text(info.Outcome,13,"Brand",true));
        var answer=new Border{Margin=new Thickness(0,10,0,10)};
        body.Children.Add(answer);
        body.Children.Add(Text("Данные из журнала",13,"Muted",true));
        var log=Box(info.Record,true);
        log.IsReadOnly=true;log.MaxHeight=185;log.MinHeight=52;log.Margin=new Thickness(0,6,0,10);
        log.FontFamily=new FontFamily("Consolas");log.FontSize=13;
        body.Children.Add(log);
        body.Children.Add(Text("Для подробного разбора агент получит только показанный фрагмент. Запрос расходует токены и не попадёт в основной диалог.",12,"Muted"));
        var scroll=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        layout.Children.Add(scroll);dialog.Content=new Border{Child=layout,Background=Paint("Paper"),Padding=new Thickness(20,16,20,16)};
        ask.Click+=async (_,_)=>{
            ask.IsEnabled=false;
            answer.Child=Text("Агент разбирает действие…",13,"Brand");scroll.ScrollToHome();
            var token=stop.Token;
            try
            {
                var response=await info.Ask(engine,host.Pref,token);
                if(!token.IsCancellationRequested)answer.Child=new MarkdownView(response,true);
            }
            catch(Exception ex)
            {
                if(token.IsCancellationRequested)return;
                answer.Child=Text(ex.Message.Short(240),13,"Error");ask.IsEnabled=true;
            }
        };
        dialog.Show();
    }
}

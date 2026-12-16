namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task ChatMaterialChecks(MainWindow w,CancellationToken cancel)
    {
        var dark=w.Pref.Dark;
        var folder=Directory.CreateDirectory(Path.Combine(App.DataDir,"Chat materials")).FullName;
        w.Switch(folder);w.Pref.Dark=true;w.ApplyTheme();
        var chat=w.Add(new PageState{Agent="Codex",Kind=Kind.Chat,Title="Варианты интерфейса",Direct=true});
        var other=w.Add(new PageState{Agent="Codex",Kind=Kind.Chat,Title="Отдельный диалог",Direct=true});
        var sideTab=new SideTab();
        chat.SideTabs.Add(sideTab);var side=w.CreateSideChat(chat,sideTab);
        ResultFile Picture(string title,string path)
        {
            var location=Path.Combine(folder,title+".png");
            File.Copy(Path.Combine(Out,File.Exists(Path.Combine(Out,path+".png"))?path+".png":"start.png"),location,true);
            return Results.Local(location,folder)!;
        }
        var a=Picture("Исходное окно","start");
        var b=Picture("Настройки","settings-GitTab");
        var c=Picture("Панель диалога","settings-git-1");
        var answer=Picture("Готовый макет","settings-git-3");
        var source=Path.Combine(folder,"Пояснения.txt");File.WriteAllText(source,"Требования к интерфейсу");
        var reference=ChatMaterials.Picked(source,folder)!;
        chat.History.Add(new Entry("Вы","Посмотри, как устроена панель.",DateTime.Now,File:a){ExtraImages=[b,c]});
        chat.Add("Codex","Первый вариант\n\n~~~html\n<h1>Проект</h1>\n~~~");
        for(int i=0;i<42;i++)chat.Add("Команда","Служебное сообщение");
        chat.History.Add(new Entry("Вы","Покажи обновлённый вариант.",DateTime.Now,File:a));
        Results.Record(chat,answer);
        chat.Add("Codex","Подготовил макет и описание изменений.\n\n![Макет](Готовый%20макет.png)");
        chat.ChatSources=[reference];
        side.Add("Вы","Предложи альтернативу.");
        side.Add("Codex","~~~html\n<h1>Боковой</h1>\n~~~");
        var sideResult=w.ResultTab(new ResultFile("Эскиз.md","markdown",Source:"Сбоку"),side);
        w.ResultTab(new ResultFile("Чужой.txt","text",Source:"Из другой ветки"),other);
        w.ResultTab(new ResultFile("Отдельный.txt","text",Source:"Проект"));
        var written=w.ResultTab(new ResultFile("Описание.md","markdown",Source:"Текст"),chat);
        written.Body="Отредактированная версия";
        var first=await ChatMaterials.Read(w,chat,cancel);
        Check(first.Outputs.Count==3&&first.Outputs.Any(x=>x.File.Format=="html")&&first.Outputs.Count(x=>x.File==answer)==1,
            "collect chat outputs across pages and deduplicate Markdown and result events");
        Check(first.Outputs.Any(x=>x.Document==written)&&first.Sources.Count==4&&first.Sources.Any(x=>x.File==reference),
            "keep edited results, attachments and explicit sources separate");
        var second=await ChatMaterials.Read(w,side,cancel);
        Check(second.Outputs.Count==2&&second.Outputs.Any(x=>x.Document==sideResult)&&sideResult.ParentChat==side.Id&&second.Sources.Count==0,
            "independent materials for a side conversation");
        w.ResultTab(reference,chat,fromSources:true);
        Check((await ChatMaterials.Read(w,chat,cancel)).Outputs.Count==3,"source preview does not become an output");
        w.Flush();
        Check(w.Db.Load().Single(p=>p.Id==chat.Id).ChatSources?.Single()==reference,"persist file references with conversation");
        w.Pref.Dark=dark;w.ApplyTheme();
    }
}

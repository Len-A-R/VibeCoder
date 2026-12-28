using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Threading;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task ActionChecks(MainWindow w,CancellationToken cancel)
    {
        async Task Layout(){await w.Dispatcher.InvokeAsync(w.UpdateLayout,DispatcherPriority.ApplicationIdle);}
        var folder=Directory.CreateDirectory(Path.Combine(App.DataDir,"work")).FullName;
        await Capture(w,"action-fixture");
        var png=File.ReadAllBytes(Path.Combine(Out,"action-fixture.png"));
        var path=Path.Combine(folder,"Проверка формы.png");
        File.WriteAllBytes(path,png);
        var live=new PageState{Agent="Codex",Kind=Kind.Chat,Folder=folder,Busy=true};
        var turn=new Turn(live,w.Pref,"",cancel,_=>false,_=>{});
        turn.Tool("Просмотр","frame");
        Codex.ImageViewed(turn,new JsonObject{["type"]="imageView",["id"]="frame",["path"]=new Uri(path).AbsoluteUri});
        File.WriteAllText(path,"replaced");
        var saved=live.History.Single().ImportedPictures?.Single();
        Check(saved!=null&&saved.Name=="Проверка формы.png"&&File.ReadAllBytes(saved.Location).SequenceEqual(png),
            "imageView archives a file URI before the original changes");
        Check(Results.BlockFile(live,new JsonObject{["type"]="imageView",["path"]=new Uri(Path.Combine(Out,"action-fixture.png")).AbsoluteUri})==null,
            "imageView cannot import unrelated local paths");
        w.Pref.Dark=true;w.ApplyTheme();
        await Capture(w,"action-dark");
        var second=File.ReadAllBytes(Path.Combine(Out,"action-dark.png"));
        var session=Guid.NewGuid().ToString();
        var now=DateTime.Now;
        var log=Directory.CreateDirectory(Path.Combine(App.DataDir,"sessions")).FullName;
        string Result(string kind,DateTime timestamp)=>JsonSerializer.Serialize(new{type="response_item",timestamp,
            payload=new{type=kind,output=new[]{png,second}.Select(bytes=>new{type="input_image",image_url="data:image/png;base64,"+Convert.ToBase64String(bytes)})}});
        File.WriteAllLines(Path.Combine(log,"rollout-test-"+session+".jsonl"),
            [JsonSerializer.Serialize(new{type="session_meta",payload=new{id=session}}),
                Result("message",now.AddSeconds(-20)),Result("custom_tool_call_output",now.AddSeconds(-10))]);
        var cursor=new LocalHistory.ActionCursor();
        List<Entry> ReadNext()=>LocalHistory.ActionImages(App.DataDir,session,now.AddMinutes(-1),now,cancel,cursor);
        Check(ReadNext().Count==1&&ReadNext().Count==0,"live tool journal does not replay frames");
        var other=Path.Combine(log,"rollout-test-"+session+".jsonl");
        string partial=Result("function_call_output",now.AddSeconds(-1));
        File.AppendAllText(other,partial[..250]);
        Check(ReadNext().Count==0,"incomplete image record waits for the next update");
        File.AppendAllText(other,partial[250..]+Environment.NewLine);
        Check(ReadNext().Count==1&&ReadNext().Count==0,"completed image record appears exactly once");
        var chat=new PageState{Agent="Codex",Title="Проверка интерфейса",Kind=Kind.Chat,Folder=folder,Session=session};
        chat.History.Add(new Entry("Вы","Проверь светлую и тёмную темы.",now.AddSeconds(-30)));
        chat.History.Add(new Entry("Команда","dotnet build -c Release",now.AddSeconds(-25)));
        chat.History.Add(new Entry("Команда","VibeCoder.exe --self-test",now.AddSeconds(-18)));
        chat.History.Add(new Entry("Codex","Проверил итоговые снимки.",now));
        var home=Environment.GetEnvironmentVariable("CODEX_HOME");
        try
        {
            Environment.SetEnvironmentVariable("CODEX_HOME",App.DataDir);
            w.Add(chat);w.Arrange([chat],false);await Layout();
            var pane=(ChatPane)w.Dock.ActiveContent;
            await pane.AnswerRecovery.WaitAsync(cancel);await Layout();
            var group=Descendants<Expander>(pane.ConversationScroll).Single(x=>x.Tag is Entry);
            var images=Descendants<Expander>(pane.ConversationScroll).Single(x=>x.Tag as string=="ImageReviews");
            Check(!images.IsExpanded&&!group.IsExpanded&&images.Header.ToString()!.Contains("Просмотр изображений"),
                "image review and commands have separate collapsed sections");
            group.IsExpanded=true;await Layout();
            var rows=Descendants<Expander>(group).Where(x=>x.Tag is int).ToArray();
            Check(rows.Length==2&&rows.All(r=>!r.IsExpanded)&&chat.History.Count==4&&!Descendants<ChatThumbnail>(group).Any(),
                "only commands count as actions and history indexes are preserved");
            group.IsExpanded=false;images.IsExpanded=true;await Layout();
            ChatThumbnail[] Photos()=>Descendants<ChatThumbnail>(pane.ConversationScroll).ToArray();
            await WaitForRepo(()=>Photos().Count(p=>p.Decoded)==2,"both recovered frames decode once in the image section",cancel);
            await Capture(w,"chat-action-images");
            Photos()[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitForRepo(()=>pane.Gallery is {LoadedImage:true,Count:2},"action thumbnails open the gallery with navigation",cancel);
            pane.Gallery!.Close();
            chat.Add("Вы","Посмотри один снимок.");
            chat.History.Add(new Entry("Команда","Просмотр изображения · Форма",now.AddMinutes(1),true){ImportedPictures=[saved!]});
            chat.Add("Codex","Снимок проверен.");
            await Layout();
            var sections=Descendants<Expander>(pane.ConversationScroll).Where(x=>x.Tag as string=="ImageReviews").ToArray();
            Check(sections.Length==2&&sections[0].IsExpanded&&!sections[1].IsExpanded&&
                Descendants<Expander>(pane.ConversationScroll).Count(x=>x.Tag is Entry)==1,
                "image-only reply adds no empty action group and preserves expanded images on refresh");
        }
        finally{Environment.SetEnvironmentVariable("CODEX_HOME",home);}
        await CheckActionTimeline(w,folder,cancel);
    }
}

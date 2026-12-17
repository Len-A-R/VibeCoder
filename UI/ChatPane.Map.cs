using System.Windows.Automation;
using System.Windows.Threading;
using VibeCoder.Runtime;

namespace VibeCoder;

internal sealed partial class ChatPane
{
    readonly Dictionary<int,MarkdownView> answerViews=[];
    internal SideWorkspace? ParentWorkspace {get;init;}
    Button MapButton(int index,Entry entry,string display)
    {
        var button=Btn("",()=>{
            if(d.MainChat==null)d.SideOpen=true;
            (ParentWorkspace??Workspace)?.ShowMap(d,index,AnswerMap.KeyFor(entry.At,display));
        },"","Карта ответа");
        var line=new StackPanel{Orientation=Orientation.Horizontal};
        line.Children.Add(new System.Windows.Shapes.Path{
            Data=Geometry.Parse("M7 1H13V6H7Z M10 6V10 M3 14V10H17V14 M10 10V14 M1 14H5V18H1Z M8 14H12V18H8Z M15 14H19V18H15Z"),
            Stroke=Paint("Brand"),StrokeThickness=1.35,Stretch=Stretch.Uniform,Width=15,Height=15,Margin=new Thickness(0,0,5,0)});
        line.Children.Add(Text("Карта",12,"Brand",true));
        button.Content=line;AutomationProperties.SetName(button,"Карта ответа");
        return button;
    }

    internal void RevealAnswer(int index,MapNode node)
    {
        selected=-1;
        if(!answerViews.TryGetValue(index,out var view)||view.Visibility!=Visibility.Visible)
        {
            fromEnd=Math.Max(0,d.History.Count-index-PageSize);
            Render();
            if(!answerViews.TryGetValue(index,out view)){host.Info("Исходный ответ недоступен.");return;}
        }
        Dispatcher.InvokeAsync(()=>{
            if(!view.IsLoaded)return;
            scroll.UpdateLayout();view.RevealNode(node,scroll);
        },DispatcherPriority.ContextIdle);
    }

    internal void AskAbout(MapNode node)
    {
        if(d.ReadOnlyHistory||browsing){host.Info("Чтобы задать вопрос, продолжите диалог.");return;}
        if(d.Draft.Length!=0)Insert("\n\n");
        Insert("> "+node.Text.Short(4000).ReplaceLineEndings("\n> ")+"\n\n");
        FocusInput();
    }
}

internal sealed partial class SideWorkspace
{
    internal ChatPane? MainPane {get;init;}
    internal void UpdateMap(string chat,string key,MapState state)
    {
        foreach(var (tab,content) in views)
            if(tab.MapChat==chat&&tab.MapKey==key&&content is Border {Child:AnswerMapPane pane})
                pane.Scene.UpdateState(state);
    }

    internal void ShowMap(PageState source,int index,string key)
    {
        var tab=owner.SideTabs.FirstOrDefault(t=>t.Kind==SideKind.AnswerMap&&t.MapChat==source.Id&&t.MapKey==key);
        if(tab==null)
        {
            tab=NewDestination();
            tab.Kind=SideKind.AnswerMap;tab.MapChat=source.Id;tab.MapIndex=index;tab.MapKey=key;
        }
        Select(tab,false);host.Changed(owner);
    }

    ChatPane? ReturnTo(PageState source)
    {
        if(source==owner)
        {
            if(Expanded)ToggleMaximize();
            if(MainPane is {ActualWidth:<680})owner.SideOpen=false;
            return MainPane;
        }
        var side=owner.SideTabs.FirstOrDefault(t=>t.Chat==source);
        if(side!=null)Select(side,false);
        return ActiveView as ChatPane;
    }

    FrameworkElement BuildMap(SideTab tab)
    {
        var panel=new Border{Child=Text("Строю карту…",13,"Muted"),Padding=new Thickness(8)};
        var chat=owner.SideChats.Prepend(owner).FirstOrDefault(d=>d.Id==tab.MapChat);
        if(chat==null||tab.MapIndex<0||tab.MapIndex>=chat.History.Count||
            chat.History[tab.MapIndex] is not {} entry||entry.Role!=chat.Agent||entry.Commentary)
            return Text("Исходный ответ недоступен.",13,"Muted");
        tab.Caption="Карта · "+entry.At.ToString("HH:mm");
        async Task BuildAsync()
        {
            try
            {
                if(chat==owner&&MainPane!=null)await MainPane.AnswerRecovery;
                var display=ChatPicture.Parts(entry,chat.Agent,chat.Folder).Text;
                var map=await Task.Run(()=>new AnswerMap(display,entry.At,chat.Agent));
                if(!views.ContainsKey(tab))return;
                if(!IsLoaded){panel.Loaded+=OnLoaded;return;}
                if(map.Key!=tab.MapKey)throw new IOException("Ответ изменился. Откройте карту из сообщения заново.");
                var scene=new AnswerMapScene(map,AnswerMaps.Load(host.Db,chat.Id,map),true,edit=>{
                    var state=AnswerMaps.Save(host.Db,chat.Id,map,edit);
                    host.MapUpdated();
                    return Task.FromResult(state);
                });
                panel.Padding=new Thickness(0);
                panel.Child=new AnswerMapPane(scene,()=>host.Pref.Dark,Paint,
                    n=>new MarkdownView(n.Parent<0?n.Title:map.Source.Substring(n.Start,n.Length).Short(4000),true,OpenSource),
                    n=>ReturnTo(chat)?.RevealAnswer(tab.MapIndex,n),chat.ReadOnlyHistory?null:n=>ReturnTo(chat)?.AskAbout(n));
            }
            catch(Exception ex){panel.Child=Text("Карта недоступна. "+ex.Message.Short(),13,"Error");}
        }
        panel.Loaded+=OnLoaded;
        void OnLoaded(object sender,RoutedEventArgs e){panel.Loaded-=OnLoaded;_=BuildAsync();}
        return panel;
    }
}

public partial class MainWindow
{
    internal void MapUpdated()=>session.DeviceRevision++;
}

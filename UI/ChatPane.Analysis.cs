using System.Windows.Automation;
using VibeCoder.Runtime;

namespace VibeCoder;

internal sealed partial class ChatPane
{
    internal Button AnalysisButton {get;private set;}=null!;
    internal void SetAnalysis(AnalysisMode value)
    {
        d.SetAnalysis(value);host.Changed(d);host.Flush();FocusInput();
    }
    void InstallAnalysis(StackPanel controls)
    {
        AnalysisButton=Btn("",()=>Popup(AnalysisButton,Enum.GetValues<AnalysisMode>().Select(value=>
            ((value==d.AnalysisMode?"✓  ":"     ")+AnalysisFrame.Names[(int)value],(Action)(()=>SetAnalysis(value))))));
        AnalysisButton.Padding=new Thickness(5,3,5,3);AnalysisButton.Width=30;
        AnalysisButton.IsEnabled=!d.ReadOnlyHistory;
        controls.Children.Add(AnalysisButton);RefreshAnalysis();
    }
    void RefreshAnalysis()
    {
        var tip="Карта анализа · "+AnalysisFrame.Names[(int)d.AnalysisMode];
        AnalysisButton.ToolTip=tip;AutomationProperties.SetName(AnalysisButton,tip);
        bool enabled=d.AnalysisMode!=AnalysisMode.Off;
        AnalysisButton.Background=enabled?Paint("Tint"):Brushes.Transparent;
        AnalysisButton.Content=new System.Windows.Shapes.Path{
            Data=Geometry.Parse("M7 1H13V6H7Z M10 6V10 M3 14V10H17V14 M10 10V14 M1 14H5V18H1Z M8 14H12V18H8Z M15 14H19V18H15Z"),
            Stroke=Paint(enabled?"Brand":"Muted"),StrokeThickness=1.45,Stretch=Stretch.Uniform,Width=16,Height=16};
    }
    internal void ShowAnalysis(Finding? item=null)
    {
        if(d.Research==null)return;
        (d.MainChat??d).SideOpen=true;
        (ParentWorkspace??Workspace)?.ShowAnalysis(d,item);
    }
    internal AnalysisPanel AnalysisView(PageState page)
    {
        var panel=new AnalysisPanel(page.AnalysisSnapshot()!,()=>host.Pref.Dark,()=>d.SideOpen=false);
        if(!page.ReadOnlyHistory)panel.EnableEditing((through,edit)=>{
            var state=page.EditAnalysis(through,edit);
            host.Changed(page);host.Flush();
            panel.Update(page.AnalysisSnapshot()!);
            return Task.FromResult(state);
        },scene=>{
            scene.OpenProjectLink=OpenSource;
            return new AnswerMapPane(scene,()=>host.Pref.Dark,Paint,n=>new MarkdownView(n.Text,true,OpenSource),_=>{},null,
                expand:()=>Workspace?.ToggleMaximize()){PresentationFolder=page.Folder};
        });
        void Change(object? sender,System.ComponentModel.PropertyChangedEventArgs args)
        {
            if(args.PropertyName==nameof(PageState.Research)&&page.AnalysisSnapshot() is {} frame)panel.Update(frame);
        }
        panel.Loaded+=(_,_)=>{page.PropertyChanged+=Change;panel.Update(page.AnalysisSnapshot()!);};
        panel.Unloaded+=(_,_)=>page.PropertyChanged-=Change;
        panel.Command+=(verb,nodes)=>{
            string note="";
            if(verb=="Добавь замечание")
            {
                if(Ask(host,"Замечание к узлу") is not {Length:>0} value)return;
                note=value;
            }
            var prompt=AnalysisFrame.Prompt(verb,nodes,note);
            if(page.Busy)
            {
                var error=page.EditInputs("enqueue",text:prompt);
                if(error!="")host.Info(error);else host.Flush();
            }
            else{page.Draft+=(page.Draft==""?"":"\n")+prompt;FocusInput();}
        };
        panel.Open+=async item=>{
            try
            {
                if(item.Survey!=null&&item.Status==AnalysisRun.Waiting&&page==d)
                {
                    if(Workspace?.Expanded==true)Workspace.ToggleMaximize();
                    if(!main.IsVisible)d.SideOpen=false;
                    if(SurveyView!=null)SurveyView.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.First));
                    else FocusInput();
                    return;
                }
                if(item.Url!=""){d.SideOpen=true;Workspace?.ShowPage(new(item.Url));return;}
                if(item.Source is {} source)
                {
                    if(source.Kind=="jira"){await host.MapLinks.OpenIssue!(source.Target,item.Title);return;}
                    if(source.Kind=="commit"){host.MapLinks.OpenGit!(source);return;}
                    var reply=await ProjectFiles.Read(page.Folder,new("read-file",Text:source.Target),true,default);
                    if(reply.Error!="")throw new IOException(reply.Error);
                    int first=source.First,last=source.Last;
                    if(source.Hash!="")
                    {
                        var match=CodeAnchor.Locate(source,reply.Live);
                        if(match.State!="exact")host.Info("Привязка устарела · "+source.Caption);
                        if(match.State=="moved"){first=match.First;last=match.Last;}
                    }
                    OpenSource(new(source.Target,first,last));return;
                }
                var entry=page.History.FirstOrDefault(e=>e.At==item.Message);
                if(entry==null)throw new IOException("Сообщение отсутствует в истории.");
                var index=page.History.IndexOf(entry);
                if(entry.ImportedPictures is {Length:>0} pictures){OpenImage(new(index,pictures[0]));return;}
                if(IsAction(entry)){ExplainAction(entry);return;}
                if(page!=d)
                {
                    if(page.MainChat?.SideTabs.FirstOrDefault(t=>t.Chat==page) is {} tab)Workspace?.Select(tab);
                    SidePane?.JumpToQuestion(index);return;
                }
                if(!main.IsVisible)d.SideOpen=false;
                while(index>0&&page.History[index].Role!="Вы")index--;
                JumpToQuestion(index);
            }
            catch(Exception e){host.Info(e.Message.Short());}
        };
        return panel;
    }
}

internal sealed partial class SideWorkspace
{
    internal void ShowAnalysis(PageState page,Finding? item)
    {
        var tab=owner.SideTabs.FirstOrDefault(t=>t.Kind==SideKind.Analysis&&t.MapChat==page.Id);
        if(tab==null){tab=NewDestination();tab.Kind=SideKind.Analysis;tab.MapChat=page.Id;}
        Select(tab,false);
        if(item!=null&&ActiveView is AnalysisPanel panel)panel.Locate(item);
        host.Changed(owner);
    }
}

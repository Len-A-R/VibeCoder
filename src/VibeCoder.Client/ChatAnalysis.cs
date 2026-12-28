using Avalonia;
using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Media;
using Avalonia.Threading;
using VibeCoder.Runtime;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    AnalysisMode researchMode,draftResearch;
    AnalysisFrame? research;
    AnalysisPanel? analysisPanel;
    Button? researchButton;
    readonly Dictionary<DateTime,(Message Message,Control Bubble)> researchMessages=[];
    string openedRun="";
    bool opening;
    void ResetResearch(Conversation? chat)
    {
        researchMode=chat?.Analysis??draftResearch;research=null;analysisPanel=null;openedRun="";opening=false;
        researchMessages.Clear();
    }
    Button ResearchButton(TextBox editor)
    {
        var b=researchButton=ToolButton(Glyph(2,Accent),"Карта анализа",()=>{
            var menu=new ContextMenu();
            foreach(var level in Enum.GetValues<AnalysisMode>())
            {
                var item=new MenuItem{Header=(level==researchMode?"✓  ":"     ")+AnalysisFrame.Names[(int)level]};
                item.Click+=(_,_)=>_=Run(async ()=>{
                    if(editor!=message)return;
                    if(selected=="")draftResearch=level;
                    else
                    {
                        var response=await Call(new("analysis",Id:selected,Analysis:level));
                        if(response==null||editor!=message)return;
                        if(response.Research!=null)
                        {
                            research=response.Research;analysisPanel?.Update(research);
                            if(level!=AnalysisMode.Off)ShowResearch();
                        }
                    }
                    researchMode=level;StyleResearch();if(editor.IsEffectivelyVisible)editor.Focus();
                });
                menu.Items.Add(item);
            }
            menu.Open(researchButton!);
        });
        b.Width=32;b.Padding=new Thickness(4);StyleResearch();return b;
    }
    void StyleResearch()
    {
        if(researchButton==null)return;
        var hint="Карта анализа · "+AnalysisFrame.Names[(int)researchMode];
        AutomationProperties.SetName(researchButton,hint);ToolTip.SetTip(researchButton,hint);
        researchButton.Background=researchMode==AnalysisMode.Off?Brushes.Transparent:Tint;
        researchButton.Content=new Avalonia.Controls.Shapes.Path{Width=17,Height=17,Stretch=Stretch.Uniform,
            Stroke=researchMode==AnalysisMode.Off?Muted:Accent,StrokeThickness=1.5,
            Data=Geometry.Parse("M7 1H13V6H7Z M10 6V10 M3 14V10H17V14 M10 10V14 M1 14H5V18H1Z M8 14H12V18H8Z M15 14H19V18H15Z")};
    }
    void ReadResearch(Conversation chat,Reply reply)
    {
        researchMessages.Clear();
        researchMode=reply.Research?.Mode??chat.Analysis;
        StyleResearch();
        if(reply.Research is not {Events.Length:>0} frame)
        {
            if(filePane?.Child is AnalysisPanel)CloseReference();
            research=null;analysisPanel=null;return;
        }
        research=frame;analysisPanel?.Update(frame);
        var latest=frame.Events[^1].Item;
        if(researchMode!=AnalysisMode.Off&&openedRun!=latest.Run&&(chat.Busy||opening))
        {
            opening=false;openedRun=latest.Run;ShowResearch();
        }
    }
    void ShowResearch(Finding? source=null)
    {
        if(filePane==null||research==null)return;
        if(analysisPanel==null)
        {
            analysisPanel=new(research,()=>dark,CloseReference);
            if(state?.Observer==false&&service is {} target)
            {
                var panel=analysisPanel;
                string chat=selected;
                panel.EnableEditing(async (through,edit)=>{
                    if(disposed||target!=service||selected!=chat)throw new IOException("Откройте диалог заново.");
                    var result=await Call(new("analysis-edit",Id:chat,Map:edit,Version:through.ToString()));
                    if(result?.Research==null||result.Map==null)throw new IOException("Не удалось сохранить карту анализа.");
                    panel.Update(result.Research);
                    return result.Map;
                },scene=>{
                    scene.OpenProjectLink=ShowReference;
                    return new AnswerMapPane(scene,()=>dark,MapBrush,n=>Formatted(n.Text,ShowReference),_=>{},null,
                        expand:compact?null:()=>{mapExpanded=!mapExpanded;ArrangeReading();});
                });
            }
            analysisPanel.Open+=node=>_=Run(()=>OpenEvidence(node));
            analysisPanel.Command+=(command,items)=>_=Run(async ()=>{
                if(message==null)return;
                string text=AnalysisFrame.Prompt(command,items);
                if(!wasBusy||command=="Добавь замечание")
                {
                    message.Text+=(string.IsNullOrEmpty(message.Text)?"":"\n")+text+(command=="Добавь замечание"?". ":"");
                    CloseReference();message.Focus();message.CaretIndex=message.Text.Length;return;
                }
                if(await Call(new("input",Id:selected,Text:text,Input:new("enqueue"))) is {} reply)ShowInputs(state!.Chats.First(c=>c.Id==selected),reply.Inputs);
            });
        }
        fileRequest++;mapExpanded=false;filePane.Child=analysisPanel;filePane.IsVisible=true;ArrangeReading();
        if(source!=null)analysisPanel.Locate(source);
    }
    async Task OpenEvidence(Finding node)
    {
        if(node.Survey!=null&&node.Status=="Ожидает ответа")
        {
            CloseReference();
            if(approval?.Child!=null)approval.BringIntoView();else message?.Focus();
            return;
        }
        if(node.Url!="")
        {
            if(!await LinkWindow().Launcher.LaunchUriAsync(new(node.Url)))Notice("Ссылка недоступна.",true);
            return;
        }
        if(node.Source is {} source)
        {
            if(source.Kind=="code")
            {
                int first=source.First,last=source.Last;
                if(source.Hash!="")
                {
                    var editor=analysisPanel;
                    var reply=await Call(new("read-file",Text:source.Target));
                    if(reply==null||analysisPanel!=editor)return;
                    var match=CodeAnchor.Locate(source,reply.Live);
                    if(match.State!="exact")Notice("Привязка устарела · "+source.Caption,true);
                    if(match.State=="moved"){first=match.First;last=match.Last;}
                }
                ShowReference(new(source.Target,first,last));return;
            }
            if(source.Kind=="jira"&&await host.MapLinks.OpenIssue!(source.Target,node.Title))return;
            if(source.Kind=="commit"&&await Call(new("commit-files",Id:source.Target)) is {} commit)
            {
                host.Choose(source.Caption,Stack(Paragraph(commit.Live),Paragraph(string.Join("\n",commit.Changes?.Select(x=>x.Path)??[]))));return;
            }
            Notice("Источник недоступен в текущем проекте.",true);return;
        }
        if(!researchMessages.TryGetValue(node.Message,out var row)){Notice("Сообщение вне загруженной истории.",true);return;}
        if(node.Image>=0&&row.Message.Files is {Length:>0} files){OpenMaterial(selected,files,node.Image);return;}
        if(node.Kind=="action"){host.Choose(node.Title,Stack(Paragraph(row.Message.Text)));return;}
        CloseReference();Dispatcher.UIThread.Post(()=>row.Bubble.BringIntoView(),DispatcherPriority.Background);
    }
}

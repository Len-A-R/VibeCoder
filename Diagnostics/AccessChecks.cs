using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Threading;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task AccessChecks(MainWindow w,CancellationToken cancel)
    {
        Check(JsonSerializer.Deserialize<PageState>("""{"Edit":true}""")!.Access==AgentAccess.Ask&&
              JsonSerializer.Deserialize<PageState>("""{"Edit":false}""")!.Access==AgentAccess.ReadOnly&&
              new PageState().Access==AgentAccess.ReadOnly,"legacy edit flags migrate without elevating access");
        var chat=new PageState{Agent="Codex",Kind=Kind.Chat,Folder=App.DataDir};
        bool accept=false;
        var picker=new AccessPicker(chat,_=>accept);
        picker.Select(AgentAccess.Ask);picker.Select(AgentAccess.Full);
        Check(chat.Access==AgentAccess.Ask,"full access cancelled");
        accept=true;picker.Select(AgentAccess.Full);
        Check(chat.Access==AgentAccess.Full,"full access requires explicit confirmation");
        chat.Busy=true;picker.Update(false);picker.Select(AgentAccess.Ask);
        Check(!picker.IsEnabled&&chat.Access==AgentAccess.Full,"cannot change active turn permissions");
        chat.Busy=false;chat.Direct=true;picker.Update(false);picker.Select(AgentAccess.Ask);
        Check(!picker.IsEnabled&&chat.Access==AgentAccess.Full,"direct API has no access controls");
        chat.Direct=false;picker.Update(false);
        var map=new (AgentAccess Level,string Sandbox,string Policy,string Reviewer,string Claude,string Kimi)[]
        {
            (AgentAccess.ReadOnly,"read-only","never","user","plan","plan"),
            (AgentAccess.Ask,"workspace-write","on-request","user","manual","default"),
            (AgentAccess.AutoReview,"workspace-write","on-request","auto_review","auto","yolo"),
            (AgentAccess.Full,"danger-full-access","never","user","bypassPermissions","auto")
        };
        using(var rpc=new AgentProcess("Codex",w.Pref,App.DataDir,cancel,"app-server"))
        {
            await rpc.Call("initialize",new {clientInfo=new {name="vibecoder",version="0.5.3"}});
            await rpc.Send(new {method="initialized"});
            foreach(var row in map)
            {
                chat.Access=row.Level;
                var encoded=JsonSerializer.Serialize(chat);
                Check(!encoded.Contains("\"Edit\":")&&JsonSerializer.Deserialize<PageState>(encoded)!.Access==row.Level,
                    "access round trip "+row.Level);
                chat.Session="existing-test-session";
                var resume=Codex.SessionOptions(chat);
                chat.Session="";
                var args=Codex.SessionOptions(chat);
                bool Correct(Dictionary<string,object> a)=>(string)a["sandbox"]==row.Sandbox&&
                    (string)a["approvalPolicy"]==row.Policy&&(string)a["approvalsReviewer"]==row.Reviewer;
                Check(Correct(args)&&Correct(resume)&&resume.ContainsKey("threadId")&&!args.ContainsKey("threadId")&&
                    Claude.PermissionMode(chat.Access)==row.Claude&&Kimi.PermissionMode(chat.Access)==row.Kimi,
                    "all three adapters map "+row.Level);
                // No actual unrestricted client, turn or command is started by these checks.
                if(row.Level==AgentAccess.Full)continue;
                args["ephemeral"]=true;
                var session=await rpc.Call("thread/start",args);
                Codex.VerifyAccess(session,args);
                Check(session["thread"].Str("id")!="","Codex temporary session accepted "+row.Level);
            }
        }
        chat.Access=AgentAccess.ReadOnly;
        bool rejected=false;
        try{Codex.VerifyAccess(JsonNode.Parse("""{"sandbox":{"type":"dangerFullAccess"},"approvalPolicy":"never","approvalsReviewer":"user"}""")!,Codex.SessionOptions(chat));}
        catch(InvalidOperationException){rejected=true;}
        Check(rejected,"reject mismatched effective policy before sending");
        int asks=0;
        var turn=new Turn(chat,w.Pref,"",cancel,_=>{asks++;return accept;},_=>{});
        var request=JsonNode.Parse("""{"permissions":{"network":{"enabled":true}}}""");
        JsonNode? Answer()=>JsonSerializer.SerializeToNode(Codex.Approval(turn,"item/permissions/requestApproval",request));
        Check(Answer()?["permissions"] is JsonObject {Count:0}&&asks==0,"read-only cannot escalate");
        chat.Access=AgentAccess.Ask;accept=false;
        Check(Answer()?["permissions"] is JsonObject {Count:0}&&asks==1,"decline additional permissions");
        accept=true;var grant=Answer();
        Check(grant.Str("scope")=="turn"&&JsonNode.DeepEquals(grant?["permissions"],request?["permissions"])&&asks==2,"limited grant for requested turn only");
        var fresh=w.Chat("Codex");
        await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        var view=Descendants<AccessPicker>(w).First(x=>x.DataContext==fresh&&x.IsVisible);
        for(int i=0;i<200&&!view.IsEnabled;i++)await Task.Delay(100,cancel);
        Check(view.IsEnabled&&fresh.Access==AgentAccess.ReadOnly&&view.Parent is StackPanel {Orientation:Orientation.Horizontal} bar&&bar.Children.OfType<ComboBox>().Count()==2,
            "access picker next to the model and reasoning controls");
        var menu=view.CreateMenu();
        var panel=(FrameworkElement)menu.Child;
        panel.Measure(new Size(450,600));panel.Arrange(new Rect(panel.DesiredSize));panel.UpdateLayout();
        var options=Descendants<Button>(panel).Where(x=>x.Tag is AgentAccess).ToList();
        Check(options.Count==4,"four access levels in chat");
        options.Single(b=>b.Tag is AgentAccess.AutoReview).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(fresh.Access==AgentAccess.AutoReview,"reviewer selection updates dialog");
        w.Flush();
        Check(w.Db.Load().Single(x=>x.Id==fresh.Id).Access==AgentAccess.AutoReview,"per-chat access restored from SQLite");
        Check(w.Chat("Codex",direct:true).Access==AgentAccess.ReadOnly,"new dialog does not inherit elevated access");
        w.Open(fresh);
        var preview=(FrameworkElement)view.CreateMenu().Child;
        preview.Measure(new Size(450,600));preview.Arrange(new Rect(preview.DesiredSize));preview.UpdateLayout();
        CaptureElement(preview,"access-menu");
        await Capture(w,"access-chat");
    }
}

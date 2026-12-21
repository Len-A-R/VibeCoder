using VibeCoder;
using VibeCoder.Runtime;
using System.Text.Json.Nodes;

internal static class MapConversationChecks
{
    sealed class LocalAgent:IAgent
    {
        public string Previous="",Folder="";
        public Task Run(Turn t)
        {
            Previous=t.Doc.Session;Folder=t.Doc.Folder;
            if(Previous=="")t.SaveSession("local-session");
            t.Append("explanation");
            return Task.CompletedTask;
        }
    }

    internal static async Task Run(string root,Action<bool,string> check)
    {
        using var limit=new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var cancel=limit.Token;
        var settings=new Preferences{Folder=root};
        var engine=new MapEngine("Codex","first",false);
        var address=MapConversation.Address("board-a");
        var agent=new LocalAgent();
        var board=AnswerMap.Project("Test",[],[]);
        await MapAnalysis.Ask(board,board.Initial(),engine,new("explain",0,0),settings,cancel,agent,address);
        check(agent.Previous==""&&agent.Folder!=root,"first map question starts isolated");
        await MapAnalysis.Ask(board,board.Initial(),engine with{Model="second"},new("explain",0,0),settings,cancel,agent,address);
        check(agent.Previous=="local-session","question after model change resumes its own map");
        Task<MapConversation> waiting;
        using(var lease=await MapConversation.Open(address,engine,settings,cancel))
        {
            check(lease.Page.Folder==agent.Folder&&lease.Page.Access==AgentAccess.ReadOnly,"same isolated working directory after reopening");
            waiting=MapConversation.Open(address,engine,settings,cancel);
            check(!waiting.IsCompleted,"two prompts to one thread are serialized");
            using var other=await MapConversation.Open(MapConversation.Address("board-b"),engine,settings,cancel);
            using var project=await MapConversation.Open(address,engine,new(){Folder=Path.Combine(root,"other")},cancel);
            using var claude=await MapConversation.Open(address,engine with{Agent="Claude"},settings,cancel);
            using var remote=await MapConversation.Open(MapConversation.Address("board-a","",new(2,true,true)),engine,settings,cancel);
            check(new[]{other,project,claude,remote}.All(x=>x.Page.Session==""&&x.Page.Folder!=agent.Folder),
                "other maps, projects, agents and device grants are isolated");
            check(MapConversation.Address("c","a/b")!=MapConversation.Address("b/c","a"),"no ambiguous chat/map identifiers");
        }
        using(var resumed=await waiting)check(resumed.Page.Session=="local-session","queued prompt receives saved ID");
        foreach(var name in new[]{"Codex","Claude","Kimi"})
        {
            var api=engine with{Direct=true,Agent=name};
            using(var lease=await MapConversation.Open(address,api,settings,cancel))
            {
                check(lease.Page.Session==""&&lease.Prior.Length==0,"API starts independently for "+name);
                for(int i=0;i<10;i++)lease.Complete("request"+i,"answer"+i+" api_key=local-demo-secret");
            }
            using var next=await MapConversation.Open(address,api,settings,cancel);
            next.Page.History.Add(new Entry("Вы","current",DateTime.Now));
            using var request=Api.Build(new Turn(next.Page,settings,"current",cancel,_=>false,next.Remember){MapContext=next.Prior},"fixture");
            var body=await request.Content!.ReadAsStringAsync(cancel);
            var messages=JsonNode.Parse(body)![name=="Codex"?"input":"messages"]!.AsArray();
            check(messages.Count==17&&messages[0].Str("content")=="request2"&&messages.Last().Str("content")=="current"&&
                !body.Contains("local-demo-secret"),"API restores only eight masked pairs before current input for "+name);
        }
    }
}

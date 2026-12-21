using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using VibeCoder;
using VibeCoder.Runtime;

internal static class JiraTreeChecks
{
    static object Row(int id,string status,string category,int? parent=null,int? child=null,int? percent=null,bool epic=false)
    {
        object[] links=id switch{
            2=>[new{type=new{outward="blocks"},outwardIssue=new{key="T-3"}}],
            3=>[new{type=new{outward="blocks"},inwardIssue=new{key="T-2"}},new{type=new{outward="duplicates"},outwardIssue=new{key="X-1"}}],
            _=>[]};
        return new{key="T-"+id,fields=new{summary="Тема "+id,status=new{name=status,statusCategory=new{key=category}},
            issuetype=new{name=epic?"Epic":"Task"},parent=parent==null?null:new{key="T-"+parent},issuelinks=links,
            subtasks=child==null?Array.Empty<object>():[new{key="T-"+child}],progress=new{total=0,progress=0,percent}}};
    }

    sealed class JiraMock(bool fallback=false,bool missing=false):HttpMessageHandler
    {
        public int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancel)
        {
            Calls++;
            string path=request.RequestUri!.AbsolutePath;
            static HttpResponseMessage Ok(object value)=>new(HttpStatusCode.OK){Content=JsonContent.Create(value)};
            if(path.EndsWith("/issue/T-1"))return Ok(Row(1,"Open","new",epic:true));
            if(path.EndsWith("/field"))return Ok(new[]{new{id="customfield_542",schema=new{custom="example:gh-epic-link"}}});
            if(path.Contains("/epic/")&&fallback)return new(HttpStatusCode.NotFound);
            var body=request.Content==null?null:await request.Content.ReadFromJsonAsync<JsonObject>(cancel);
            var query=body.Str("jql");
            if(query.StartsWith("key in"))
            {
                if(missing)return Ok(new{issues=Array.Empty<object>(),startAt=0,total=0});
                return Ok(new{issues=new[]{query.Contains("T-4")?Row(4,"Done","done",2,5):Row(5,"Active","indeterminate",4,percent:37)},startAt=0,total=1});
            }
            if(fallback&&!query.StartsWith("cf[542] = T-1"))throw new Exception("JQL field detection");
            bool first=body!=null?body.Str("startAt")=="0":request.RequestUri.Query.Contains("startAt=0");
            return Ok(new{startAt=first?0:1,total=2,issues=new[]{first?Row(2,"In Development","indeterminate",child:4):Row(3,"Waiting for QA","indeterminate")}});
        }
    }

    internal static async Task Run(Action<bool,string> check)
    {
        const string request="Изучи вот этот эпик https://example.test/browse/T-1 и построй дерево связей между подчинёнными билетами";
        check(JiraTree.Requested(request)=="https://example.test/browse/T-1"&&JiraTree.Requested("Расскажи о Jira T-1")==null,"explicit hierarchy request");
        check(JiraTree.Requested("Построй дерево Jira T-1 и T-2")==null,"multiple Jira keys are not silently reduced to one");
        foreach(bool fallback in new[]{false,true})
        {
            var handler=new JiraMock(fallback);
            using var http=new HttpClient(handler){BaseAddress=new Uri("https://example.test/")};
            var tree=await Jira.ReadTree(http,JiraTree.Requested(request)!,default);
            check(tree.Items.Length==5&&tree.Items[0].Children==2&&tree.Items[3].Parent=="T-4","all Jira pages and nested subtasks · "+(fallback?"Epic Link":"agile"));
            check(tree.Links is [{From:"T-2",To:"T-3",Label:"blocks"}]&&tree.External==1,"one directed edge, no external sibling");
            check(tree.Items[3] is {Percent:37,Estimated:false}&&tree.Items[4] is {Percent:80,Estimated:true}&&tree.Items[0].Percent==90,"real percent before estimates and rollup");
            var map=AnswerMap.Project("T-1",[],[]);
            var initial=new MapState();
            initial.Styles[0]=new("T-1","Ручной комментарий",Details:new(Bindings:[new(MapBinding.NewId(),"jira","T-1")]));
            var state=MapJiraTree.Merge(map,initial,tree);
            var view=map.Edited(state);
            check(state.Parents.Count==4&&state.Links.Count==1&&state.Bindings().Count()==5&&
                view.Nodes[3].Parent==2&&state.Styles[0].Comment==initial.Styles[0].Comment,"single root, nested children, all Jira bindings");
            check(state.Styles[3].Details?.Issue?.ProgressText=="37%"&&state.Styles[4].Details?.Issue?.ProgressText=="≈80%","estimated and reported progress distinct");
            var refresh=MapJiraTree.Merge(map,state,tree);
            check(refresh.Parents.Count==4&&refresh.Links.Count==1&&refresh.Bindings().Select(x=>x.Binding.Id)
                .SequenceEqual(state.Bindings().Select(x=>x.Binding.Id)),"repeat merges in place without duplicates");
            var portable=MapFiles.Load(MapFiles.Native(MapDocument.Capture(map,state),_=>[]),"vmap",out _);
            check(portable.State.Styles[4].Details?.Issue?.Percent==80&&
                MapJiraTree.Merge(portable.Root(),portable.State,tree).Parents.Count==4,"progress and keys survive vmap");
            var stateForAgent=initial;
            var tools=new MapCommandSession("plan",map,()=>stateForAgent,(edit,_)=>Task.FromResult(stateForAgent=map.Apply(stateForAgent,edit)),
                MapGrant.Editor|MapGrant.Bind){JiraSource=_=>Task.FromResult(tree)};
            var result=await tools.Execute(new(tools.SessionId,"read",1,"map_get_jira_tree",new()),default);
            check(result.Success&&result.Data!["items"]!.AsArray().Count==5&&stateForAgent.Revision==0,"read Jira hierarchy through agent tool");
            var imported=await tools.Execute(new(tools.SessionId,"write",2,"map_import_jira_tree",new()),default);
            check(imported.Success&&stateForAgent.Parents.Count==4&&stateForAgent.Links.Count==1,"one tool imports the entire tree");
            var blocked=new MapCommandSession("plan",map,()=>stateForAgent,(_,_)=>throw new Exception("write forbidden"),MapGrant.Read)
                {JiraSource=_=>Task.FromResult(tree)};
            check(!(await blocked.Execute(new(blocked.SessionId,"write",1,"map_import_jira_tree",new()),default)).Success,"view permission cannot import");
            int count=handler.Calls;
            try{await Jira.ReadTree(http,"https://other.test/browse/T-1",default);check(false,"wrong origin");}
            catch(IOException){check(handler.Calls==count,"foreign origin never contacted");}
        }
        try
        {
            using var partial=new HttpClient(new JiraMock(missing:true)){BaseAddress=new Uri("https://example.test/")};
            await Jira.ReadTree(partial,"T-1",default);check(false,"missing child");
        }
        catch(IOException){check(true,"missing task fails before applying an incomplete tree");}
    }
}

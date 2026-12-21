using System.Text;
using System.Text.Json.Nodes;
using VibeCoder;
using VibeCoder.Runtime;

internal static class MapProjectChecks
{
    internal static async Task Run(string root,Action<bool,string> check)
    {
        var project=Path.Combine(root,"develop");
        var dir=Directory.CreateDirectory(Path.Combine(project,"Source","Supply")).FullName;
        var unit=Path.Combine(dir,"Order.pas");
        var peer=Directory.CreateDirectory(Path.Combine(project,"Source","SupplyOther")).FullName;
        var outside=Path.Combine(peer,"Other.cs");
        File.WriteAllText(outside,"internal class Other {}");
        File.WriteAllText(Path.Combine(dir,".env.local"),"hidden");
        File.WriteAllText(Path.Combine(dir,"credentials.json"),"hidden");
        File.WriteAllText(Path.Combine(dir,"binary.pas"),"xx\0xx");
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        File.WriteAllText(unit,"unit Order;\r\npassword=demo-test-value\r\nprocedure СоздатьЗаказ;\r\nend.",Encoding.GetEncoding(1251));
        await using var host=new WorkspaceService(Directory.CreateDirectory(Path.Combine(root,"map-project-db")).FullName,new Preferences{Folder=project});
        var map=AnswerMap.Project("Карта",[],[]);
        MapState state=new();
        MapCommandSession Session(MapProjectReader? reader,MapGrant grant=MapGrant.Editor|MapGrant.Code)=>
            new("test",map,()=>state,(edit,_)=>Task.FromResult(state=map.Apply(state,edit)),grant)
            {Project=reader,Verify=async (b,c)=>{
                var file=await host.Call(new("read-file",Text:b.Target),c);
                if(file.Error!="")throw new IOException(file.Error);
                return CodeAnchor.Capture(b.Target,file.Live,b.First,b.Last,b.Id);
            }};
        var full=new MapProjectReader(host,[]);
        var session=Session(full);
        Task<MapReceipt> Ask(string tool,JsonObject args)=>session.Execute(new(session.SessionId,Guid.NewGuid().ToString("N"),session.Next,"map_"+tool,args),default);
        check((await full.Describe(default)).Str("project")=="develop","project comes from the workspace");
        var found=await Ask("project_find",new(){["query"]="Supply"});
        check(found.Success&&found.Data!["entries"]!.AsArray().Any(n=>n.Str("path")=="Source/Supply"),"find module without attachments");
        var listing=await Ask("project_list",new(){["path"]=dir+Path.DirectorySeparatorChar});
        check(listing.Success&&listing.Data!["entries"]!.AsArray().Count==2,"absolute directory, no hidden credentials");
        var hits=await Ask("project_search",new(){["path"]=@"Source\Supply",["query"]="создатьзаказ"});
        check(hits.Success&&hits.Data!["hits"]![0]!["line"]!.GetValue<int>()==3,"case-insensitive CP1251 symbol search");
        var read=await Ask("project_read",new(){["path"]=unit,["first"]=2,["last"]=3});
        check(read.Success&&read.Data.Str("text").Contains("3: procedure СоздатьЗаказ")&&!read.Data.Str("text").Contains("demo-test"),"range is numbered and redacted");
        check(!session.Tools.Any(t=>t.Name=="map_bind_git")&&session.Tools.Any(t=>t.Name=="map_bind_code"),"code binding permission independent of other bindings");
        var binding=await Ask("bind_code",new(){["target"]=unit,["first"]=3,["last"]=3,["nodeId"]="root"});
        check(binding.Success&&state.Bindings().Single().Binding is {Target:"Source/Supply/Order.pas",First:3,Hash.Length:32},"absolute file becomes anchored project-relative binding");
        check((await Ask("bind_code",new(){["target"]=dir,["nodeId"]="root"})).Error?.Message.Contains("map_project_list")==true,"directory binding explains how to open a folder");
        var subset=new MapProjectReader(host,[dir]);
        session=Session(subset);
        check((await subset.Describe(default))["folders"]![0]!.ToString()=="Source/Supply","selection normalized on desktop");
        check(!session.Tools.Any(t=>t.Name=="map_project_history"),"no project-wide history in directory mode");
        check((await Ask("project_list",new())).Data!["entries"]!.AsArray().Count==1,"only the authorized roots are visible");
        check((await Ask("project_read",new(){["path"]=unit})).Success,"selected file available");
        foreach(var path in new[]{outside,Path.Combine(root,"workspace.db"),"../develop/Source/Supply/Order.pas",
            "Source/Supply/credentials.json","Source/Supply/binary.pas","Source/Supply/.env.local"})
            check(!(await Ask("project_read",new(){["path"]=path})).Success,"refuse "+Path.GetFileName(path));
        check(!(await Ask("bind_code",new(){["nodeId"]="root",["target"]=outside})).Success,"bindings cannot bypass scope");
        check(!(await Ask("project_issue",new(){["key"]="DEMO-777"})).Success,"refuse unrelated Jira issue");
        session=Session(full,MapGrant.Read);
        check(session.Tools.All(t=>t.Grant==MapGrant.Read)&&session.Tools.Any(t=>t.Name=="map_project_read"),"read-only map can analyze sources");
        session=Session(null);
        check(!session.Tools.Any(t=>t.Name.StartsWith("map_project_"))&&!(await Ask("project_read",new(){["path"]=unit})).Success,"materials-only run has no browsing tools");
        var request=new Request("map-files",SourceQuery:new("read",[],unit));
        check((await host.Execute(request with{Rights=new(2,true,false)},false,default)).Error!="","remote access requires project file permission");
        check((await host.Execute(request with{Rights=new(2,false,true)},false,default)).Live.Contains("СоздатьЗаказ"),"remote read authorized without Git edits");
    }
}

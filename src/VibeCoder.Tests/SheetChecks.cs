using VibeCoder;
using VibeCoder.Runtime;
using VibeCoder.Server;
using System.Net;

internal static class SheetChecks
{
    internal static async Task Run(string root,Action<bool,string> check)
    {
        var path=Directory.CreateDirectory(Path.Combine(root,"sheets")).FullName;
        var prefs=new Preferences{Folder=path};
        await using var host=new WorkspaceService(path,prefs);
        async Task<Reply> Ask(Request request)
        {
            var result=await host.Call(request);
            if(result.Error!="")throw new IOException(request.Action+" "+request.Text+" "+result.Error);
            return result;
        }
        var first=await Ask(new("board-create",Title:"Книга",Sources:[]));
        string id=first.Id;
        Task<Reply> Open(string key)=>Ask(new("board-open",BoardId:key));
        Task<Reply> Edit(Reply p,MapEdit edit)=>Ask(new("board-edit",BoardId:p.Id,Version:p.Board!.Info.Version,Text:p.Board.Stamp,Map:edit));
        static BoardInfo Home(Reply page)=>page.Board!.Document??page.Board.Info;
        Request Change(Reply p,string op,string title="",string ticket="",int node=0)=>new("board-sheet",Id:p.Id,BoardId:id,
            Text:op,Title:title,Ticket:ticket,Accept:true,Version:SheetBook.Of(Home(p)).Revision,MapVersion:p.Board!.Info.Version,Map:new("sheet",node));
        first=await Edit(first,new("create",0,Style:new("Ветка")));
        first=await Edit(first,new("create",1,Style:new("Разработка",Details:new(Progress:40))));
        var create=Change(first,"new");
        var second=await Ask(create);
        check(second.Id!=id&&Home(second).Book?.Tabs.Length==2&&second.Map!.Parents.Count==0,"legacy board promotes without cloning its tree");
        check((await host.Call(create)).Error!="","stale sheet command rejected");
        check((await Ask(new("board-list"))).Boards!.Single().Id==id,"one document in sidebar");
        second=await Edit(second,new("create",0,Style:new("Другое")));
        var anchor=MapBinding.NewId();
        first=await Edit(first,new("anchor",2,Label:anchor));
        second=await Edit(second,new("bind",1,Binding:new(MapBinding.NewId(),"map",first.Id,"Задача",Node:anchor)));
        check((await Open(id)).Map!.FindAnchor(anchor)==2,"independent versions and persistent node anchor");
        second=await Ask(Change(second,"rename","Тестирование"));
        second=await Ask(Change(second,"reorder",ticket:"0"));
        check(Home(second).Book!.Tabs[0].Title=="Тестирование"&&second.Map!.Styles[1].Title=="Другое","rename and reorder preserve node and key");
        var duplicate=await Ask(Change(second,"duplicate"));
        check(duplicate.Map!.Bindings().Single().Binding.Node==anchor,"duplicate preserves outgoing target");
        var removed=await Ask(Change(duplicate,"delete"));
        check((await host.Call(new("board-open",BoardId:duplicate.Id))).Error!="","deleted sheet unavailable");
        var restored=await Ask(Change(removed,"restore") with{Id=duplicate.Id});
        check(restored.Id==duplicate.Id&&restored.Map!.Bindings().Any(),"trash restores sheet with stable ID");
        var tabs=Home(restored).Book!.Tabs;
        var keys=tabs.Select(t=>t.Id).ToHashSet();
        var sheets=new List<MapSheetData>();
        foreach(var tab in tabs)
        {
            var reply=await Open(tab.Id);
            var doc=MapDocument.Capture(reply.Board!.Build(),reply.Map!,tab.Title,keys);
            sheets.Add(new(tab.Id,tab.Title,doc.State));
        }
        var archive=MapFiles.Native(new("Книга",sheets[0].State,sheets.ToArray()),_=>[]);
        var loaded=MapFiles.Load(archive,"vmap",out _);
        var imported=await Ask(new("board-import",Title:loaded.Title,Sheets:loaded.Sheets));
        var target=imported.Map!.Bindings().Single().Binding;
        check(!keys.Contains(target.Target)&&(await Open(target.Target)).Map!.FindAnchor(target.Node)==2,"v2 import redirects internal task links to new document");
        var split=await Ask(Change(await Open(id),"move","План",node:1));
        check(split.Map!.Styles[0].Title=="Ветка"&&split.Map.FindAnchor(anchor)==1&&
            (await Open(id)).Map!.Bindings().Any(x=>x.Binding.Target==split.Id),"split branch and retain link on original sheet");
        check((await Open(second.Id)).Map!.Bindings().Single().Binding.Target==split.Id,"incoming task follows the moved subtree");
        var copy=await Ask(Change(split,"copy",node:1));
        check(copy.Map!.Styles[0].Title=="Разработка"&&(await Open(split.Id)).Map!.Parents.Count==1,"copy keeps source tree");
        var undone=await Ask(Change(copy,"undo-move"));
        check(undone.Map!.FindAnchor(anchor)==2&&(await Open(second.Id)).Map!.Bindings().Single().Binding.Target==id,"undo restores both sides and incoming links");
        await using var server=new WorkspaceServer(host,IPAddress.Loopback,0);
        await server.Start();
        await using var control=new RemoteWorkspace(server.Connection());
        await using var observer=new RemoteWorkspace(server.Connection(true));
        var remove=Change(undone,"delete");
        check((await observer.Call(remove)).Error!="","remote observer cannot delete sheets");
        var hidden=await control.Call(remove);
        check(hidden.Board?.Document?.Book?.Tabs.Single(t=>t.Id==id).Deleted==true&&hidden.Id!=id,"delete primary sheet remotely without deleting document");
        var remote=await observer.Call(new("board-open",BoardId:hidden.Id));
        check(remote.Board?.Document?.Id==id&&remote.Map!=null,"remote viewer reads other sheet");
        var returned=await control.Call(Change(hidden,"restore") with{Id=id});
        check(returned.Id==id&&returned.Map?.FindAnchor(anchor)==2,"remote recovery retains primary tab and anchors");
        await Ask(new("board-delete",BoardId:id,Version:(await Open(id)).Board!.Info.Version,Accept:true));
        check((await host.Call(new("board-open",BoardId:second.Id))).Error!="","deleting document removes its sheets");
    }
}

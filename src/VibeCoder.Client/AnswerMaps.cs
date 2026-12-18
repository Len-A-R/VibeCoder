using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using VibeCoder.Runtime;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    bool mapExpanded;
    readonly Dictionary<(DateTime At,string Text),Border> mapBodies=[];
    Task OpenAnswerMap(string chat,Message answer)=>OpenMap(chat,[new(answer.Text,answer.At)]);
    async Task OpenMap(string chat,MapSource[] sources)
    {
        if(service==null||state==null||selected!=chat||filePane==null)return;
        int generation=fileRequest;
        var target=service;
        var sourceAgent=agent;
        var map=await Task.Run(()=>AnswerMap.Create(sources,sourceAgent));
        if(generation!=fileRequest||disposed||target!=service||selected!=chat)return;
        var response=await Call(new("map",Id:chat,Text:map.Key,MapKeys:map.Keys));
        if(generation!=fileRequest||disposed||target!=service||selected!=chat||response?.Map==null)return;
        generation=++fileRequest;
        async Task<MapState> Save(MapEdit edit)
        {
            if(generation!=fileRequest||disposed||target!=service||selected!=chat)throw new IOException("Диалог изменился.");
            var result=await Call(new("map-edit",Id:chat,Text:map.Key,Map:edit,MapKeys:map.Keys));
            return result?.Map??throw new IOException("Изменения карты не сохранены. Проверьте подключение и права.");
        }
        DisplayMap(chat,target,new AnswerMapScene(map,response.Map,!state.Observer,Save));
    }

    void DisplayMap(string chat,IWorkspace target,AnswerMapScene scene)
    {
        if(filePane==null)return;
        IBrush BrushFor(string key)=>key switch{"Paper"=>Paper,"Ink"=>Ink,"Tint"=>Tint,"Brand"=>Accent,"Edge"=>Divider,"Error"=>Red,_=>Muted};
        void Jump(MapNode node)
        {
            var answer=scene.Map.Sources[node.SourceIndex];
            if(!mapBodies.TryGetValue((answer.At,answer.Text),out var body)){Notice("Ответ больше не виден в этом диалоге.",true);return;}
            if(mapExpanded||readingLayout?.IsVisible!=true)CloseReference();
            var section=Formatted(answer.Text,ShowReference,node);
            body.Child=section;
        }
        void Question(MapNode node)
        {
            if(message==null)return;
            if(mapExpanded||readingLayout?.IsVisible!=true)CloseReference();
            message.Text+=(string.IsNullOrEmpty(message.Text)?"":"\n\n")+"> "+node.Text.Short(4000).ReplaceLineEndings("\n> ")+"\n\n";
            message.CaretIndex=message.Text.Length;message.Focus();
        }
        mapExpanded=false;
        var view=new AnswerMapPane(scene,()=>dark,BrushFor,
            n=>Formatted(scene.Map.Excerpt(n),ShowReference),
            Jump,state?.Observer==false?Question:null,CloseReference,
            compact?null:()=>{mapExpanded=!mapExpanded;ArrangeReading();});
        MapEngine Engine()
        {
            var c=state?.Chats.FirstOrDefault(x=>x.Id==chat);
            return c==null?new(agent,"",false):new(c.Agent,c.Model,c.Direct);
        }
        var chatItem=state?.Chats.FirstOrDefault(x=>x.Id==chat);
        bool canAnalyze=state?.Observer==false&&(chatItem?.Edit!=true||state.AllowChanges);
        view.Configure(()=>mapBodies.Keys.Select(item=>new MapSource(item.Text,item.At)).ToArray(),
            chosen=>_=Run(()=>OpenMap(chat,chosen)),Engine,!canAnalyze?null:(model,cancel)=>
                MapJobs.RequestSuggestions(target,chat,scene.Map,model,cancel));
        view.FileCommands(()=>host.StartBoard(),async ()=>{
            var reply=await target.Call(new("board-list"));
            if(reply.Error!="")throw new IOException(reply.Error);
            return reply.Boards??[];
        },board=>host.OpenDocument(Maps,board.Id),()=>host.StartBoard(new(chatItem?.Title.Short(90)??"Карта диалога","",
            scene.Map.Sources.Select(p=>new BoardRef("answer",chat,p.Key)).ToArray())));
        view.DocumentCommands(async document=>{
            var result=await target.Call(new("board-import",Title:document.Title,Map:new("import",Snapshot:document.State)));
            if(result.Board==null)throw new IOException(result.Error);
            if(!disposed&&target==service)host.OpenKnownBoard(result.Board.Info);
        },async ()=>{
            var reply=await target.Call(new("map-versions",Id:chat,Text:scene.Map.Key,MapKeys:scene.Map.Keys));
            if(reply.Error!="")throw new IOException(reply.Error);
            return reply.Versions??[];
        });
        filePane.Child=view;
        filePane.IsVisible=true;ArrangeReading();
    }
}

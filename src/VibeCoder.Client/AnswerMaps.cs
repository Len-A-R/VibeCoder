using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using VibeCoder.Runtime;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    readonly Dictionary<(DateTime At,string Text),Material[]> answerPictures=[];
    bool mapExpanded;
    readonly Dictionary<(DateTime At,string Text),Border> mapBodies=[];
    Task OpenAnswerMap(string chat,Message answer)=>OpenMap(chat,[new(answer.Text,answer.At)]);
    async Task OpenMap(string chat,MapSource[] sources,AnswerMapPane.AssistantSession? session=null)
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
        var initial=response.Map;
        var pictures=sources.Select(s=>new MapMedia.Source(chat,answerPictures.GetValueOrDefault((s.At,s.Text)))).ToArray();
        var illustrated=await MapMedia.Prepare(map,initial,pictures,target==local&&!device?project:"",target,state.Browse);
        if(generation!=fileRequest||disposed||target!=service||selected!=chat)return;
        if(illustrated!=null)initial=state.Observer?illustrated:await Save(new("restore",Snapshot:illustrated,Expected:initial.Revision));
        if(generation==fileRequest&&!disposed&&target==service&&selected==chat)
            DisplayMap(chat,target,new AnswerMapScene(map,initial,!state.Observer,Save),session);
    }

    void DisplayMap(string chat,IWorkspace target,AnswerMapScene scene,AnswerMapPane.AssistantSession? session=null)
    {
        if(filePane==null)return;
        IBrush BrushFor(string key)=>key switch{"Paper"=>Paper,"Ink"=>Ink,"Tint"=>Tint,"Brand"=>Accent,"Edge"=>Divider,"Error"=>Red,
            "Code"=>CodePaper,"SyntaxKeyword"=>Keyword,"SyntaxString"=>Quoted,"SyntaxNumber" or "SyntaxConstant"=>Warn,
            "SyntaxFunction"=>Function,"SyntaxType" or "SyntaxProperty"=>Accent,_=>Muted};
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
        scene.OpenProjectLink=ShowReference;
        var view=new AnswerMapPane(scene,()=>dark,BrushFor,
            n=>Formatted(scene.Map.Excerpt(n),ShowReference),
            Jump,state?.Observer==false?Question:null,CloseReference,
            compact?null:()=>{mapExpanded=!mapExpanded;ArrangeReading();});
        view.OpenTarget=host.MapLinks.OpenBoard;view.BuildService=target;view.BuildKey=scene.Map.Key;view.BuildChat=chat;
        if(target==local&&!device)view.PresentationFolder=project;
        MapEngine Engine()
        {
            var c=state?.Chats.FirstOrDefault(x=>x.Id==chat);
            return c==null?new(agent,"",false):new(c.Agent,c.Model,c.Direct);
        }
        var chatItem=state?.Chats.FirstOrDefault(x=>x.Id==chat);
        bool canAnalyze=state?.Observer==false&&(chatItem?.Edit!=true||state.AllowChanges);
        MapSource[] Options()=>mapBodies.Keys.Select(item=>new MapSource(item.Text,item.At)).ToArray();
        if(!state!.Observer)view.Follow(()=>Task.FromResult(AnswerMaps.NewAnswers(scene.Map,Options())
            .Select(s=>new BoardOption(new("answer",chat,s.Key),s.Caption,agent,[])).ToArray()),async refs=>{
            var original=scene.Map;
            var additions=AnswerMaps.NewAnswers(original,Options()).Where(s=>refs.Any(r=>r.Key==s.Key)).ToArray();
            if(disposed||target!=service||selected!=chat||additions.Length!=refs.Length)throw new IOException("Обновите список ответов.");
            var reply=await target.Call(new("map-append",Id:chat,Text:original.Key,MapKeys:original.Keys,Accept:true,
                Map:new("append",Expected:scene.State.Revision),Sources:refs));
            if(reply.Error!="")throw new IOException(reply.Error);
            if(reply.Map==null)throw new IOException("Обновите VibeCoder на компьютере.");
            if(!disposed&&target==service&&selected==chat&&filePane?.Child==view)
                await OpenMap(chat,[..original.Sources,..additions],view.Automation);
        });
        view.ListModels=(model,cancel)=>MapJobs.RequestModels(target,model,cancel);
        view.Configure(Options,
            chosen=>_=Run(()=>OpenMap(chat,chosen)),Engine,!canAnalyze?null:(model,cancel)=>
                MapJobs.RequestSuggestions(target,chat,scene.Map,model,cancel,revision:scene.State.Revision),
                !canAnalyze?null:(model,question,cancel)=>MapJobs.RequestTopic(target,chat,scene.Map,model,question,cancel),session);
        view.FileCommands(()=>host.StartBoard(),async ()=>{
            var reply=await target.Call(new("board-list"));
            if(reply.Error!="")throw new IOException(reply.Error);
            return reply.Boards??[];
        },board=>host.OpenDocument(Maps,board.Id),()=>host.StartBoard(new(chatItem?.Title.Short(90)??"Карта диалога","",
            scene.Map.Sources.Select(p=>new BoardRef("answer",chat,p.Key)).ToArray())));
        view.LoadOperations=async ()=>(await target.Call(new("map-versions",Id:chat,Text:scene.Map.Key,MapKeys:scene.Map.Keys,Accept:true))).Operations??[];
        view.DocumentCommands(async document=>{
            var result=await target.Call(new(document.Sheets==null?"board-import":"board-book-import",Title:document.Title,Map:document.Sheets==null?new("import",Snapshot:document.State):null,Sheets:document.Sheets));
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

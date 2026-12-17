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
    async Task OpenAnswerMap(string chat,Message answer)
    {
        if(service==null||state==null||selected!=chat||filePane==null)return;
        int generation=++fileRequest;
        var target=service;
        var map=await Task.Run(()=>new AnswerMap(answer.Text,answer.At,answer.Role));
        if(generation!=fileRequest||disposed||target!=service||selected!=chat)return;
        var response=await Call(new("map",Id:chat,Text:map.Key));
        if(generation!=fileRequest||disposed||target!=service||selected!=chat||response?.Map==null)return;
        async Task<MapState> Save(MapEdit edit)
        {
            if(generation!=fileRequest||disposed||target!=service||selected!=chat)throw new IOException("Диалог изменился.");
            var result=await Call(new("map-edit",Id:chat,Text:map.Key,Map:edit));
            return result?.Map??throw new IOException("Изменения карты не сохранены. Проверьте подключение и права.");
        }
        DisplayMap(answer,new AnswerMapScene(map,response.Map,!state.Observer,Save));
    }

    void DisplayMap(Message answer,AnswerMapScene scene)
    {
        if(filePane==null)return;
        IBrush BrushFor(string key)=>key switch{"Paper"=>Paper,"Ink"=>Ink,"Tint"=>Tint,"Brand"=>Accent,"Edge"=>Divider,"Error"=>Red,_=>Muted};
        void Jump(MapNode node)
        {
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
            n=>Formatted(n.Parent<0?n.Title:scene.Map.Source.Substring(n.Start,n.Length).Short(4000),ShowReference),
            Jump,state?.Observer==false?Question:null,CloseReference,
            compact?null:()=>{mapExpanded=!mapExpanded;ArrangeReading();});
        filePane.Child=view;
        filePane.IsVisible=true;ArrangeReading();
    }
}

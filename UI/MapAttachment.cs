using VibeCoder.Runtime;

namespace VibeCoder;

// Client-only association. No folder, token or model preference is stored in the document.
internal sealed record MapAttachment(BoardInfo? Info,int Scope=0,int Revision=-1,string Branch="",string Sheet="")
{
    internal string Caption=>Info==null?"Новая карта":Info.Title+(Branch==""?"":"  ›  "+Branch);
    internal static MapAttachment? Active(BoardPanel? panel,bool branch)
    {
        if(panel?.Info is not {} info||panel.Pane?.Scene is not {Writable:true} scene)return null;
        if(!branch)return new(info,Sheet:panel.SheetInfo?.Id??"");
        return scene.SelectionCount==1&&scene.Selected!=0?new(info,scene.Selected,scene.State.Revision,scene.Current.Title.Short(35),panel.SheetInfo?.Id??""):null;
    }
    internal static async Task<BoardInfo> Create(IWorkspace service,string title)
    {
        string name=title.ReplaceLineEndings(" ").Replace('\t',' ').Trim().Short(68);
        var result=await service.Call(new("board-create",Title:name==""?"Новая карта":name,Sources:[]));
        return result.Board?.Info??throw new IOException(result.Error!=""?result.Error:"Не удалось создать карту.");
    }
    internal async Task<AnswerMapPane> Open(Func<string,Task<BoardPanel?>> open)
    {
        if(Info==null)throw new IOException("Сначала создайте карту.");
        var panel=await open(Info.Id)??throw new IOException("Карта недоступна.");
        for(int i=0;i<180&&panel.Pane==null;i++)await Task.Delay(50);
        if(Sheet!=""&&panel.SheetInfo?.Id!=Sheet)await panel.GoSheet(Sheet);
        if(panel.Pane is not {Scene.Writable:true} editor||editor.BuildKey!=(Sheet==""?panel.SheetInfo?.Id:Sheet)||editor.Building!=null)
            throw new IOException("Карта занята или закрыта для изменения.");
        if(Scope!=0&&(editor.Scene.State.Revision!=Revision||!editor.Scene.Valid(Scope)||Sheet==Info.Id&&panel.Info?.Version!=Info.Version))
            throw new IOException("Ветвь изменилась. Выберите её заново.");
        return editor;
    }
}

internal sealed partial class AnswerMapPane
{
    internal Func<string,Task<BoardPanel?>>? OpenTarget;
    internal async Task Separate(MapTask task)
    {
        if(BuildService==null||OpenTarget==null)throw new IOException("Откройте проект для создания карты.");
        var info=await MapAttachment.Create(BuildService,task.Prompt);
        var next=await new MapAttachment(info).Open(OpenTarget);
        await next.RunBuild(task with{Scope=0});
    }
}

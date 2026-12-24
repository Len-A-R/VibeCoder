using VibeCoder.Runtime;
using SkiaSharp;
#if !WINDOWS
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Controls.Primitives;
#endif

namespace VibeCoder;

internal sealed partial class MapRun
{
    internal readonly MapReviewPlan Plan=new();
    internal Guid TaskId=Guid.NewGuid();
    internal bool PendingReview;
}
internal sealed partial class AnswerMapScene
{
    internal Dictionary<int,SKColor>? ReviewColors;
    void PaintReview(SKCanvas canvas)
    {
        if(ReviewColors==null||exporting)return;
        using var paint=new SKPaint{IsAntialias=true,Style=SKPaintStyle.Stroke,StrokeWidth=3/Scale};
        foreach(var (id,color) in ReviewColors)
        {
            if(!Visible(id))continue;
            var rect=Box(id);rect.Inflate(3,3);paint.Color=color;canvas.DrawRoundRect(rect,10,10,paint);
        }
    }
}

internal sealed partial class AnswerMapPane
{
    internal MapReviewPlan? PendingPlan=>runs.LastOrDefault(r=>r.PendingReview)?.Plan;
    internal Func<Task<MapAudit[]>>? LoadOperations;
    static string ActionCaption(string tool)=>tool switch{
        "map_add_node" or "map_add_nodes"=>"Добавление тем","map_update_node"=>"Изменение темы",
        "map_add_relation"=>"Связь","map_delete_node"=>"Удаление ветви","map_add_comment"=>"Комментарий",
        "map_move_node" or "map_reorder_node"=>"Перемещение","map_import_jira_tree"=>"Дерево Jira",
        "style"=>"Содержимое","move"=>"Положение","protect"=>"Защита","restore"=>"Восстановление",
        "accept" or "accept-all"=>"Принятие предложений","undo-task"=>"Отмена операций","redo-task"=>"Повтор операций",_=>tool};
    static string Stats(IEnumerable<MapAudit> actions)
    {
        var cells=actions.SelectMany(a=>a.Patch.Changes).ToArray();
        int Count(string part,bool add)=>cells.Count(c=>c.Key.StartsWith(part+":")&&(add?c.Before:c.After)==null);
        int updated=cells.Count(c=>c.Before!=null&&c.After!=null);
        return $"+{Count("p",true)} тем   +{Count("l",true)} связей   ~{updated} правок   −{Count("p",false)} тем";
    }
    internal async Task ApplyChanges(IEnumerable<MapAudit> steps,bool undo)
    {
        await commitGate.WaitAsync();
        try
        {
            if(!Scene.Writable||Scene.Saving||Scene.Interacting)throw new IOException("Закончите редактирование.");
            var list=steps.OrderBy(a=>a.Revision).ToArray();
            if(list.Length==0)return;
            var patches=(undo?list.Reverse():list).Select(item=>item.Patch);
            var result=MapPatch.Apply(Scene.Map,Scene.State,patches,undo);
            var tag=new MapAuthor(Guid.NewGuid().ToString("N"),"","Пользователь","",list[0].Author.Title,undo?"undo-task":"redo-task");
            await Scene.Edit(new("restore",Snapshot:result,Author:tag));
            if(Scene.Error!="")throw new IOException(Scene.Error);
        }
        finally{commitGate.Release();}
    }
    void Locate(IEnumerable<MapAudit> steps)
    {
        var targets=steps.SelectMany(a=>a.Patch.Topics()).ToHashSet();
        var ids=Scene.Map.Nodes.Where(n=>!n.Omitted&&targets.Contains(Scene.State.Identity(n.Id))).Select(n=>n.Id).ToArray();
        if(ids.Length==0)return;
        CloseOverlay();Scene.FindNode(ids[0]);Scene.Choose(ids);Scene.FitSelection();
        foreach(int id in ids.Take(1))Scene.Flash(id);
    }
    internal async Task ActivityHistory()
    {
        var form=Sheet("История действий",640);
        var dialog=overlay;
        var status=Label("Загрузка…");form.Children.Add(status);
        MapAudit[] history;
        try{history=LoadOperations!=null?await LoadOperations():runs.SelectMany(r=>r.Plan.Steps).ToArray();}
        catch(Exception ex){status.Text=ex.Message.Short(180);return;}
        if(dialog!=overlay)return;
        status.Text=history.Length==0?"Пока нет записанных действий.":"Откройте задачу, чтобы увидеть операции и затронутые темы.";
        var rows=new StackPanel();form.Children.Add(rows);
        var groups=history.OrderByDescending(a=>a.Revision).GroupBy(a=>a.Author.TaskId).ToArray();
        void Page(int offset)
        {
            rows.Children.Clear();
            if(offset>0)rows.Children.Add(Tool("‹ Более новые","Назад",()=>Page(offset-30)));
            foreach(var group in groups.Skip(offset).Take(30))
            {
                var author=group.First().Author;
                var card=new StackPanel();
                var label=author.Agent+" · "+(author.Session==""?ActionCaption(author.Tool):author.Title.Short(48));
                var open=Tool(label,label,()=>{
                    if(card.Children.Count!=0){card.Children.Clear();return;}
                    card.Children.Add(Label(author.Model+"   "+group.First().At.ToLocalTime().ToString("g")+"   ·   "+group.Count()+" оп."));
                    var message=Label("","Error");
                    async Task Change(IEnumerable<MapAudit> items,bool undo)
                    {
                        try{await ApplyChanges(items,undo);CloseOverlay();}
                        catch(Exception ex){message.Text=ex.Message.Short(200);}
                    }
                    WrapPanel Buttons(IEnumerable<MapAudit> items)
                    {
                        var line=new WrapPanel();
                        line.Children.Add(Tool("На карте","Подсветить объекты",()=>Locate(items)));
                        line.Children.Add(Tool("Отменить","Отменить изменения",()=>_=Change(items,true)));
                        line.Children.Add(Tool("Повторить","Повторить изменения",()=>_=Change(items,false)));
                        return line;
                    }
                    card.Children.Add(Buttons(group));card.Children.Add(message);
                    var list=new StackPanel();card.Children.Add(list);
                    void More(int start)
                    {
                        foreach(var step in group.Skip(start).Take(25))
                        {
                            var names=step.Patch.Topics().ToHashSet();
                            string subjects=string.Join(", ",Scene.Map.Nodes.Where(n=>names.Contains(Scene.State.Identity(n.Id))).Take(3).Select(n=>n.Title.Short(26)));
                            var caption=step.At.ToLocalTime().ToString("T")+"  "+ActionCaption(step.Author.Tool)+(subjects==""?"":"\n"+subjects);
                            list.Children.Add(Columns((Label(caption,"Ink"),1),(Buttons([step]),0)));
                        }
                        if(group.Count()>start+25)
                        {
                            Button more=null!;
                            more=Tool("Ещё…","Следующие операции",()=>{list.Children.Remove(more);More(start+25);});
                            list.Children.Add(more);
                        }
                    }
                    More(0);
                },true);
                open.HorizontalAlignment=HorizontalAlignment.Stretch;open.HorizontalContentAlignment=HorizontalAlignment.Left;
                rows.Children.Add(open);rows.Children.Add(Label(Stats(group)));rows.Children.Add(card);
            }
            if(offset+30<groups.Length)rows.Children.Add(Tool("Более ранние ›","Следующая страница",()=>Page(offset+30)));
        }
        Page(0);
    }

    internal void ReviewWork(MapRun run)
    {
        var plan=run.Plan;
        var form=Sheet("Предложения · "+run.TaskSpec.Engine.Agent,700);
        var error=Label("","Error");form.Children.Add(error);
        var summary=Label("");form.Children.Add(summary);
        var preview=new Border{Height=240,ClipToBounds=true,Margin=new Thickness(2)};
        form.Children.Add(preview);
        var controls=new WrapPanel();var list=new StackPanel();int page=0;
        bool original=false;
        void Draw()
        {
            error.Text="";
            summary.Text=$"Выбрано {plan.Included.Count} из {plan.Steps.Count}.  Зелёный — добавление, оранжевый — правка, красный — удаление, синий — связь.";
            try
            {
                var changed=plan.Apply(Scene.Map,Scene.State);
                var state=original?Scene.State:changed;
                var sample=new AnswerMapScene(Scene.Map.Original,state,false,_=>throw new NotSupportedException()){ReviewColors=[]};
                var ids=sample.Map.Nodes.ToDictionary(n=>state.Identity(n.Id),n=>n.Id);
                foreach(int i in plan.Included.Order())
                {
                    var patch=plan.Steps[i].Patch;
                    var color=patch.Changes.Any(c=>c.Key.StartsWith("l:"))?new SKColor(55,135,222):
                        patch.Changes.Any(c=>c.Key.StartsWith("p:")&&c.Before==null)?new SKColor(32,166,107):
                        patch.Changes.Any(c=>c.Key.StartsWith("p:")&&c.After==null||c.Key.StartsWith("x:"))?new SKColor(222,69,69):new SKColor(241,147,44);
                    foreach(var key in patch.Topics())if(ids.TryGetValue(key,out int id))sample.ReviewColors[id]=color;
                }
                var surface=new AnswerMapCanvas(sample,isDark);
                surface.SizeChanged+=(_,_)=>sample.Frame();
                preview.Child=surface;
            }
            catch(Exception e){error.Text=e.Message.Short(200);}
            list.Children.Clear();
            if(page>0)list.Children.Add(Tool("‹ Назад","Предыдущие предложения",()=>{page-=20;Draw();}));
            for(int i=page;i<Math.Min(plan.Steps.Count,page+20);i++)
            {
                int index=i;
                var op=plan.Steps[i];
                var pick=Tool((plan.Included.Contains(i)?"✓  ":"○  ")+(i+1)+"  "+ActionCaption(op.Author.Tool),
                    op.Author.Tool,()=>{plan.Include(index,!plan.Included.Contains(index));Draw();},plan.Included.Contains(i));
                var titles=op.Patch.Changes.Where(c=>c.Key.StartsWith("c:")).Select(c=>
                    System.Text.Json.Nodes.JsonNode.Parse(c.After??c.Before!)?["Title"]?.ToString())
                    .Where(x=>!string.IsNullOrWhiteSpace(x)).Take(3);
                string subjects=string.Join(", ",titles);
                list.Children.Add(Columns((pick,1),(Label((subjects==""?"":subjects.Short(60)+"\n")+Stats([op])),1)));
            }
            if(page+20<plan.Steps.Count)list.Children.Add(Tool("Далее ›","Следующие предложения",()=>{page+=20;Draw();}));
        }
        controls.Children.Add(Tool("До / после","Исходная карта или предложения",()=>{original=!original;Draw();}));
        controls.Children.Add(Tool("Все","Выбрать все",()=>{plan.Included.UnionWith(Enumerable.Range(0,plan.Steps.Count));Draw();}));
        controls.Children.Add(Tool("Снять","Снять выбор",()=>{plan.Included.Clear();Draw();}));
        if(Scene.HasTopic)controls.Children.Add(Tool("Только ветвь","Выбрать изменения в выделенной ветви",()=>{
            var keys=Scene.Branch(Scene.Selected).Select(Scene.State.Identity).ToHashSet();plan.Included.Clear();
            for(int i=0;i<plan.Steps.Count;i++)
                if(plan.Steps[i].Patch.Dependencies().Any(keys.Contains)){plan.Include(i,true);keys.UnionWith(plan.Steps[i].Patch.Topics());}
            Draw();
        }));
        controls.Children.Add(Tool("Принять выбранные","Сохранить одной правкой",()=>_=Accept(),true));
        controls.Children.Add(Tool("Отклонить все","Удалить только предложения",()=>{run.PendingReview=false;CloseOverlay();}));
        form.Children.Add(controls);form.Children.Add(list);Draw();
        async Task Accept()
        {
            if(plan.Included.Count==0||Scene.Saving||editorBusy)return;
            editorBusy=true;
            try
            {
                var result=plan.Apply(Scene.Map,Scene.State);
                MapCommandSession.CheckChanges(Scene.Map,Scene.State,result,MapPatch.Between(Scene.Map,Scene.State,result));
                await Scene.Edit(new("restore",Snapshot:result,Author:plan.Steps[0].Author with{Tool="accept"}));
                if(Scene.Error!="")throw new IOException(Scene.Error);
                run.PendingReview=false;
            }
            catch(Exception e){error.Text=e.Message.Short(200);return;}
            finally{editorBusy=false;}
            CloseOverlay();Scene.FitMap();
        }
    }
}

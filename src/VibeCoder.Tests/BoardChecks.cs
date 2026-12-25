using System.Net;
using VibeCoder;
using VibeCoder.Runtime;
using VibeCoder.Server;

static class BoardChecks
{
    internal static async Task Run(string root,string folder,Action<bool,string> check)
    {
        MapFileChecks.Run(root,check);
        ScenarioChecks.Run(check);
        var empty=AnswerMap.Project("Идеи",[],[]);
        var lists=new AnswerMap("# Дополнительно\n\n**Материал М2** — склад\n\n- Резерв\n  - Заказ А\n- Остаток\n\n**Материал М3** — поставка\n\n1. Заявка А\n2. Заявка Б\n\nИтог",DateTime.UnixEpoch,"Codex");
        check(lists.Nodes[0].Children.SequenceEqual([1,5,8])&&lists.Nodes[1].Children.SequenceEqual([2,4])&&
            lists.Nodes[2].Children.SequenceEqual([3])&&lists.Nodes[5].Children.SequenceEqual([6,7]),
            "paragraph owns its following list, preserving nested lists and subsequent prose");
        check(lists.Nodes[1].Markup?.Runs.First().Mark==TopicMark.Bold&&lists.Nodes[1].EditTitle.StartsWith("**Материал М2**"),"preserve Markdown emphasis on source nodes");
        var rich=AnswerMap.ParseTitle("**Важно** _курсив_ `PN14598-M2-FREE` ~~нет~~ [ссылка](https://example.org)");
        check(rich!=null&&rich.Text=="Важно курсив PN14598-M2-FREE нет ссылка"&&rich.Runs.Any(r=>r.Mark==TopicMark.Code)&&rich.Runs.Last().Url=="https://example.org","parse formatted topic runs");
        var branches=lists.Apply(new(),new("branch-shape",0,2));
        branches=lists.Apply(branches,new("branch-shape",1,3));
        MapStroke? LineOf(int id)=>branches.ResolveBranch(id,lists.Edited(branches).Nodes);
        check(LineOf(3)?.Shape==3&&LineOf(5)?.Shape==2,"inherit closest branch shape through multiple levels");
        var customLine=new MapStroke(0,2,End:2,Width:5,Color:"#88CCFF",Taper:true);
        branches=lists.Apply(branches,new("format",2,Topic:new(Width:213,Branch:customLine)));
        check(LineOf(3)?.Shape==0,"explicit curve overrides inherited angle");
        branches=lists.Apply(branches,new("branch-shape",2,-1));
        check(LineOf(2)==customLine with{Shape=3}&&branches.Format(2).Width==213,"inheriting shape keeps local stroke and node properties");
        branches=System.Text.Json.JsonSerializer.Deserialize<MapState>(System.Text.Json.JsonSerializer.Serialize(branches))!;
        branches=lists.Apply(branches,new("branch-shape",1,1));
        check(LineOf(2)==customLine with{Shape=1}&&LineOf(3)?.Shape==1,"inherited shape follows parent changes after reload");
        branches=lists.Apply(branches,new("reparent",2,5));
        check(LineOf(2)==customLine with{Shape=2}&&LineOf(3)?.Shape==2,"moving an inheriting subtree uses its new parent");
        branches=lists.Apply(branches,new("branch-shape",2,0,Selection:[2,5]));
        check(LineOf(2)==customLine&&LineOf(5)?.Width==0&&LineOf(3)?.Shape==0,"batch branch shape keeps individual stroke settings");
        branches=lists.Apply(branches,new("branch-shape",2,-1,Selection:[2,5]));
        check(LineOf(3)?.Shape==2&&LineOf(2)?.Width==5,"batch inheritance follows the root");
        branches=lists.Apply(branches,new("branch-shape",0,-1));
        check(LineOf(3)?.Shape==0&&LineOf(1)?.Shape==1,"root falls back to default without changing explicit descendants");
        var detachedTopic=lists.Apply(new(),new("detach",2,X:-200,Y:140));
        check(lists.Edited(detachedTopic).Nodes[2].Parent==0&&lists.Layout(detachedTopic)[2]==new MapPoint(-200,140),
            "detach a source topic without losing its anchor");
        var changedParent=lists.Apply(new(),new("reparent",2,5,Item:6,Label:"before"));
        var movedList=lists.Edited(changedParent);
        check(movedList.Nodes[5].Children.SequenceEqual([2,6,7])&&movedList.Nodes[3].Parent==2&&
            movedList.Nodes[2].SourceIndex==0&&movedList.Nodes[2].Start==lists.Nodes[2].Start,"reparent source branch to a later node and preserve anchors");
        var reordered=lists.Apply(changedParent,new("reparent",7,5,Item:2,Label:"before"));
        check(lists.Edited(reordered).Nodes[5].Children.SequenceEqual([7,2,6]),"reorder siblings without renumbering");
        bool cycle=false;
        try{lists.Apply(changedParent,new("reparent",5,3));}catch(IOException){cycle=true;}
        check(cycle,"prevent moving into own descendant");
        var customRoot=lists.Apply(changedParent,new("child",0));
        customRoot=lists.Apply(customRoot,new("reparent",2,9));
        var drop=lists.Apply(customRoot,new("delete",9));
        check(lists.Edited(drop).Nodes[3].Omitted&&lists.Edited(drop).Nodes[2].Omitted,"delete actual moved descendants");
        var cross=lists.Apply(changedParent,new("link",2,6,"проверка"));
        var subtreeCopy=lists.CopyBranches(cross,[2,5]);
        var pasted=lists.Apply(cross,new("paste",1,Fragment:subtreeCopy));
        var pastedTree=lists.Edited(pasted);
        check(subtreeCopy.Topics.Length==5&&pastedTree.Nodes[9].Parent==1&&pastedTree.Nodes[10].Parent==9&&
            pastedTree.Nodes[9].EditTitle==lists.Nodes[5].EditTitle&&pastedTree.Nodes[10].Start==lists.Nodes[2].Start&&
            pasted.Links.Any(e=>e.From==10&&e.To==12),"copy subtree once with source anchors, internal links and Markdown");
        var elsewhere=empty.Apply(new(),new("paste",0,Fragment:subtreeCopy));
        check(elsewhere.Origins.Count==0&&elsewhere.Links.Count==1&&empty.Edited(elsewhere).Nodes[1].SourceIndex==-1,
            "paste across maps without foreign source indices");
        var varied=empty.Initial();
        foreach(int width in new[]{182,324,210,270})
            varied=empty.Apply(varied,new("create",0,Style:new("Строка "+width,Design:new(Width:width))));
        foreach(string axis in new[]{"tree","mind","vertical","outline","auto"})
        {
            var s=empty.Apply(varied,new("arrange",Label:axis));
            var topics=empty.Edited(s).Nodes;
            var measured=MapCard.Measure(topics,s);
            measured[2]=new(null,324,122);
            var positions=empty.Layout(s,axis=="auto",measured);
            double Face(int i)=>axis=="vertical"?positions[i].Y-measured[i].Height/2:
                positions[i].X-Math.Sign(positions[i].X)*measured[i].Width/2;
            check(topics[0].Children.GroupBy(i=>axis=="vertical"?1:Math.Sign(positions[i].X))
                .All(g=>g.Max(Face)-g.Min(Face)<.01),"align incoming topic faces · "+axis);
        }
        var asset=new MapAsset(Guid.NewGuid().ToString("N"),"план.txt","file");
        var exchange=lists.Apply(changedParent,new("metadata",2,Style:new(Details:new(Tag:"Проверка",Url:"https://example.org/",Media:[asset]))));
        exchange=lists.Apply(exchange,new("style",2,Style:exchange.Styles[2] with{Comment="Строка 1\nСтрока 2"}));
        exchange=lists.Apply(exchange,new("link",2,7,"Зависит от"));
        exchange=lists.Apply(exchange,new("fold",2));
        exchange=lists.Apply(exchange,new("appearance",Design:new(Variant:3,Compact:true)));
        var portable=MapDocument.Capture(lists,exchange);
        var packed=MapFiles.Native(portable,_=>"test"u8.ToArray());
        var unpacked=MapFiles.Load(packed,".vmap",out var files);
        var round=unpacked.Root().Edited(unpacked.State);
        check(round.Nodes[2].Parent==5&&round.Nodes[1].Markup!=null&&unpacked.State.Design.Variant==3&&
            unpacked.State.Links.Single().Label=="Зависит от"&&files[asset.Id].SequenceEqual("test"u8.ToArray()),
            "native editable document preserves hierarchy, styling, Markdown, links and attachment data");
        foreach(string ext in new[]{"mm","xmind"})
        {
            var binary=ext=="mm"?MapFiles.FreeMind(lists,exchange):MapFiles.XMind(lists,exchange);
            var imported=MapFiles.Load(binary,ext,out _);
            var modelTree2=imported.Root().Edited(imported.State);
            var item=modelTree2.Nodes.Single(n=>n.Title=="Резерв");
            check(modelTree2.Nodes.Count==lists.Nodes.Count&&modelTree2.Nodes[item.Parent].Title.StartsWith("Материал М3")&&
                imported.State.Folded.Contains(item.Id)&&imported.State.Styles[item.Id].Comment=="Строка 1\nСтрока 2"&&
                imported.State.Styles[item.Id].Details?.Url=="https://example.org/"&&imported.State.Links.Single().From==item.Id,
                "exchange round trip preserves branches, notes, web links and relationships · "+ext);
        }
        var fresh=empty.Initial();
        var full=string.Join(" ",Enumerable.Repeat("Тестовые данные созданы в DVLP и прошли проверку.",6));
        var parsed=new AnswerMap("# Ответ\n\n- "+full,DateTime.UnixEpoch,"Codex");
        check(parsed.Nodes[1].Title==full,"preserve the complete source title beyond 108 characters");
        var oldDesign=System.Text.Json.JsonSerializer.Deserialize<MapDesign>("{}")!;
        check(oldDesign.AutoSize,"existing maps enable automatic topic size by default");
        var fitted=MapCard.For(parsed.Nodes[1],parsed.Initial(),0);
        var fixedState=parsed.Apply(new(),new("appearance",Design:new(AutoSize:false)));
        check(fitted.Width>AnswerMap.Width&&fitted.Height>AnswerMap.Height&&MapCard.For(parsed.Nodes[1],fixedState,0).Height==AnswerMap.Height,
            "fit full text or preserve compact mode on demand");
        var annotated=empty.Apply(fresh,new("create",Style:new("Вариант","Текст",2,3,"Область")));
        var nested=empty.Apply(annotated,new("create",1,Style:new("Дочерний")));
        nested=empty.Apply(nested,new("link",0,2,"проверка"));
        var model=empty.Edited(nested);
        check(model.Nodes.Count==3&&model.Nodes[2].Parent==1&&empty.Nodes.Count==1,"independent custom tree on an empty board");
        var vertical=model.Apply(nested,new("arrange",Label:"vertical"));
        check(empty.Layout(vertical)[2].Y>empty.Layout(vertical)[1].Y&&empty.Layout(nested)[2].X>empty.Layout(nested)[1].X,
            "automatic horizontal and vertical layouts");
        var removed=model.Apply(vertical,new("delete",1));
        check(removed.Parents.Count==0&&removed.Links.Count==0&&removed.Styles.Count==0,"remove manual subtree and its connections");
        var back=empty.Apply(removed,new("restore",Snapshot:nested,Expected:removed.Revision));
        check(back.Revision>removed.Revision&&back.Links.Count==1&&back.Styles[1].Region=="Область","restore editor snapshot with increasing revision");
        foreach(var bad in new[]{new MapEdit("restore",Snapshot:nested,Expected:0),new MapEdit("delete",0),
            new MapEdit("create",Style:new("")),new MapEdit("style",0,Style:new("A",Color:22)),
            new MapEdit("restore",Snapshot:new MapState{Parents=[1],Styles=new(){[1]=new("cycle")}},Expected:back.Revision)})
        {
            bool refused=false;
            try{empty.Apply(back,bad);}catch(IOException){refused=true;}
            check(refused,"reject invalid editor operation");
        }
        var insert=new AnswerMap("# Начало\n- Новый узел 1\n- Конец",DateTime.UnixEpoch,"Codex");
        var added=insert.Apply(insert.Initial(),new("sibling",1));
        check(insert.Edited(added).Nodes[0].Children.SequenceEqual([1,3,2])&&added.Styles[3].Title=="Новый узел 2","unique generated name in middle of source siblings");
        var routed=insert.Apply(added,new("link",1,3,"направление",Route:new(2,4,new(10,20),new(-10,30))));
        routed=insert.Apply(routed,new("relabel",1,3,"причина"));
        check(routed.Links.Single() is {Label:"причина",Route.First.X:10},"preserve control points on link rename");
        var meta=insert.Apply(routed,new("summary",Selection:[1,3],Label:"Сводка"));
        var area=new MapZone(Guid.NewGuid().ToString("N"),"Зона",-170,-20,300,150);
        meta=insert.Apply(meta,new("draw-zone",Zone:area));
        meta=insert.Apply(meta,new("metadata",Target:1,Selection:[1,3],Style:new(Details:new(Tag:"метка"))));
        meta=insert.Apply(meta,new("metadata",Target:2,Selection:[1,3],Style:new(Details:new(Progress:55,Minutes:70))));
        check(meta.Summaries.Count==1&&meta.Zones.Single()==area&&meta.Styles[3].Details is {Tag:"метка",Progress:55,Minutes:70}&&
            meta.Styles[3].Title=="Новый узел 2","summary zone task and tag are independent");
        var reduced=insert.Apply(meta,new("delete",3));
        check(reduced.Summaries.Single().Members.SequenceEqual([1])&&reduced.After.Count==0&&reduced.Links.Count==0,
            "keep surviving summary parent, remove dangling routes");
        foreach(var invalid in new[]{new MapEdit("route",1,3,Route:new(8)),new MapEdit("route",1,3,Route:new(First:new(1e8,0))),
            new MapEdit("metadata",Target:2,Selection:[3],Style:new(Details:new(Progress:110))),
            new MapEdit("metadata",3,Style:new(Details:new(Url:"file:///example")))})
        {
            bool refused=false;
            try{insert.Apply(meta,invalid);}catch(IOException){refused=true;}
            check(refused,"reject invalid route or task data");
        }
        var editedArea=insert.Apply(meta,new("change-zone",Zone:area with{Title="Этап 1"}));
        var shifted=insert.Apply(editedArea,new("move",3,X:190,Y:200));
        check(shifted.Zones.Single()==area with{Title="Этап 1"}&&reduced.Zones.Single()==area,
            "standalone zone does not depend on node movement or deletion");
        var legacy=insert.Apply(new(),new("metadata",1,Style:new(Details:new(Zone:"Архив",Sticker:"★"))));
        var frozen=insert.FreeZones(legacy);
        check(frozen.Zones.Single().Title=="Архив"&&frozen.Styles[1].Details!.Zone=="","detach legacy boundary");
        var picture=new MapAsset(Guid.NewGuid().ToString("N"),"example.jpg","image",.6);
        var mixed=insert.Apply(frozen,new("metadata",2,Style:new(Details:new(Illustration:"Горы",Media:[picture],Checklist:"Один\\nДва".Replace("\\n","\n")))));
        var resized=insert.Apply(mixed,new("place-art",2,2,X:190,Y:3,Item:1));
        var card=new MapCard(resized.Styles[2]);
        check(card.Items.Count==2&&card.Tasks.Count==2&&card.Items.Single(i=>i.Index==1).Box.Height==190&&
            card.Items.Single(i=>i.Index==1).Box.Right<=card.Title.X,"preserve image ratio and dock left of title");
        var movedArt=insert.Apply(resized,new("place-art",2,1,X:190,Y:2,Item:1));
        check(new MapCard(movedArt.Styles[1]).Items.Count==2&&movedArt.Styles[1].Details!.Media!.Single()==picture&&
            new MapCard(movedArt.Styles[2]).Items.Single().Art.Kind=="illustration"&&movedArt.Styles[2].Details!.Media!.Length==0,
            "transfer picture into a node that already has a sticker");
        string[] Marks(MapState state,int n)=>[..MapCard.Objects(state.Styles.GetValueOrDefault(n)?.Details??new())
            .Where(o=>o.Kind=="sticker").Select(o=>o.Value+o.Color)];
        MapEdit Sticker(int target,string value,string color="",params int[] nodes)=>
            new("metadata",Target:target,Selection:nodes,Style:new(Details:new(Art:[new MapArt("sticker",value,MapStickers.Medium,0,color)])));
        check(MapStickers.All.Count()>=55&&MapStickers.All.All(k=>k.Value.Length<=24&&k.Label!="")&&
            MapStickers.All.GroupBy(k=>k.Label).All(g=>g.Count()==1),"sticker library has distinct named stickers");
        var stuck=insert.Apply(new(),Sticker(3,"★","",1,2));
        stuck=insert.Apply(stuck,Sticker(3,"①","",1,2));
        stuck=insert.Apply(stuck,new("place-art",1,1,X:110,Y:3,Item:1));
        stuck=insert.Apply(stuck,Sticker(3,"③","",1,2));
        check(Marks(stuck,1).SequenceEqual(["★","③"])&&Marks(stuck,2).SequenceEqual(["★","③"])&&
            MapCard.Objects(stuck.Styles[1].Details!)[1] is {Size:110,Side:3},"priority replaces priority in place for every selected topic");
        stuck=insert.Apply(stuck,Sticker(3,"⚑","#30A46C",1));
        stuck=insert.Apply(stuck,Sticker(3,"⚑","#3E63DD",1));
        check(Marks(stuck,1).SequenceEqual(["★","③","⚑#3E63DD"]),"flag colours are one group");
        var same=insert.Apply(stuck,Sticker(3,"★","",1));
        check(Marks(same,1).SequenceEqual(Marks(stuck,1)),"putting a placed sticker again changes nothing");
        stuck=insert.Apply(stuck,Sticker(4,"⚑","#30A46C",1));
        check(Marks(stuck,1).Length==3,"removing a flag of another colour keeps the flag");
        stuck=insert.Apply(stuck,Sticker(4,"★","",1,2));
        check(Marks(stuck,1).SequenceEqual(["③","⚑#3E63DD"])&&Marks(stuck,2).SequenceEqual(["③"]),"remove one sticker from the selection");
        stuck=insert.Apply(stuck,Sticker(4,"","",1,2));
        check(Marks(stuck,1).Length==0&&Marks(stuck,2).Length==0,"remove all stickers from the selection");
        var crowded=insert.Apply(new(),new("metadata",1,Style:new(Details:new(Art:[..Enumerable.Range(0,24).Select(_=>new MapArt("illustration","Горы",80))]))));
        foreach(var invalid in new[]{Sticker(3,"♥","",1),Sticker(3,"","",1),Sticker(3,new string('x',25),"",1),
            new MapEdit("metadata",Target:3,Selection:[1],Style:new(Details:new(Art:[new MapArt("illustration","Горы",80)])))})
        {
            bool refused=false;
            try{insert.Apply(crowded,invalid);}catch(IOException){refused=true;}
            check(refused,"reject a sticker over the object limit or with bad data");
        }
        var reversed=insert.Apply(movedArt,new("restore",Snapshot:resized,Expected:movedArt.Revision));
        check(new MapCard(reversed.Styles[2]).Items.Count==2&&reversed.Zones.Single().Title=="Архив","undo art transfer and preserve zone");
        var team=new AnswerMap("# Задача\n\n- Риск\n  - Потери\n- Проверка",DateTime.UnixEpoch,"Claude");
        var grouped=team.Apply(team.Initial(),new("group",Selection:[1,3],Label:"Условия"));
        grouped=team.Apply(grouped,new("move-set",Selection:[1,3],X:21,Y:17));
        grouped=team.Apply(grouped,new("create",1,Style:new("Комментарий")));
        grouped=team.Apply(grouped,new("create",3,Style:new("Сохранить")));
        grouped=team.Apply(grouped,new("link",3,5,"Проверить"));
        check(grouped.Styles[1].Region==grouped.Styles[3].Region&&grouped.Offsets[3].X==21&&grouped.Offsets[1].Y==17,
            "a single group edit applies to all selected nodes");
        var smaller=team.Apply(grouped,new("delete-set",Selection:[1,2,4,4]));
        var remaining=team.Edited(smaller);
        check(smaller.Excluded.SetEquals([1])&&remaining.Nodes[1].Omitted&&remaining.Nodes[2].Omitted&&
            !team.Layout(smaller).ContainsKey(2)&&smaller.Styles[4].Title=="Сохранить"&&smaller.Links.Single().To==4&&
            team.Nodes[0].Children.Count==2,"bulk removal protects sources and remaps surviving descendants and links");
        check(team.Layout(team.Apply(smaller,new("include"))).Count==5&&
            !MapAnalysis.Input(remaining,smaller).Contains("Потери"),"excluded branches stay out of AI requests until restored");
        var plan=new AnswerMap("# План\n\n"+string.Join("\n",Enumerable.Range(1,10).Select(k=>
            $"## Этап {k}\n- Контроль\n  - Запрос\n- Результат\n"+(k%2==0?"  - Дополнительно\n    - Тест\n":""))),DateTime.UnixEpoch,"Codex");
        foreach(string layout in new[]{"mind","two-sided","table","grid","timeline","fishbone"})
        {
            var data=plan.Apply(new(),new("arrange",Label:layout));
            var points=plan.Layout(data);
            bool collision=points.Any(a=>points.Any(b=>a.Key<b.Key&&Math.Abs(a.Value.X-b.Value.X)<AnswerMap.Width&&Math.Abs(a.Value.Y-b.Value.Y)<AnswerMap.Height));
            check(points.Count==plan.Nodes.Count&&!collision&&points.SequenceEqual(plan.Layout(data,true)),layout+" positions nested topics without overlap on desktop and phone");
            if(layout=="mind")check(points[0]==new MapPoint(0,0)&&points.Values.Any(p=>p.X<0)&&points.Values.Any(p=>p.X>0),"centered mind map");
            if(layout=="timeline")check(plan.Nodes[0].Children.Select(id=>points[id].X).SequenceEqual(plan.Nodes[0].Children.Select(id=>points[id].X).Order()),"timeline follows source order");
            check(plan.Layout(plan.Apply(data,new("fold",0))).Count==1,layout+" folded root");
        }
        foreach(string mode in new[]{"auto","mind","tree","vertical","outline","two-sided","table","grid","timeline","fishbone"})
        foreach(var direction in new[]{MapDirection.Right,MapDirection.Left,MapDirection.Down,MapDirection.Up})
        {
            var oriented=plan.Apply(new(){Arrangement=mode},new("appearance",Design:new(Direction:direction)));
            var coords=plan.Layout(oriented);
            var primaryPoint=coords[plan.Nodes[0].Children[0]];
            bool forward=direction switch{MapDirection.Right=>primaryPoint.X>0,MapDirection.Left=>primaryPoint.X<0,
                MapDirection.Up=>primaryPoint.Y<0,_=>primaryPoint.Y>0};
            bool overlap=coords.Any(a=>coords.Any(b=>a.Key<b.Key&&Math.Abs(a.Value.X-b.Value.X)<AnswerMap.Width-.01&&
                Math.Abs(a.Value.Y-b.Value.Y)<AnswerMap.Height-.01));
            check(forward&&!overlap&&coords.Count==plan.Nodes.Count,$"oriented layout {mode} {direction}");
        }
        foreach(var direction in new[]{MapDirection.Right,MapDirection.Left})
        {
            var columns=new MapState{Arrangement="outline",Design=new(Direction:direction)};
            int AddColumnItem(int parent,int width=182,int structure=0)
            {
                columns.Parents.Add(parent);
                int id=columns.Parents.Count;
                columns.Styles[id]=new("Тема "+id,Design:new(Width:width,Structure:structure));
                return id;
            }
            int firstColumn=AddColumnItem(0,structure:5);
            int next=AddColumnItem(firstColumn);
            AddColumnItem(next,340);
            int secondColumn=AddColumnItem(0,structure:5);
            AddColumnItem(secondColumn);
            double DistanceToNext()
            {
                var layout=empty.Layout(columns);
                var model=empty.Edited(columns).Nodes;
                var cards=MapCard.Measure(model,columns);
                int sign=direction==MapDirection.Right?1:-1;
                double Outer(int i)=>sign*layout[i].X+cards[i].Width/2;
                var edge=layout.Keys.Where(i=>i>0&&i<secondColumn).Max(Outer);
                return layout.Keys.Where(i=>i>=secondColumn).Min(i=>sign*layout[i].X-cards[i].Width/2)-edge;
            }
            double spacing=DistanceToNext();
            double position=empty.Layout(columns)[secondColumn].X;
            for(int i=0;i<20;i++)AddColumnItem(secondColumn);
            check(spacing is >=10 and <=35&&Math.Abs(DistanceToNext()-spacing)<.01,$"{direction} list packs measured subtree widths");
            columns.Folded.Add(next);
            check(Math.Abs(position-empty.Layout(columns)[secondColumn].X)>100&&Math.Abs(DistanceToNext()-spacing)<.01,
                $"{direction} list releases the width of a hidden wide grandchild");
        }
        var palette=new MapDesign("Рассвет","#ED4561,#F27867,#ECC665,#27B899,#72C5DF,#9967D5",1,
            Background:"#F5F5FF",Font:"Roboto",Notes:true,Compact:true,Colored:true,Order:1);
        var designed=team.Apply(grouped,new("appearance",Design:palette));
        var heading=new TopicDesign(1,2,"#FFFBFA",1,"#112F56",3,341,new("Roboto",30,3,Align:2));
        var leaf=new TopicDesign(2,1,BorderWidth:2,Text:new(Size:18),Numbering:4,Branch:new(2,1,End:2));
        designed=team.Apply(designed,new("format",0,Topic:heading));
        designed=team.Apply(designed,new("format",1,Topic:leaf));
        designed=team.Apply(designed,new("format-level",1));
        check(designed.Format(3)==leaf&&designed.Format(0)==heading&&designed.Format(2)!=leaf&&designed.Styles[3].Region=="Условия",
            "copy node format by depth without changing individual contents");
        var beforeLabel=designed.Links.Single();
        designed=team.Apply(designed,new("link-format",beforeLabel.From,beforeLabel.To,Link:new(new(1,0,1,2,4,"#FFAA66"),new(Weight:3))));
        check(designed.Links.Single().Design?.Stroke.Width==4&&designed.Links.Single().Label==beforeLabel.Label,
            "link styling preserves label");
        designed=team.Apply(designed,new("region-format",Label:"Условия",Topic:heading));
        var reset=team.Apply(designed,new("reset-style",3));
        check(reset.Format(3)==new TopicDesign()&&reset.Design==palette&&reset.Regions["Условия"]==heading&&reset.Offsets[3].X==21,
            "reset local format independently");
        var floated=team.Apply(designed,new("floating",X:-320,Y:75));
        check(team.Layout(floated)[team.Edited(floated).Nodes.Count-1]==new MapPoint(-320,75),"floating topic takes map coordinates");
        bool badDesign=false;
        try{team.Apply(designed,new("appearance",Design:new(Background:"unsafe")));}catch(IOException){badDesign=true;}
        check(badDesign,"reject malformed theme data");
        var older=insert.FreeZones(new MapState{Summaries=[new([1,2],"Прежняя сводка")]});
        insert.Validate(older);
        check(insert.Edited(older).Nodes[older.Summaries[0].Topic].Title=="Прежняя сводка","migrate existing summary captions as topics");
        var one=insert.Apply(older,new("summary",Selection:[1],Label:"Сводка"));
        var oneLayout=insert.Layout(one);
        var caption=oneLayout[one.Summaries.Last().Topic];
        var previous=oneLayout[older.Summaries[0].Topic];
        check(Math.Abs(caption.Y-previous.Y)>32||Math.Abs(caption.X-previous.X)>84,"single parent summary clears existing captions");
        int owner=meta.Summaries[0].Topic;
        var withBranch=insert.Apply(meta,new("child",owner));
        int branchId=insert.Edited(withBranch).Nodes.Last().Id;
        withBranch=insert.Apply(withBranch,new("child",branchId));
        var branchPositions=insert.Layout(withBranch);
        var summaryPosition=AnswerMap.SummaryPosition(withBranch.Summaries[0],branchPositions,_=>MapCard.Plain,insert.Edited(withBranch).Nodes);
        check(summaryPosition!=null&&branchPositions[branchId].X>summaryPosition.Value.Box.Right&&
            branchPositions[branchId+1].X>branchPositions[branchId].X,"summary child and grandchild fan out from summary label");
        withBranch=insert.Apply(withBranch,new("sibling",branchId));
        check(insert.Edited(withBranch).Nodes[owner].Children.SequenceEqual([branchId,branchId+2]),"summary sibling retains branch owner");
        var numbered=insert.Apply(withBranch,new("format",branchId+1,Topic:new(Numbering:4)));
        var tree=insert.Edited(numbered);
        check(numbered.Number(tree.Nodes[branchId+1],tree.Nodes)=="1.1 ","nested numbers start at the summary");
        var orphaned=insert.Apply(numbered,new("summary",Selection:numbered.Summaries[0].Members));
        check(orphaned.Summaries.Count==0&&insert.Layout(orphaned).ContainsKey(branchId)&&insert.Edited(orphaned).Nodes[branchId].Parent==branchId-1,"removing summary keeps its children");
        var hierarchy=empty.Initial();
        foreach(int parent in new[]{0,1,1,3,4})hierarchy=empty.Apply(hierarchy,new("child",parent));
        hierarchy=empty.Apply(hierarchy,new("summary",Selection:[2,3],Label:"Сводка"));
        var modelTree=empty.Edited(hierarchy).Nodes;
        var expandedPoints=empty.Layout(hierarchy);
        var collapsedPoints=empty.Layout(empty.Apply(hierarchy,new("fold",3)));
        var shape=AnswerMap.SummaryPosition(hierarchy.Summaries[0],expandedPoints,_=>MapCard.Plain,modelTree)!.Value;
        check(shape.Box.X>expandedPoints[5].X+MapCard.Plain.Width/2&&expandedPoints[6].X>collapsedPoints[6].X+250,
            "bracket and topic move beyond all visible grandchildren and return when folded");
        var down=empty.Apply(hierarchy,new("format",1,Topic:new(Structure:3)));
        var lowered=empty.Layout(down);
        check(down.BranchStructure(4,modelTree)==3&&lowered[5].Y>lowered[4].Y&&lowered[4].Y>lowered[3].Y,
            "descendants inherit the nearest ancestor structure");
        var local=empty.Apply(down,new("format",3,Topic:new(Structure:2)));
        var left=empty.Layout(local);
        check(local.BranchStructure(4,modelTree)==2&&left[5].X<left[4].X&&left[4].X<left[3].X,
            "local structure overrides its ancestor");
        var mirrored=empty.Layout(empty.Apply(hierarchy,new("format",1,Topic:new(Structure:2))));
        check(mirrored[6].X<mirrored[5].X,"bracket follows the visible subtree on the left");
        // Cross each project structure with every pair of nested overrides. Include a large
        // drawing, checklist, detached branch and summary so nominal card sizes cannot pass.
        var mixedLayout=empty.Initial();
        foreach(int parent in new[]{0,0,1,1,2,2,3,3,4,4,5,5,6,6,7,8,11,12})
            mixedLayout=empty.Apply(mixedLayout,new("child",parent));
        mixedLayout=empty.Apply(mixedLayout,new("summary",Selection:[3,4],Label:"Результат"));
        mixedLayout=empty.Apply(mixedLayout,new("child",19));
        mixedLayout=empty.Apply(mixedLayout,new("floating",X:60,Y:0));
        mixedLayout=empty.Apply(mixedLayout,new("child",21));
        mixedLayout=empty.Apply(mixedLayout,new("metadata",7,Style:new(Details:new(Illustration:"Горы",Checklist:"Проверить\nСогласовать"))));
        mixedLayout=empty.Apply(mixedLayout,new("group",Selection:[11,12],Label:"Проверка"));
        mixedLayout.Offsets[10]=new(17,26);
        foreach(string layout in new[]{"auto","mind","tree","vertical","outline","two-sided","table","grid","timeline","fishbone"})
        {
            foreach(var axis in Enum.GetValues<MapDirection>())
            for(int outer=1;outer<=6;outer++)
            for(int inner=1;inner<=6;inner++)
            {
                var sample=mixedLayout.Copy();sample.Arrangement=layout;
                sample.Design=sample.Design with{Compact=outer%2==0,Uniform=inner%3==0,Direction=axis};
                sample.Styles[1]=sample.Styles[1] with{Design=new(Structure:outer)};
                sample.Styles[3]=sample.Styles[3] with{Design=new(Structure:inner,Width:304)};
                sample.Styles[5]=sample.Styles[5] with{Design=new(Structure:inner)};
                sample.Styles[21]=sample.Styles[21] with{Design=new(Structure:outer)};
                var treeNodes=empty.Edited(sample).Nodes;
                var uniform=MapCard.UniformWidth(treeNodes,sample);
                var cards=treeNodes.Select(n=>MapCard.For(n,sample,uniform)).ToArray();
                var points=empty.Layout(sample);
                if(points.Count!=treeNodes.Count||!points.SequenceEqual(empty.Layout(sample)))
                    throw new Exception($"Missing or unstable topics {layout} {outer}/{inner}");
                foreach(var (a,p) in points)
                foreach(var (b,q) in points)
                    if(a<b&&Math.Abs(p.X-q.X)<(cards[a].Width+cards[b].Width)/2+5&&
                       Math.Abs(p.Y-q.Y)<(cards[a].Height+cards[b].Height)/2+5)
                        throw new Exception($"Collision {layout} {axis} {outer}/{inner} nodes {a}/{b}");
                if(sample.Offsets.Count!=1||sample.Offsets[10]!=new MapPoint(17,26))
                    throw new Exception("Layout changed manual offsets");
            }
            check(true,"36 mixed branch arrangements avoid overlaps · "+layout);
        }
        var reference=empty.Apply(hierarchy,new("metadata",2,Style:new(Details:new(Reference:new("node",5)))));
        var remapped=empty.Apply(reference,new("delete",2));
        check(!remapped.Styles.Values.Any(s=>s.Details?.Reference!=null),"remove deleted link owner");
        reference=empty.Apply(hierarchy,new("metadata",1,Style:new(Details:new(Reference:new("node",5)))));
        remapped=empty.Apply(reference,new("delete",2));
        check(remapped.Styles[1].Details?.Reference?.Node==4,"remap node link when earlier topic is removed");
        check(empty.Apply(remapped,new("delete",4)).Styles[1].Details?.Reference==null,"remove dangling node link");
        foreach(var invalidLink in new[]{new MapReference("node",1),new("node",99),new("source"),new("file",Key:"file.exe")})
        {
            bool refused=false;
            try{empty.Apply(hierarchy,new("metadata",1,Style:new(Details:new(Reference:invalidLink))));}catch(IOException){refused=true;}
            check(refused,"reject invalid target "+invalidLink.Kind);
        }
        var path=Path.Combine(root,"board-fixture");
        var project=Directory.CreateDirectory(Path.Combine(path,"Project")).FullName;
        var prefs=new Preferences{Folder=project,Jira="https://test.invalid"};
        var first=new PageState{Agent="Codex",Kind=Kind.Chat,Folder=project,Title="Структура"};
        first.Add("Вы","Вопрос");first.Add("Codex","# Проверка\n\n- Риск");
        var second=new PageState{Agent="Claude",Kind=Kind.Chat,Folder=project,Title="Решение"};
        second.Add("Claude","# Результат\n\n- Индекс");
        var note=new PageState{Kind=Kind.Note,Title="План",Folder=project,Body="- Проверить"};
        var issue=new PageState{Kind=Kind.Issue,Site=prefs.Jira,Ticket="VC-7",Title="Заказ",Folder=project,Body="Повторный ввод"};
        var foreign=new PageState{Kind=Kind.Note,Folder=folder,Title="Скрытая заметка"};
        File.WriteAllText(Path.Combine(project,"readme.md"),"# Документация\n\n- Инструкция");
        string group;
        using(var db=new Store(WorkspaceService.Storage(path,project)))
        {
            db.SaveBatch([first,second,note,issue,foreign]);
            var catalog=ChatCatalog.Load(db);
            group=catalog.Create(project,"Задача").Id;
            catalog.Move(first,group);catalog.Move(second,group);
            catalog.Link(project,group,note,prefs.Jira,true);catalog.Link(project,group,issue,prefs.Jira,true);
            catalog.Save(db);
        }
        string id;
        await using(var host=new WorkspaceService(path,prefs))
        await using(var server=new WorkspaceServer(host,IPAddress.Loopback,0))
        {
            await server.Start();
            await using var control=new RemoteWorkspace(server.Connection());
            await using var viewer=new RemoteWorkspace(server.Connection(true));
            var choices=(await control.Call(new("board-options"))).Options!;
            check(choices.Length==4&&choices.All(c=>c.Groups.Contains(group)),"board chooser scoped by project and group");
            var a=(await control.Call(new("board-answers",Id:first.Id))).Options!.Single().Ref;
            var b=(await control.Call(new("board-answers",Id:second.Id))).Options!.Single().Ref;
            await host.Call(new("map-edit",Id:first.Id,Text:a.Key,Map:new("move",1,X:7,Y:15)));
            var answerVersions=await control.Call(new("map-versions",Id:first.Id,Text:a.Key));
            check(answerVersions.Versions is [{Revision:0}],"answer version recorded before editing");
            var answerBack=await control.Call(new("map-edit",Id:first.Id,Text:a.Key,Map:new("restore-version",Label:answerVersions.Versions![0].Id,Expected:1)));
            check(answerBack.Map?.Offsets.Count==0&&answerBack.Map.Revision==2,"restore an answer revision over the device bridge");
            await host.Call(new("map-edit",Id:first.Id,Text:a.Key,Map:new("move",1,X:7,Y:15)));
            var fileOpen=new Request("board-import",Title:unpacked.Title,Map:new("import",Snapshot:unpacked.State));
            check((await viewer.Call(fileOpen)).Error!="","read-only client cannot import a board");
            var importedBoard=await control.Call(fileOpen);
            if(importedBoard.Board==null)throw new IOException(importedBoard.Error);
            check(importedBoard.Map!.Links.Count==1&&importedBoard.Map.Revision==0,"open a portable file as independent board");
            var revision=await control.Call(new("board-rename",BoardId:importedBoard.Id,Title:"Изменено",Version:importedBoard.Board.Info.Version));
            var versionList=await control.Call(new("board-versions",BoardId:importedBoard.Id));
            check(versionList.Versions is {Length:1}&&versionList.Versions[0].Title==unpacked.Title,"list prior project versions");
            var restoreFile=new Request("board-restore",BoardId:importedBoard.Id,Version:revision.Board!.Info.Version,MapVersion:versionList.Versions![0].Id,Accept:true);
            check((await viewer.Call(restoreFile)).Error!=""&&(await control.Call(restoreFile with{Accept=false})).Error!="",
                "restoration requires edit access and explicit confirmation");
            var recovered=await control.Call(restoreFile);
            check(recovered.Board?.Info.Title==unpacked.Title&&recovered.Map!.Links.Count==1&&
                (await control.Call(new("board-versions",BoardId:importedBoard.Id))).Versions?.Length==2,
                "restore creates a new revision and preserves the displaced version");
            await control.Call(new("board-delete",BoardId:importedBoard.Id,Version:recovered.Board!.Info.Version,Accept:true));
            var copied=await host.Call(new("board-create",Title:"Из ответа",Sources:[a],MapKeys:[a.Key]));
            check(copied.Map?.Offsets[2].Y==15,"preserve layout when converting answer to project map");
            await host.Call(new("board-delete",BoardId:copied.Id,Version:copied.Board!.Info.Version,Accept:true));
            var draft=await control.Call(new("board-create",Title:"Новый план",Sources:[]));
            var extra=await control.Call(new("board-edit",BoardId:draft.Id,Version:draft.Board!.Info.Version,Text:draft.Board.Stamp,
                Map:new("create",0,Style:new("Задача","Проверить",3,2,"Этап"))));
            var merged=await control.Call(new("board-append",BoardId:draft.Id,Version:extra.Board!.Info.Version,Sources:[a]));
            var edited=merged.Board!.Build().Edited(merged.Map!);
            check(edited.Nodes.Last().Title=="Задача"&&merged.Map!.Styles[edited.Nodes.Last().Id].Comment=="Проверить",
                "preserve manual nodes and comments when appending source from another device");
            var named=await control.Call(new("board-edit",BoardId:draft.Id,Version:merged.Board.Info.Version,Text:merged.Board.Stamp,
                Map:new("style",0,Style:new("План выпуска"))));
            var nudged=await control.Call(new("board-edit",BoardId:draft.Id,Version:named.Board!.Info.Version,Text:merged.Board.Stamp,
                Map:new("move",1,X:5,Y:0)));
            var multiline=await control.Call(new("board-edit",BoardId:draft.Id,Version:nudged.Board!.Info.Version,Text:merged.Board.Stamp,
                Map:new("style",0,Style:new("Две\nстроки"))));
            var latest=multiline.Board==null?nudged:multiline;
            check(named.Board.Info.Title=="План выпуска"&&nudged.Board.Info.Title=="План выпуска"&&latest.Board!.Info.Title=="План выпуска",
                "renaming the central topic renames the map, other edits and multi-line topics leave the name");
            var retitled=await control.Call(new("board-rename",BoardId:draft.Id,Version:latest.Board.Info.Version,Title:"Итоговый план"));
            check(retitled.Board!.Info.Title=="Итоговый план"&&retitled.Map!.Styles[0].Title=="Итоговый план"&&
                retitled.Map.Revision>latest.Map!.Revision&&retitled.Board.Build().Edited(retitled.Map).Nodes[0].Title=="Итоговый план",
                "renaming the map renames a central topic that had its own title");
            await control.Call(new("board-delete",BoardId:draft.Id,Version:retitled.Board.Info.Version,Accept:true));
            var add=new Request("board-create",Title:"Карта задачи",Sources:[a,b,new("note",note.Id)],ChatGroup:group);
            check((await viewer.Call(add)).Error!=""&&(await control.Call(add with {Sources=[new("note",foreign.Id)]})).Error!=""&&
                (await control.Call(add with {Sources=[new("file","readme.md")]})).Error!="","board source and write rights enforced by host");
            var result=await control.Call(add);
            if(result.Board==null)throw new IOException(result.Error);
            id=result.Id;
            var view=result.Board;
            check(view.Parts.Length==3&&view.Parts[0].Title.Contains("Codex")&&view.Parts[1].Title.Contains("Claude"),
                "combine replies from multiple agents");
            var open=new Request("board-open",BoardId:id);
            var map=view.Build();
            int risk=map.Nodes.Single(x=>x.Text=="Риск").Id;
            int test=map.Nodes.Single(x=>x.Text=="Проверить").Id;
            var edit=open with {Action="board-edit",Map=new("link",risk,test,"проверяется"),Text=view.Stamp,Version=view.Info.Version};
            var linked=await control.Call(edit);
            check(linked.Map?.Links.Count==1&&(await control.Call(edit)).Error!="","stale changes cannot overwrite board");
            var moved=await control.Call(edit with {Map=new("move",test,X:34,Y:-9),Version=linked.Board!.Info.Version});
            var append=open with {Action="board-append",Sources=[a,new("jira",issue.Id)],Version=moved.Board!.Info.Version};
            var extended=await control.Call(append);
            check(extended.Board?.Parts.Length==4&&extended.Map?.Links.Single().To==test&&extended.Map.Offsets[test].X==34,
                "append Jira without duplicating answers or losing layout");
            var pinned=await control.Call(open with {Action="board-pin",Accept=true,Version=extended.Board!.Info.Version});
            check((await viewer.Call(open)).Board?.Info.Pinned==true&&
                (await viewer.Call(open with {Action="board-rename",Version=pinned.Board!.Info.Version,Title="x"})).Error!="","shared pin and read-only viewer");
            var saveRequest=open with{Action="board-save",Text=pinned.Board!.Stamp,Version=pinned.Board.Info.Version};
            check((await viewer.Call(saveRequest)).Error!=""&&(await host.Call(saveRequest with{Text="stale"})).Error!="",
                "reject saving a read-only or outdated project map");
            var saved=await control.Call(saveRequest);
            check(saved.Board?.Info.Version!=pinned.Board.Info.Version&&saved.Map?.Offsets[test].X==34&&
                saved.Map.Revision==pinned.Map!.Revision&&(await host.Call(saveRequest)).Error!="",
                "explicit save persists current layout and rejects stale versions");
            var renamed=await host.Call(open with {Action="board-rename",Version=saved.Board!.Info.Version,Title="Проверка заказа"});
            check((await host.Call(append with {Sources=[new("file","../secret")],Version=renamed.Board!.Info.Version})).Error!="",
                "block traversal in map file references");
            var withFile=await host.Call(append with {Sources=[new("file","readme.md")],Version=renamed.Board.Info.Version});
            check(withFile.Board?.Parts.Length==5&&(await control.Call(open)).Error!=""&&
                (await viewer.Call(new("list"))).State!.Boards!.Length==0,"hide file maps when file grant is absent");
        }
        using(var db=new Store(WorkspaceService.Storage(path,project)))
        {
            note.Body="- Подготовить\n- Проверить";db.Save(note);
            var catalog=ChatCatalog.Load(db);catalog.SetSection(second,ChatSection.Trash);catalog.Save(db);
        }
        await using(var host=new WorkspaceService(path,prefs))
        {
            var restored=await host.Call(new("board-open",BoardId:id));
            var view=restored.Board!;
            check(view.Parts[3].Title.Contains("VC-7"),"restore Jira material on restart");
            check(view.Info.Title=="Проверка заказа"&&view.Info.Pinned&&view.Parts[1] is {Available:false}&&
                !view.Parts[1].Text.Contains("Индекс"),"restore board on restart without exposing trashed replies");
            var to=view.Build().Nodes.Single(n=>n.Text=="Проверить").Id;
            check(restored.Map!.Links.Single().To==to&&restored.Map.Offsets[to].Y==-9,"reattach links after inserting note paragraphs");
            var remove=new Request("board-delete",BoardId:id,Version:view.Info.Version);
            check((await host.Call(remove)).Error!=""&&(await host.Call(remove with {Accept=true})).Error==""&&
                (await host.Call(new("list"))).State!.Boards!.Length==0&&(await host.Call(new("chat",Id:first.Id))).Messages!.Length==2,
                "deleting a named map requires confirmation and leaves sources intact");
        }
    }
}

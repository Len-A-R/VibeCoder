using System.Text;
using System.Text.Json;
using VibeCoder;

// Project bindings: model, persistence, fragment anchoring and card geometry.
internal static partial class LinkChecks
{
    static string Id()=>MapBinding.NewId();
    static bool Fails(Action action)
    {
        try{action();return false;}
        catch(IOException){return true;}
    }
    internal static MapBinding[] Of(MapState state,int node)=>state.Styles.GetValueOrDefault(node)?.Details?.Bindings??[];

    internal static void Model(Action<bool,string> check)
    {
        var map=AnswerMap.Project("Проект",[],[]);
        var state=map.Initial();
        void Do(MapEdit edit)=>state=map.Apply(state,edit);
        Do(new("create",0,Style:new("Заказы")));
        Do(new("create",0,Style:new("Склад")));
        Do(new("create",1,Style:new("Сервис заказов")));
        Do(new("create",3,Style:new("Проверка остатков")));
        const string sha="a83f21c0d1e2f3a4b5c6d7e8f9a0b1c2d3e4f5a6",board="board-0123456789abcdef0123456789abcdef";
        string source=string.Join("\n",Enumerable.Range(1,200).Select(i=>"line "+i));
        var code=CodeAnchor.Capture("src/Orders/OrderService.cs",source,145,182);
        var second=CodeAnchor.Capture("src/Orders/OrderService.cs",source,10,12);
        var jira=new MapBinding(Id(),"jira","OKP-12345","Исправить расчёт");
        var branch=new MapBinding(Id(),"branch","refs/heads/feature/OKP-12345",Repo:"services/orders");
        var commit=new MapBinding(Id(),"commit",sha,"Исправлена проверка");
        var other=new MapBinding(Id(),"map",board,"Архитектура",Node:Id());
        foreach(var b in new[]{code,second,jira,branch,commit,other})Do(new("bind",3,Binding:b));
        string anchor=Id();
        Do(new("anchor",3,Label:anchor));
        check(Of(state,3).Length==6&&Of(state,3).Count(b=>b.Kind=="code")==2&&state.FindAnchor(anchor)==3,
            "one node holds several bindings of different types and two of one type");
        check(code.Caption=="OrderService.cs  145–182"&&branch.Caption=="feature/OKP-12345"&&commit.Caption=="a83f21c  Исправлена проверка"&&
            jira.Caption=="OKP-12345","binding captions are compact");
        check(Fails(()=>map.Apply(state,new("bind",3,Binding:code)))&&Fails(()=>map.Apply(state,new("bind",3,Binding:code with{Id=Id()})))&&
            Fails(()=>map.Apply(state,new("bind",1,Binding:code)))&&Fails(()=>map.Apply(state,new("anchor",1,Label:anchor))),
            "duplicate bindings, reused identifiers and taken anchors are rejected");
        var wrong=new[]{
            code with{Id=Id(),Target="C:/work/a.cs"},code with{Id=Id(),Target="/etc/passwd"},code with{Id=Id(),Target="../a.cs"},
            code with{Id=Id(),Target="src\\a.cs"},code with{Id="1",Target="b.cs"},commit with{Id=Id(),Target="a83f21c"},
            branch with{Id=Id(),Target="feature/x"},branch with{Id=Id(),Target="refs/heads/a..b"},branch with{Id=Id(),Repo="../x"},
            other with{Id=Id(),Target="board-1"},other with{Id=Id(),Node="7"},jira with{Id=Id(),Target=""},
            new MapBinding(Id(),"secret","x"),code with{Id=Id(),First=5,Last=4}};
        check(wrong.All(b=>!AnswerMap.ValidBinding(b)&&Fails(()=>map.Apply(state,new("bind",1,Binding:b)))),
            "absolute paths, parent folders, short hashes and malformed references never enter a map");
        MapEdit Batch(params MapBinding[] items)=>new("bind",2,Style:new(Details:new(Bindings:items)));
        var pieces=new[]{CodeAnchor.Capture("src/Orders/Stock.cs",source,20,24),CodeAnchor.Capture("src/Orders/Stock.cs",source,60,61),
            new MapBinding(Id(),"code","src/Orders/Reserve.cs")};
        var batched=map.Apply(state,Batch(pieces));
        check(Of(batched,2).Select(b=>b.Id).SequenceEqual(pieces.Select(b=>b.Id))&&Of(state,2).Length==0,
            "several fragments are bound to a node in one edit");
        check(Fails(()=>map.Apply(state,Batch(pieces[0],pieces[0]with{Id=Id()})))&&Fails(()=>map.Apply(state,Batch(pieces[0],pieces[0])))&&
            Fails(()=>map.Apply(batched,Batch(pieces[1]with{Id=Id()})))&&Fails(()=>map.Apply(state,Batch(pieces[0],wrong[0])))&&
            Fails(()=>map.Apply(state,Batch([..Enumerable.Range(1,MapBinding.PerNode+1).Select(i=>new MapBinding(Id(),"jira","OKP-"+i))])))&&
            Of(state,2).Length==0,"a batch with a duplicate, an invalid binding or too many bindings changes nothing");

        var json=JsonSerializer.Serialize(state);
        var loaded=JsonSerializer.Deserialize<MapState>(json)!;
        map.Validate(loaded);
        check(Of(loaded,3).SequenceEqual(Of(state,3))&&loaded.FindAnchor(anchor)==3&&!json.Contains(":\\")&&!json.Contains(root),
            "bindings survive saving and loading without absolute paths");
        var old=JsonSerializer.Deserialize<MapState>("""{"Parents":[0],"Styles":{"1":{"Title":"Старый","Details":{"Tag":"М1","Url":"https://example.org/"}}}}""")!;
        map.Validate(old);
        old=map.Apply(old,new("bind",1,Binding:jira));
        check(old.Styles[1].Details is {Tag:"М1",Url:"https://example.org/",Bindings.Length:1,Anchor:""},"maps saved by 0.22 load and accept bindings");

        // Form edits come from a snapshot that may predate a binding made on another device.
        var edited=map.Apply(state,new("style",3,Style:new("Сервис")));
        edited=map.Apply(edited,new("metadata",3,Style:new(Details:new(Tag:"важно"))));
        check(Of(edited,3).Length==6&&edited.Styles[3].Details!.Anchor==anchor&&edited.Styles[3].Details!.Tag=="важно"&&edited.Styles[3].Title=="Сервис",
            "title and property edits keep bindings and the anchor");

        var before=state;
        Do(new("reparent",3,2));
        int moved=state.FindAnchor(anchor);
        check(moved>0&&map.Edited(state).Nodes[moved].Parent==2&&Of(state,moved).Select(b=>b.Id).SequenceEqual(Of(before,3).Select(b=>b.Id)),
            "bindings follow a branch moved to another parent");
        Do(new("reparent",1,moved));
        moved=state.FindAnchor(anchor);
        check(Of(state,moved).Length==6&&map.Edited(state).Nodes.Single(n=>n.Title=="Заказы").Parent==moved,"bindings survive renumbering after a reverse move");

        var piece=map.CopyBranches(state,[moved]);
        var pasted=map.Apply(state,new("paste",0,Fragment:piece));
        var copies=pasted.Bindings().Where(x=>x.Node!=moved).ToArray();
        check(copies.Length==6&&copies.Select(x=>x.Node).Distinct().Count()==1&&copies.All(x=>Of(state,moved).Any(b=>b.Same(x.Binding)&&b.Id!=x.Binding.Id))&&
            pasted.FindAnchor(anchor)==moved&&pasted.Styles[copies[0].Node].Details!.Anchor=="",
            "a copied branch keeps its targets under new identifiers and leaves the anchor with the original");
        var elsewhere=AnswerMap.Project("Другая",[],[]);
        var foreign=elsewhere.Apply(elsewhere.Initial(),new("paste",0,Fragment:piece));
        check(foreign.FindAnchor(anchor)>0&&foreign.Bindings().Count()==6,"a branch moved to another map carries its anchor and bindings");

        var full=state;
        Do(new("delete-set",Selection:[moved]));
        check(!state.Bindings().Any()&&state.FindAnchor(anchor)<0,"deleting a subtree removes its bindings");
        Do(new("restore",Snapshot:full,Expected:state.Revision));
        check(Of(state,state.FindAnchor(anchor)).Length==6,"undo restores the bindings of a deleted subtree");
        Do(new("restore",Snapshot:before,Expected:state.Revision));
        check(Of(state,3).Length==6&&map.Edited(state).Nodes[3].Parent==1,"undo of a move returns the bindings to the old place");

        Do(new("unbind",3,Label:second.Id));
        Do(new("rebind",3,Binding:code with{First=150,Last=187}));
        check(Of(state,3).Length==5&&Of(state,3).Single(b=>b.Kind=="code").First==150&&Fails(()=>map.Apply(state,new("unbind",3,Label:second.Id)))&&
            Fails(()=>map.Apply(state,new("rebind",3,Binding:second))),"unbinding and re-anchoring address one binding by identifier");

        var doc=MapDocument.Capture(map,state);
        var packed=MapFiles.Native(doc,_=>[]);
        string text=Encoding.UTF8.GetString(packed);
        var back=MapFiles.Load(packed,".vmap",out _);
        check(!doc.State.Bindings().Any()&&doc.State.Styles.Values.All(s=>s.Details is null or {Anchor:""})&&!back.State.Bindings().Any()&&
            back.State.Styles.Values.Count(s=>s.Title=="Сервис заказов")==1,"a portable document keeps the nodes and drops project bindings");
        var leaky=doc with{State=state.Copy()};
        check(Fails(leaky.Validate),"a document that carries project bindings is refused");
        foreach(var bytes in new[]{MapFiles.FreeMind(map,state),MapFiles.XMind(map,state)})
        {
            string dump=Encoding.UTF8.GetString(bytes);
            check(bytes.Length>0&&!dump.Contains("OrderService")&&!dump.Contains(sha),"exchange formats export the map without project identifiers");
        }
        _=text;

        for(int i=0;i<MapBinding.PerNode;i++)Do(new("bind",2,Binding:new(Id(),"jira","OKP-"+i)));
        check(Fails(()=>map.Apply(state,new("bind",2,Binding:new(Id(),"jira","OKP-99")))),"the number of bindings per node is bounded");
    }
    const string root="D:\\";

    internal static void Fragments(Action<bool,string> check)
    {
        var lines=Enumerable.Range(1,120).Select(i=>i%10==0?"}":"    var value"+i+" = Compute("+i+");").ToList();
        string text=string.Join("\r\n",lines);
        var bound=CodeAnchor.Capture("a.cs",text,41,45);
        var same=CodeAnchor.Locate(bound,text);
        check(same is {State:"exact",First:41,Last:45},"an unchanged file keeps the range");
        var shifted=lines.ToList();shifted.InsertRange(5,["// one","// two","// three"]);
        var found=CodeAnchor.Locate(bound,string.Join("\n",shifted));
        check(found is {State:"moved",First:44,Last:48},"inserted lines above shift the range by fingerprint");
        var indented=shifted.Select(l=>"\t"+l.Trim()+"  ").ToList();
        check(CodeAnchor.Locate(bound,string.Join("\n",indented)) is {State:"moved",First:44},"re-indenting does not break a fingerprint");
        var removed=lines.ToList();removed.RemoveRange(0,7);
        check(CodeAnchor.Locate(bound,string.Join("\n",removed)) is {State:"moved",First:34,Last:38},"removed lines above shift the range back");

        var twice=lines.Concat(["// gap"]).Concat(lines).ToList();twice.Insert(0,"// header");
        var unsure=CodeAnchor.Locate(bound,string.Join("\n",twice));
        check(unsure.State=="ambiguous"&&unsure.Candidates.Length==2&&unsure.Candidates.Select(c=>c.First).Order().SequenceEqual([42,163]),
            "two identical copies with identical surroundings are offered to the user");
        var marked=twice.ToList();marked[160]="    // the second copy differs just above";
        var told=CodeAnchor.Locate(bound,string.Join("\n",marked));
        check(told is {State:"moved",First:42},"surrounding context singles out one of two identical copies");
        // The fragment moved to the end together with its neighbours, and an identical text with other neighbours took its old place.
        var relocated=lines.ToList();
        foreach(int i in new[]{37,38,39,45,46,47})relocated[i]="    // other code "+i;
        relocated.Add("// tail");relocated.AddRange(lines.Skip(37).Take(11));
        check(CodeAnchor.Locate(bound,string.Join("\n",relocated)) is {State:"moved",First:125,Last:129},
            "an identical text left in the old place does not hold the binding when the fragment moved with its context");
        // Many copies with other neighbours come first; the copies with the old neighbours are far down the file.
        List<string> Copies(int full)
        {
            var many=new List<string>{"// many copies"};
            for(int k=0;k<80;k++)many.AddRange(["// before "+k,"// x"+k,"// y"+k,..lines.Skip(40).Take(5),"// after "+k,"// z"+k,"// w"+k]);
            for(int k=0;k<full;k++){many.Add("// gap "+k);many.AddRange(lines.Skip(37).Take(11));}
            return many;
        }
        var crowded=CodeAnchor.Locate(bound,string.Join("\n",Copies(2)));
        check(crowded is {State:"ambiguous",Found:82}&&crowded.Candidates.Length==CodeAnchor.MaxOffered&&
            crowded.Candidates.Take(2).All(c=>c.Score==2)&&crowded.Candidates.All(c=>c.Preview!=""),
            "two equally good copies after 80 others are still offered, the list is limited and starts with them");
        var single=CodeAnchor.Locate(bound,string.Join("\n",Copies(1)));
        check(single is {State:"moved",Found:81}&&single.First==Copies(1).Count-7,"the one copy with the old neighbours wins even after 80 other copies");
        var touched=lines.ToList();touched[39]="    // a comment above";
        check(CodeAnchor.Locate(bound,string.Join("\n",touched)) is {State:"exact",First:41,Last:45},
            "the only copy stays in place when just a neighbouring line changed");

        var rewritten=shifted.ToList();rewritten[45]="    var total = Sum(all);";
        var changed=CodeAnchor.Locate(bound,string.Join("\n",rewritten));
        check(changed.State=="changed"&&changed.Candidates.Length==1&&changed.Candidates[0] is {First:44,Last:48},
            "an edited fragment is reported as changed and its neighbourhood is only suggested");
        check(CodeAnchor.Locate(bound,"short\nfile").State=="changed"&&CodeAnchor.Locate(bound,"short\nfile").Candidates.Length==0,
            "a file without the fragment reports no place to jump to");
        var whole=CodeAnchor.Capture("a.cs",text,0,0);
        check(whole is {First:0,Hash:""}&&CodeAnchor.Locate(whole,"anything").State=="exact"&&AnswerMap.ValidBinding(whole)&&AnswerMap.ValidBinding(bound),
            "a whole file binding has no range");
        check(Fails(()=>CodeAnchor.Capture("a.cs",text,119,140)),"a range outside the file cannot be captured");
        var one=CodeAnchor.Capture("a.cs",text,50,50);
        check(one.Lines=="50"&&CodeAnchor.Locate(one,text).State=="exact"&&CodeAnchor.Locate(one,"// top\n"+text) is {State:"moved",First:51},
            "a repeated one-line fragment is found by its neighbours");
    }

    internal static void Cards(Action<bool,string> check)
    {
        var map=AnswerMap.Project("Проект",[],[]);
        var state=map.Initial();
        void Do(MapEdit edit)=>state=map.Apply(state,edit);
        for(int i=0;i<3;i++)Do(new("create",0,Style:new("Раздел "+i)));
        for(int i=0;i<9;i++)Do(new("create",1+i%3,Style:new("Узел "+i)));
        var random=new Random(5);
        for(int node=1;node<=12;node++)
            for(int i=random.Next(0,7);i>0;i--)
                Do(new("bind",node,Binding:i%3==0?new(Id(),"jira","OKP-"+node+i):i%3==1?
                    new(Id(),"code","src/Module"+node+"/VeryLongServiceName"+i+".cs",First:i,Last:i+40):
                    new(Id(),"branch","refs/heads/feature/OKP-"+node+i+"-long-branch-name")));
        var nodes=map.Edited(state).Nodes;
        var cards=MapCard.Measure(nodes,state);
        bool inside=true,ordered=true,capped=true;
        for(int id=1;id<=12;id++)
        {
            var card=cards[id];int count=Of(state,id).Length;
            capped&=card.Chips.Count==Math.Min(count,MapBinding.Visible)&&(count<=MapBinding.Visible||card.Chips[^1] is {Binding:null} more&&more.Index==count-MapBinding.Visible+1);
            inside&=card.Chips.All(c=>c.Box.X>=0&&c.Box.Right<=card.Width+.01&&c.Box.Y>=card.Title.Bottom-.01&&c.Box.Bottom<=card.Height);
            var real=card.Chips.Where(c=>c.Binding!=null).ToArray();
            ordered&=real.SkipWhile(c=>c.Binding!.Kind=="jira").All(c=>c.Binding!.Kind!="jira");
            for(int a=0;a<card.Chips.Count;a++)
                for(int b=a+1;b<card.Chips.Count;b++)
                {
                    var p=card.Chips[a].Box;var q=card.Chips[b].Box;
                    inside&=p.Right<=q.X||q.Right<=p.X||p.Bottom<=q.Y||q.Bottom<=p.Y;
                }
        }
        check(capped,"a card shows at most four chips and counts the rest");
        check(inside&&ordered,"chips stay inside the card below the title, issues first, without overlapping");
        foreach(string arrangement in new[]{"auto","tree","vertical","outline"})
        {
            var arranged=map.Apply(state,new("arrange",Label:arrangement));
            var points=map.Layout(arranged,false,cards);
            bool apart=true;
            var ids=points.Keys.ToArray();
            foreach(int a in ids)
                foreach(int b in ids)
                {
                    if(a>=b)continue;
                    var p=points[a];var q=points[b];
                    apart&=Math.Abs(p.X-q.X)>=(cards[a].Width+cards[b].Width)/2-.5||Math.Abs(p.Y-q.Y)>=(cards[a].Height+cards[b].Height)/2-.5;
                }
            check(apart,"cards with bindings do not overlap in the "+arrangement+" layout");
        }
        var plain=map.Apply(map.Initial(),new("create",0,Style:new("Без привязок")));
        check(MapCard.Measure(map.Edited(plain).Nodes,plain)[1] is {Chips.Count:0,Height:AnswerMap.Height},"a node without bindings keeps its old size");
    }
}

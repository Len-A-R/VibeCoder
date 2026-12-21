using System.Security.Cryptography;
using System.Text;

namespace VibeCoder;

// A binding names a project object by a stable key. Node numbers change when a map is rebuilt,
// so bindings live in the node's details and travel with it through every import, paste and undo.
// Volatile facts such as a Jira status are never stored here. The host reports them as LinkState.
public sealed record MapBinding(string Id,string Kind,string Target,string Label="",string Repo="",string Node="",
    int First=0,int Last=0,string Hash="",string Before="",string After="")
{
    public const int PerNode=32,Visible=4;
    public static string NewId()=>Guid.NewGuid().ToString("N");
    public bool Git=>Kind is "branch" or "remote" or "tag" or "commit" or "repo";
    public string Lines=>First==0?"":First==Last?First.ToString():First+"–"+Last;
    public string ShortTarget=>Kind switch
    {
        "branch"=>Target["refs/heads/".Length..],"remote"=>Target["refs/remotes/".Length..],"tag"=>Target["refs/tags/".Length..],
        "commit"=>Target[..7],"code"=>Target[(Target.LastIndexOf('/')+1)..],_=>Target
    };
    // Two bindings of one node may share a type, but never the exact same target.
    public bool Same(MapBinding other)=>Kind==other.Kind&&Target==other.Target&&Repo==other.Repo&&Node==other.Node&&
        First==other.First&&Last==other.Last;
    public string Caption=>Kind switch
    {
        "code"=>ShortTarget+(First==0?"":"  "+Lines),
        "commit"=>ShortTarget+(Label==""?"":"  "+Label),
        "repo"=>Label!=""?Label:Repo==""?"Репозиторий":Repo,
        "map"=>Label==""?"Карта":Label,
        _=>ShortTarget
    };
    public string KindName=>Kind switch
    {
        "code"=>"Исходный код","jira"=>"Задача Jira","branch"=>"Ветка Git","remote"=>"Удалённая ветка Git","tag"=>"Тег Git",
        "commit"=>"Коммит Git","repo"=>"Репозиторий Git","map"=>"Карта",_=>"Привязка"
    };
}

// What the host currently knows about one binding. Tone is new, indeterminate, done or "".
public sealed record LinkState(string Id,string Caption="",string Status="",string Tone="",bool Broken=false,string Tip="",
    int First=0,int Last=0,string Note="");

// Line endings and indentation are ignored. A re-indented or re-saved fragment keeps its fingerprint.
public static class CodeAnchor
{
    public sealed record Match(int First,int Last,int Score,string Preview);
    // State is exact, moved, ambiguous, changed or missing.
    // Candidates holds at most MaxOffered places. Total counts every copy that was weighed.
    public sealed record Resolution(string State,int First,int Last,Match[] Candidates,int Total=-1)
    {
        public int Found=>Total<0?Candidates.Length:Total;
    }
    public const int MaxOffered=50;
    const ulong Base=1099511628211UL*31+7;
    const int Context=3;

    public static string[] Split(string text)=>text.Replace("\r\n","\n").Replace('\r','\n').Split('\n');
    static ulong Line(string line)
    {
        ulong hash=14695981039346656037UL;
        bool gap=false,any=false;
        foreach(char c in line)
        {
            if(char.IsWhiteSpace(c)){gap=any;continue;}
            if(gap){hash=(hash^' ')*1099511628211UL;gap=false;}
            hash=(hash^c)*1099511628211UL;any=true;
        }
        return hash;
    }
    static string Normal(string line)=>string.Join(' ',line.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries));
    static ulong Window(ulong[] lines,int start,int count)
    {
        ulong hash=0;
        for(int i=0;i<count;i++)hash=hash*Base+lines[start+i];
        return hash;
    }
    static string Digest(string[] lines,int start,int count)
    {
        using var sha=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for(int i=0;i<count;i++)sha.AppendData(Encoding.UTF8.GetBytes(Normal(lines[start+i])+"\n"));
        return Convert.ToHexString(sha.GetHashAndReset(),0,8);
    }
    static string Near(ulong[] lines,int from,int to)
    {
        from=Math.Max(0,from);to=Math.Min(lines.Length,to);
        return to<=from?"":Window(lines,from,to-from).ToString("X16");
    }

    public static MapBinding Capture(string path,string text,int first,int last,string? id=null)
    {
        var lines=Split(text);
        if(first==0&&last==0)return new(id??MapBinding.NewId(),"code",path);
        if(first<1||last<first||last>lines.Length)throw new IOException("Выбранные строки отсутствуют в файле.");
        var marks=lines.Select(Line).ToArray();
        int count=last-first+1;
        return new(id??MapBinding.NewId(),"code",path,First:first,Last:last,
            Hash:Window(marks,first-1,count).ToString("X16")+Digest(lines,first-1,count),
            Before:Near(marks,first-1-Context,first-1),After:Near(marks,last,last+Context));
    }

    public static Resolution Locate(MapBinding binding,string text)
    {
        if(binding.First==0)return new("exact",0,0,[]);
        var lines=Split(text);
        var marks=lines.Select(Line).ToArray();
        int count=binding.Last-binding.First+1;
        string Preview(int first)=>lines[first-1].Trim().Short(120);
        bool Equal(int start)=>binding.Hash.Length==32&&Window(marks,start,count).ToString("X16")==binding.Hash[..16]&&
            Digest(lines,start,count)==binding.Hash[16..];
        int Score(int start)=>(binding.Before==Near(marks,start-Context,start)?1:0)+(binding.After==Near(marks,start+count,start+count+Context)?1:0);
        if(binding.Hash=="")
            return binding.Last<=lines.Length?new("exact",binding.First,binding.Last,[]):new("changed",binding.First,binding.Last,[]);
        // The same text in the old place is the fragment only together with its old neighbours. Otherwise the
        // fragment may have moved and left an identical copy behind, so every copy is weighed below.
        if(binding.Last<=lines.Length&&Equal(binding.First-1)&&Score(binding.First-1)==2)return new("exact",binding.First,binding.Last,[]);
        Resolution At(Match m,Match[] offered,int total)=>new(m.First==binding.First?"exact":"moved",m.First,m.Last,offered,total);
        var found=new List<Match>();
        if(count<=lines.Length&&ulong.TryParse(binding.Hash.AsSpan(0,16),System.Globalization.NumberStyles.HexNumber,null,out ulong wanted))
        {
            ulong top=1;
            for(int i=1;i<count;i++)top*=Base;
            ulong hash=Window(marks,0,count);
            for(int start=0;;start++)
            {
                // Every copy is weighed: a cap here would let the only "best" copy among the first ones win
                // while an equally good copy further down stays unseen.
                if(hash==wanted&&Digest(lines,start,count)==binding.Hash[16..])
                    found.Add(new(start+1,start+count,Score(start),""));
                if(start+count>=lines.Length)break;
                hash=(hash-marks[start]*top)*Base+marks[start+count];
            }
        }
        // The decision uses all copies. Only the list offered to the user is limited, best and nearest first.
        Match[] Offered()=>found.OrderByDescending(m=>m.Score).ThenBy(m=>Math.Abs(m.First-binding.First)).Take(MaxOffered)
            .Select(m=>m with{Preview=Preview(m.First)}).ToArray();
        if(found.Count==1)return At(found[0] with{Preview=Preview(found[0].First)},Offered(),1);
        if(found.Count>1)
        {
            // Identical copies are told apart only by both neighbouring contexts.
            var best=found.Where(m=>m.Score==2).Take(2).ToArray();
            if(best.Length==1)return At(best[0] with{Preview=Preview(best[0].First)},Offered(),found.Count);
            return new("ambiguous",binding.First,binding.Last,Offered(),found.Count);
        }
        // The text itself was edited. Offer the span between its surviving neighbours, never jump there silently.
        if(binding.Before!=""&&binding.After!="")
            for(int start=Context;start<lines.Length;start++)
            {
                if(Near(marks,start-Context,start)!=binding.Before)continue;
                for(int end=start;end<=Math.Min(lines.Length-1,start+count*4+40);end++)
                    if(Near(marks,end,end+Context)==binding.After&&end>start)
                    {
                        found.Add(new(start+1,end,0,Preview(start+1)));break;
                    }
                if(found.Count>=20)break;
            }
        return new("changed",Math.Min(binding.First,lines.Length),Math.Min(binding.Last,lines.Length),found.ToArray());
    }
}

public sealed partial class MapState
{
    public IEnumerable<(int Node,MapBinding Binding)> Bindings()=>Styles.OrderBy(p=>p.Key)
        .SelectMany(p=>(p.Value.Details?.Bindings??[]).Select(b=>(p.Key,b)));
    public int FindAnchor(string anchor)=>anchor==""?-1:Styles.Where(p=>p.Value.Details?.Anchor==anchor).Select(p=>p.Key).DefaultIfEmpty(-1).Min();
}

public sealed partial class AnswerMap
{
    static bool Hex(string value,params int[] sizes)=>sizes.Contains(value.Length)&&value.All(Uri.IsHexDigit);
    static bool ProjectPath(string path)=>path.Length is >0 and <=1024&&!path.StartsWith('/')&&!path.EndsWith('/')&&
        path.Split('/').All(part=>part.Length>0&&part is not ("." or "..")&&part.IndexOfAny(['\\',':','\0'])<0&&!part.Any(char.IsControl));
    static bool RefName(string name,string prefix)=>name.Length<=400&&name.StartsWith(prefix,StringComparison.Ordinal)&&name.Length>prefix.Length&&
        !name.Contains("..")&&!name.Contains("@{")&&!name.EndsWith('/')&&!name.EndsWith('.')&&!name.EndsWith(".lock")&&
        !name.Any(c=>c<=' '||c is '~' or '^' or ':' or '?' or '*' or '[' or '\\' or (char)127);
    public static bool BoardId(string id)=>id is {Length:38}&&id.StartsWith("board-",StringComparison.Ordinal)&&Guid.TryParseExact(id[6..],"N",out _);

    public static bool ValidBinding(MapBinding? b)
    {
        if(b==null||!Guid.TryParseExact(b.Id,"N",out _)||!Line(b.Label,200)||b.Target==null||b.Repo==null||b.Node==null||
            b.Hash==null||b.Before==null||b.After==null||b.First<0||b.Last<b.First||b.Last>10_000_000)return false;
        bool plain=b.Node==""&&b.First==0&&b.Hash==""&&b.Before==""&&b.After=="";
        bool repo=b.Repo==""||ProjectPath(b.Repo);
        return b.Kind switch
        {
            "code"=>ProjectPath(b.Target)&&b.Repo==""&&b.Node==""&&(b.First>0||b.Hash=="")&&(b.Hash==""||Hex(b.Hash,32))&&
                (b.Before==""||Hex(b.Before,16))&&(b.After==""||Hex(b.After,16)),
            "jira"=>plain&&b.Repo==""&&Jira.IssueKey(b.Target),
            "branch"=>plain&&repo&&RefName(b.Target,"refs/heads/"),
            "remote"=>plain&&repo&&RefName(b.Target,"refs/remotes/"),
            "tag"=>plain&&repo&&RefName(b.Target,"refs/tags/"),
            "commit"=>plain&&repo&&Hex(b.Target,40,64),
            "repo"=>plain&&repo&&b.Target=="",
            "map"=>b.First==0&&b.Hash==""&&b.Before==""&&b.After==""&&b.Repo==""&&BoardId(b.Target)&&
                (b.Node==""||Guid.TryParseExact(b.Node,"N",out _)),
            _=>false
        };
    }

    static int BindingSize(MapDetails d)
    {
        if(d.Anchor==null||d.Anchor!=""&&!Guid.TryParseExact(d.Anchor,"N",out _))throw new IOException("Некорректный якорь узла.");
        if(d.Bindings==null)return 0;
        if(d.Bindings.Length>MapBinding.PerNode||d.Bindings.Any(b=>!ValidBinding(b))||
            d.Bindings.Select(b=>b.Id).Distinct().Count()!=d.Bindings.Length)
            throw new IOException($"Некорректная привязка или больше {MapBinding.PerNode} привязок на узел.");
        return d.Bindings.Sum(b=>120+b.Target.Length+b.Label.Length+b.Repo.Length);
    }

    static void ApplyBinding(MapState state,MapEdit edit)
    {
        int id=edit.Node;
        var style=state.Styles.GetValueOrDefault(id)??new();
        var data=style.Details??new();
        var list=(data.Bindings??[]).ToList();
        if(edit.Action=="anchor")
        {
            if(!Guid.TryParseExact(edit.Label,"N",out _))throw new IOException("Некорректный якорь узла.");
            if(data.Anchor=="")
            {
                if(state.FindAnchor(edit.Label)>=0)throw new IOException("Якорь уже занят другим узлом.");
                state.Styles[id]=style with{Details=data with{Anchor=edit.Label}};
            }
            return;
        }
        if(edit.Action=="unbind")
        {
            if(list.RemoveAll(b=>b.Id==edit.Label)==0)throw new IOException("Привязка уже снята.");
        }
        else
        {
            // "bind" without Binding adds every binding of Style.Details.Bindings: several fragments are one step of undo.
            var adding=edit.Action=="bind"&&edit.Binding==null&&edit.Style?.Details?.Bindings is {Length:>0} many?many:[edit.Binding];
            if(adding.Length>MapBinding.PerNode)throw new IOException($"За один раз можно добавить не больше {MapBinding.PerNode} привязок.");
            foreach(var item in adding)
            {
                if(item is not {} binding||!ValidBinding(binding))throw new IOException("Проверьте параметры привязки.");
                int index=list.FindIndex(b=>b.Id==binding.Id);
                if(edit.Action=="rebind"&&index<0)throw new IOException("Привязка уже снята.");
                if(edit.Action=="bind"&&(index>=0||state.Bindings().Any(x=>x.Binding.Id==binding.Id)))throw new IOException("Привязка уже добавлена.");
                if(list.Where((b,i)=>i!=index).Any(b=>b.Same(binding)))throw new IOException("Такая привязка уже есть на этом узле.");
                if(index<0&&list.Count>=MapBinding.PerNode)throw new IOException($"На узле уже {MapBinding.PerNode} привязок.");
                if(index<0)list.Add(binding);else list[index]=binding;
            }
        }
        if(data.Issue is {} issue&&!list.Any(b=>b.Kind=="jira"&&b.Target==issue.Key))data=data with{Issue=null};
        state.Styles[id]=style with{Details=data with{Bindings=list.Count==0?null:list.ToArray()}};
    }

    static MapStyle KeepBindings(MapStyle style,MapDetails? old)
    {
        var data=style.Details;
        if(old is not ({Bindings:not null} or {Anchor:not ""}))
            return data is {Bindings:not null} or {Anchor:not ""}?style with{Details=data with{Bindings=null,Anchor=""}}:style;
        return style with{Details=(data??new()) with{Bindings=old.Bindings,Anchor=old.Anchor}};
    }

    // A pasted copy is a new object: it gets its own binding identifiers and never steals a live anchor.
    static MapDetails FreshBindings(MapDetails data,MapState state,HashSet<string> used)
    {
        var anchor=data.Anchor!=""&&used.Add(data.Anchor)&&state.FindAnchor(data.Anchor)<0?data.Anchor:"";
        var bindings=data.Bindings?.Select(b=>used.Add(b.Id)?b:b with{Id=MapBinding.NewId()}).ToArray();
        return data with{Anchor=anchor,Bindings=bindings};
    }
}

using System.Text.RegularExpressions;
using System.Windows.Documents;

namespace VibeCoder;

// Styling only changes how the draft looks. The text and its Markdown markers reach the agent unchanged.
internal sealed partial class LiveMarkdownBox
{
    [Flags]
    enum Look{None=0,Bold=1,Italic=2,Strike=4,Code=8,Marker=16,Link=32,Url=64,List=128,Rule=256,Prefix=512,Closing=1024}

    static readonly Regex Heading=new(@"^(#{1,6})[ \t]+",RegexOptions.Compiled);
    static readonly Regex Rule=new(@"^[ \t]*([-*_])([ \t]*\1){2,}[ \t]*$",RegexOptions.Compiled);
    static readonly Regex Quote=new(@"^[ \t]*(>[ \t]?)+",RegexOptions.Compiled);
    static readonly Regex Bullet=new(@"\G[ \t]*([-*+]|\d{1,9}[.)])(?:[ \t]+(\[[ xX]\](?:[ \t]+|$))?|(?<=-)$)",RegexOptions.Compiled);
    static readonly Regex CodeSpan=new(@"(`+)(?!`)(.+?)(?<!`)\1(?!`)",RegexOptions.Compiled);
    static readonly Regex Link=new(@"\[([^\]\n]+)\]\(([^)\n]+)\)",RegexOptions.Compiled);
    static readonly Regex Url=new(@"(?<![\w(<])https?://[^\s<>()\[\]]+",RegexOptions.Compiled);
    static readonly Regex Bold=new(@"(\*\*|__)(?=\S)(.+?)(?<=\S)\1",RegexOptions.Compiled);
    static readonly Regex Strike=new(@"~~(?=\S)(.+?)(?<=\S)~~",RegexOptions.Compiled);
    static readonly Regex Italic=new(@"(?<![*\w\\])\*(?=[^\s*])(.+?)(?<=[^\s*\\])\*(?!\*)|(?<![_\w\\])_(?=[^\s_])(.+?)(?<=[^\s_])_(?![_\w])",RegexOptions.Compiled);

    static bool IsFence(string line)=>line.TrimStart().StartsWith("```")||line.TrimStart().StartsWith("~~~");

    bool editingSyntax,refreshPending;

    // Restyles only lines whose text, active link or code-block state changed.
    bool StyleLines(string[] lines,bool all,int caret)
    {
        var paragraphs=Document.Blocks.OfType<Paragraph>().ToList();
        string fenceMarker="";
        bool changed=false;
        editingSyntax=false;
        for(int i=0;i<paragraphs.Count&&i<lines.Length;i++)
        {
            string line=lines[i];
            bool fenced=fenceMarker!="";
            var trimmed=line.TrimStart();
            bool fence=fenced?trimmed.StartsWith(fenceMarker)&&trimmed[fenceMarker.Length..].Trim()=="":
                IsFence(line)&&!(trimmed=="~~~~"&&caret==line.Length-2);
            // Keep a link destination editable while the caret is in it (including Ctrl+K).
            int edit=-1;
            if(!fence&&!fenced&&caret>0&&caret<line.Length&&line.Contains("]("))
                foreach(Match m in Link.Matches(line))
                    if(caret>=m.Groups[2].Index&&caret<m.Index+m.Length){edit=m.Index;editingSyntax=true;break;}
            string key=(fenced?"F":"N")+(fence?"F":"N")+edit+":"+line;
            if(all||paragraphs[i].Tag as string!=key)
            {
                Render(paragraphs[i],line,fenced,fence,edit);
                paragraphs[i].Tag=key;
                changed=true;
            }
            if(fence)fenceMarker=fenced?"":trimmed[..3];
            caret-=line.Length+1;
        }
        return changed;
    }

    void Render(Paragraph p,string line,bool fenced,bool fence,int edit)
    {
        foreach(var property in new[]{TextElement.FontSizeProperty,TextElement.FontWeightProperty,TextElement.FontFamilyProperty,
            TextElement.FontStyleProperty,TextElement.ForegroundProperty,TextElement.BackgroundProperty,Block.BorderThicknessProperty,
            Block.BorderBrushProperty,Block.PaddingProperty})p.ClearValue(property);
        p.Margin=new Thickness(0);
        var looks=new Look[line.Length];
        if(fenced||fence)
        {
            p.FontFamily=Mono;p.FontSize=13.5;p.Padding=new Thickness(6,0,6,0);
            p.SetResourceReference(TextElement.BackgroundProperty,"Rail");
            if(fence)
            {
                int count=line.Length-line.TrimStart().Length+3;
                Array.Fill(looks,Look.Prefix,0,count);
                p.FontSize=12;
                p.SetResourceReference(TextElement.ForegroundProperty,"Muted");
            }
            Emit(p,line,looks);
            return;
        }
        int body=0;
        void Mark(int start,int length,Look look){for(int k=start;k<start+length&&k<looks.Length;k++)looks[k]|=look;}
        if(Heading.Match(line) is {Success:true} heading)
        {
            Mark(0,heading.Length,Look.Prefix);
            p.FontWeight=FontWeights.Bold;
            p.FontSize=heading.Groups[1].Length switch{1=>21,2=>18.5,3=>16.5,_=>15};
            body=heading.Length;
        }
        else if(line!="****"&&Rule.IsMatch(line))
        {
            Array.Fill(looks,Look.Rule);
            p.BorderThickness=new Thickness(0,0,0,1);
            p.SetResourceReference(Block.BorderBrushProperty,"Edge");
            Emit(p,line,looks);
            return;
        }
        else
        {
            if(Quote.Match(line) is {Success:true} quote)
            {
                Mark(0,quote.Length,Look.Prefix);
                p.BorderThickness=new Thickness(3,0,0,0);p.Padding=new Thickness(8,0,0,0);
                p.SetResourceReference(Block.BorderBrushProperty,"Edge");p.SetResourceReference(TextElement.ForegroundProperty,"Muted");
                body=quote.Length;
            }
            if(Bullet.Match(line,body) is {Success:true} bullet)
            {
                var marker=bullet.Groups[1];
                Mark(marker.Index,bullet.Length-(marker.Index-bullet.Index),Look.List);
                body=bullet.Index+bullet.Length;
            }
        }
        Inline(line,looks,body,edit);
        Emit(p,line,looks);
    }

    static void Inline(string line,Look[] looks,int from,int edit)
    {
        var locked=new bool[line.Length];
        void Mark(int start,int length,Look look,bool lockIt=false)
        {
            for(int k=start;k<start+length&&k<looks.Length;k++){looks[k]|=look;if(lockIt)locked[k]=true;}
        }
        bool Free(int start,int length){for(int k=start;k<start+length;k++)if(locked[k])return false;return true;}

        foreach(Match m in CodeSpan.Matches(line,from))
        {
            int marker=m.Groups[1].Length;
            Mark(m.Index,m.Length,Look.Code,true);
            Mark(m.Index,marker,Look.Marker);Mark(m.Index+m.Length-marker,marker,Look.Closing);
        }
        foreach(Match m in Link.Matches(line,from))
        {
            if(!Free(m.Index,m.Length))continue;
            var text=m.Groups[1];var target=m.Groups[2];
            if(edit==m.Index){Mark(m.Index,m.Length,Look.Link,true);continue;}
            Mark(m.Index,1,Look.Marker,true);
            Mark(text.Index,text.Length,Look.Link);
            Mark(text.Index+text.Length,3+target.Length,Look.Url,true);
        }
        foreach(Match m in Url.Matches(line,from))
            if(Free(m.Index,m.Length))Mark(m.Index,m.Length,Look.Link,true);
        foreach(Match m in Bold.Matches(line,from))
        {
            int marker=m.Groups[1].Length;
            if(!Free(m.Index,marker)||!Free(m.Index+m.Length-marker,marker))continue;
            Mark(m.Index,marker,Look.Marker,true);Mark(m.Index+m.Length-marker,marker,Look.Closing,true);
            Mark(m.Index+marker,m.Length-2*marker,Look.Bold);
        }
        foreach(Match m in Strike.Matches(line,from))
        {
            if(!Free(m.Index,2)||!Free(m.Index+m.Length-2,2))continue;
            Mark(m.Index,2,Look.Marker,true);Mark(m.Index+m.Length-2,2,Look.Closing,true);
            Mark(m.Index+2,m.Length-4,Look.Strike);
        }
        foreach(Match m in Italic.Matches(line,from))
        {
            if(!Free(m.Index,1)||!Free(m.Index+m.Length-1,1))continue;
            Mark(m.Index,1,Look.Marker,true);Mark(m.Index+m.Length-1,1,Look.Closing,true);
            Mark(m.Index+1,m.Length-2,Look.Italic);
        }
    }

    void Emit(Paragraph p,string line,Look[] looks)
    {
        p.Inlines.Clear();
        int i=0;
        while(i<line.Length)
        {
            if(chips.TryGetValue(line[i],out var chip))
            {
                var container=chip.Container;
                if(container.Parent is Paragraph owner)owner.Inlines.Remove(container);
                else if(container.Parent is Span span)span.Inlines.Remove(container);
                p.Inlines.Add(container);
                i++;continue;
            }
            int j=i+1;
            while(j<line.Length&&looks[j]==looks[i]&&!chips.ContainsKey(line[j]))j++;
            var source=line[i..j];
            var look=looks[i];
            if((look&(Look.Marker|Look.Closing|Look.Url|Look.List|Look.Rule|Look.Prefix))!=0)
            {
                FrameworkElement visual=new Border{Width=0,Height=1};
                if(look.HasFlag(Look.List))
                {
                    string label=source.Contains('[')?(source.Contains("[ ]")?"☐":"☑"):
                        char.IsDigit(source[0])?source.TrimEnd():"•";
                    var bullet=Text(label,15,"Brand",true);
                    bullet.Margin=new Thickness(1,0,6,0);
                    visual=bullet;
                }
                visual.IsHitTestVisible=false;
                p.Inlines.Add(new InlineUIContainer(visual){Tag=new SyntaxToken(source,look.HasFlag(Look.Marker),(look&(Look.Closing|Look.Url))!=0),BaselineAlignment=BaselineAlignment.TextBottom});
            }
            else p.Inlines.Add(Styled(source,look));
            i=j;
        }
    }

    static Run Styled(string text,Look look)
    {
        var run=new Run(text);
        if(look.HasFlag(Look.Bold))run.FontWeight=FontWeights.Bold;
        if(look.HasFlag(Look.Italic))run.FontStyle=FontStyles.Italic;
        if(look.HasFlag(Look.Strike))run.TextDecorations=TextDecorations.Strikethrough;
        if(look.HasFlag(Look.Code)){run.FontFamily=Mono;run.FontSize=13.5;run.SetResourceReference(TextElement.BackgroundProperty,"Rail");}
        if(look.HasFlag(Look.Link)){run.SetResourceReference(TextElement.ForegroundProperty,"Brand");run.TextDecorations=TextDecorations.Underline;}
        return run;
    }

    internal void ContinueLine()
    {
        var s=Current();
        int start=s.Start==0?0:s.Flat.LastIndexOf('\n',s.Start-1)+1;
        string line=s.Flat[start..s.Start];
        var bullet=Bullet.Match(line);
        if(!bullet.Success||s.Start!=s.End||line=="-"||s.Flat[..start].Split('\n').Count(IsFence)%2!=0)
        {Replace("\n");return;}
        if(line.Length==bullet.Length&&(s.Start==s.Flat.Length||s.Flat[s.Start]=='\n'))
        {
            Selection.Select(PointerAt(start),PointerAt(s.Start));
            Replace("");
            return;
        }
        var mark=bullet.Groups[1];
        string next=mark.Value;
        if(char.IsDigit(next[0]))next=(int.Parse(next[..^1])+1).ToString()+next[^1];
        Replace("\n"+line[..mark.Index]+next+" "+(bullet.Groups[2].Success?"[ ] ":""));
    }

    // ---- Formatting commands: they edit the Markdown text itself. ----

    internal void Format(string id)
    {
        var s=Current();
        string flat=s.Flat;
        int from=Math.Min(s.Start,s.End),to=Math.Max(s.Start,s.End);
        int start=from,end=to;
        void Wrap(string marker)
        {
            int m=marker.Length;
            if(from>=m&&to+m<=flat.Length&&flat.Substring(from-m,m)==marker&&flat.Substring(to,m)==marker)
            {
                flat=flat.Remove(to,m).Remove(from-m,m);start=from-m;end=to-m;
            }
            else if(to-from>=2*m&&flat.Substring(from,m)==marker&&flat.Substring(to-m,m)==marker)
            {
                flat=flat.Remove(to-m,m).Remove(from,m);start=from;end=to-2*m;
            }
            else
            {
                flat=flat.Insert(to,marker).Insert(from,marker);start=from+m;end=to+m;
            }
        }
        void Prefix(string prefix,bool numbered=false)
        {
            int lineStart=from==0?0:flat.LastIndexOf('\n',from-1)+1;
            int lineEnd=flat.IndexOf('\n',to);if(lineEnd<0)lineEnd=flat.Length;
            var lines=flat[lineStart..lineEnd].Split('\n');
            string Marker(int i)=>numbered?(i+1)+". ":prefix;
            bool present=lines.Select((l,i)=>l.StartsWith(Marker(i))).All(x=>x);
            var block=string.Join('\n',lines.Select((l,i)=>present?l[Marker(i).Length..]:Marker(i)+l));
            flat=flat[..lineStart]+block+flat[lineEnd..];
            start=lineStart;end=lineStart+block.Length;
            if(lines.Length==1&&from==to){start=end=present?Math.Max(lineStart,from-Marker(0).Length):from+Marker(0).Length;}
        }
        void Fence()
        {
            string before=from>0&&flat[from-1]!='\n'?"\n":"",after=to<flat.Length&&flat[to]!='\n'?"\n":"";
            string open=before+"```\n",close="\n```"+after;
            flat=flat[..from]+open+flat[from..to]+close+flat[to..];
            start=from+open.Length;end=start+(to-from);
        }
        switch(id)
        {
            case "bold":Wrap("**");break;
            case "italic":Wrap("*");break;
            case "strike":Wrap("~~");break;
            case "code":if(flat[from..to].Contains('\n'))Fence();else Wrap("`");break;
            case "codeblock":Fence();break;
            case "heading":Prefix("# ");break;
            case "quote":Prefix("> ");break;
            case "list":Prefix("- ");break;
            case "ordered":Prefix("",true);break;
            case "check":Prefix("- [ ] ");break;
            case "link":
            {
                var existing=Link.Matches(flat).FirstOrDefault(m=>from>=m.Index&&to<=m.Index+m.Length);
                if(existing!=null)
                {
                    var target=existing.Groups[2];
                    start=target.Index;end=start+target.Length;
                    break;
                }
                string text=flat[from..to];
                string inserted="["+(text==""?"текст":text)+"](https://)";
                flat=flat[..from]+inserted+flat[to..];
                start=from+inserted.Length-9;end=from+inserted.Length-1;
                break;
            }
            default:return;
        }
        Edit(()=>Build(flat,start,end));
        Focus();
    }
}

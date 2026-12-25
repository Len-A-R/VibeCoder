using System.Text.RegularExpressions;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace VibeCoder;

public sealed partial record SourceLink(string Path,int First=0,int Last=0)
{
    [GeneratedRegex(@"(?:#L(?<first>[0-9]+)(?:C[0-9]+)?(?:[-–—]L?(?<last>[0-9]+)(?:C[0-9]+)?)?|:(?<first>[0-9]+)(?::[0-9]+)?(?:[-–—](?<last>[0-9]+))?)$",RegexOptions.IgnoreCase)]
    private static partial Regex Anchor();
    [GeneratedRegex(@"(?:строк[аиуе]?|lines?|#L)\s*(?<first>[0-9]+)(?:\s*[-–—]\s*L?(?<last>[0-9]+))?",RegexOptions.IgnoreCase)]
    private static partial Regex RangeInTitle();
    public bool IsMap=>System.IO.Path.GetExtension(Path).ToLowerInvariant() is ".vmap" or ".xmind" or ".mm";
    public static Uri? External(string? value)
    {
        if(string.IsNullOrWhiteSpace(value)||value.Length>8192||value.Contains('\\')||value.Any(char.IsControl)||
            !Uri.TryCreate(value,UriKind.Absolute,out var uri))return null;
        if(uri.Scheme is "http" or "https")return uri.Host!=""&&uri.UserInfo==""?uri:null;
        if(uri.Scheme!="mailto"||uri.Host==""||uri.UserInfo==""||uri.UserInfo.Contains(':')||
            uri.Fragment!=""||Uri.UnescapeDataString(value).Any(char.IsControl))return null;
        return uri;
    }
    public static (string Document,string Sheet,string Anchor)? SheetAddress(string? text)
    {
        if(text==null||text.Length>400||!text.StartsWith("vibecoder://sheet/",StringComparison.OrdinalIgnoreCase))return null;
        var parts=text.Split('/');
        if(parts.Length is not (5 or 6)||parts[3].Length==0||parts[4].Length==0||
            parts.Skip(3).Any(p=>p.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c!='-'&&c!='_'))||
            parts.Length==6&&!Guid.TryParseExact(parts[5],"N",out _))return null;
        return (parts[3],parts[4],parts.Length==6?parts[5]:"");
    }
    public static string? IssueKey(Uri uri)
    {
        if(uri.Scheme is not ("http" or "https"))return null;
        var match=Regex.Match(uri.AbsolutePath,@"/browse/([A-Za-z][A-Za-z0-9_]*-\d+)/?$",RegexOptions.IgnoreCase);
        return match.Success?match.Groups[1].Value.ToUpperInvariant():null;
    }
    public bool IsPicture=>System.IO.Path.GetExtension(Path).ToLowerInvariant() is
        ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".bmp" or ".tif" or ".tiff";
    public bool IsFolder=>Path.EndsWith('/');
    public static SourceLink? Parse(string? address,string label)
    {
        if(string.IsNullOrWhiteSpace(address)||address.Length>8192)return null;
        var path=address.Trim().Replace('\\','/');
        if(path.StartsWith("file:///",StringComparison.OrdinalIgnoreCase))path=path[7..];
        else if(path.StartsWith("sandbox:/",StringComparison.OrdinalIgnoreCase))path=path[8..];
        if(path.Contains("://")||path.StartsWith('#'))return null;
        int first=0,last=0;
        var anchor=Anchor().Match(path);
        if(anchor.Success)
        {
            if(!int.TryParse(anchor.Groups["first"].Value,out first)||first==0)return null;
            if(anchor.Groups["last"].Success&&!int.TryParse(anchor.Groups["last"].Value,out last))return null;
            path=path[..anchor.Index];
        }
        if(path.Contains('#')||path.Contains('?'))return null;
        path=Uri.UnescapeDataString(path).Replace('\\','/');
        if(path.Length>3&&path[0]=='/'&&path[2]==':')path=path[1..];
        bool drive=path.Length>2&&char.IsAsciiLetter(path[0])&&path[1]==':'&&path[2]=='/';
        if(path.StartsWith("//")||path.Any(char.IsControl)||path.AsSpan(drive?2:0).Contains(':')||path.IndexOfAny(['*','"','<','>','|'])>=0)return null;
        if(path.EndsWith('/'))return first==0&&path.TrimEnd('/').Length>(drive?2:0)?new(path):null;
        var caption=RangeInTitle().Match(label);
        if(caption.Success&&int.TryParse(caption.Groups["first"].Value,out int start)&&start>0&&(first==0||first==start))
        {
            first=start;
            if(last==0&&int.TryParse(caption.Groups["last"].Value,out int end))last=end;
        }
        if(path==""||last!=0&&last<first||first==0&&!System.IO.Path.HasExtension(path))return null;
        return new(path,first,Math.Max(first,last));
    }

    // Some agents cite code as text, for example `Source/Unit.pas:142` or `Unit.pas:12-15`, instead of a Markdown link.
    const string Anchored=@"\.[A-Za-z][A-Za-z0-9_+-]{0,11}(?::[0-9]+(?::[0-9]+)?(?:[-–—][0-9]+)?|#L[0-9]+(?:[-–—]L?[0-9]+)?)";
    [GeneratedRegex(@"^(?:[A-Za-z]:[\\/]|[\\/])?(?:[^\s\\/:*?""<>|`]+[\\/])*[^\s\\/:*?""<>|`]*[^\s\\/:*?""<>|`.]"+Anchored+"$")]
    private static partial Regex Cited();
    [GeneratedRegex(@"(?<![\w./\\:-])(?:[A-Za-z]:[\\/]|/)?(?:[\w.-]+[\\/])+[\w.-]*\w"+Anchored+@"(?![\w])")]
    private static partial Regex CitedInText();
    [GeneratedRegex(@"^(?:[A-Za-z]:[\\/]|[\\/])?(?:[^\s\\/:*?""<>|`]+[\\/])*[^\s\\/:*?""<>|`]*[^\s\\/:*?""<>|`.]\.(?<extension>[A-Za-z][A-Za-z0-9_+-]{0,11})$")]
    private static partial Regex FileName();
    // Without a line `Unit.pas` looks like `TRZPVar.Execute`. Only usual file types count as a file name.
    static readonly HashSet<string> FileTypes=new(StringComparer.OrdinalIgnoreCase){
        "vmap","xmind","zip","7z","rar","doc","docx","xls","xlsx","ppt","pptx","png","jpg","jpeg","webp","gif","bmp","tif","tiff","pdf","mp4","webm","mov","mp3","wav","ogg",
        "pas","dpr","dpk","dproj","dfm","fmx","inc","lpr","lfm","cs","csproj","sln","slnx","props","targets","xaml","axaml","vb","vbproj",
        "fs","fsproj","razor","cshtml","resx","sql","md","txt","log","csv","json","jsonc","xml","xsd","xsl","yaml","yml","ini","cfg","conf","config",
        "toml","env","js","mjs","cjs","ts","tsx","jsx","vue","svelte","css","scss","less","html","htm","py","ipynb","ps1","psm1","psd1","sh","bash",
        "bat","cmd","c","h","cpp","hpp","cc","cxx","hxx","java","kt","kts","gradle","go","rs","rb","php","swift","m","mm","dart","lua","r",
        "pl","pm","proto","graphql","tf","dockerfile","cmake","mk","make","rc","def","manifest","plist","gitignore","editorconfig"};
    /// <summary>A whole code span that names a file, possibly with a line.</summary>
    public static SourceLink? FromText(string text)
    {
        text=text.Trim();
        if(text.Length>1024)return null;
        if(text.EndsWith('/')||text.EndsWith('\\'))return Parse(text,"") is {IsFolder:true} folder?folder:null;
        if(Cited().IsMatch(text))return Parse(text,"") is {First:>0} line?line:null;
        return FileName().Match(text) is {Success:true} name&&FileTypes.Contains(name.Groups["extension"].Value)&&
            Parse(text,"") is {First:0} file?file:null;
    }
    /// <summary>File locations with a folder inside ordinary text. A bare name is too ambiguous in prose.</summary>
    public static IEnumerable<(int Index,int Length,SourceLink Link)> InText(string text)
    {
        if(text.Length>100000)yield break;
        foreach(Match match in CitedInText().Matches(text))
            if(Parse(match.Value,"") is {First:>0} link)yield return (match.Index,match.Length,link);
    }
    public bool Bare=>Path.IndexOfAny(['/','\\'])<0;

    /// <summary>Project files with this name, for a bare citation such as `Unit.pas:42`.</summary>
    public static List<string> Find(string folder,string name,int limit=2,CancellationToken cancel=default)
    {
        var found=new List<string>();
        if(name==""||name.IndexOfAny(['/','\\','*','?'])>=0||name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars())>=0||!Directory.Exists(folder))
            return found;
        var options=new EnumerationOptions{IgnoreInaccessible=true,MatchCasing=MatchCasing.CaseInsensitive,
            AttributesToSkip=FileAttributes.System|FileAttributes.ReparsePoint};
        var pending=new Queue<string>();
        pending.Enqueue(folder);
        int visited=0;
        while(pending.TryDequeue(out var directory)&&found.Count<limit&&visited<50000)
        {
            cancel.ThrowIfCancellationRequested();
            visited++;
            try
            {
                found.AddRange(Directory.EnumerateFiles(directory,name,options).Take(limit-found.Count));
                foreach(var child in Directory.EnumerateDirectories(directory,"*",options))
                    if(System.IO.Path.GetFileName(child) is not (".git" or ".vs" or ".agent-work" or "node_modules" or "bin" or "obj"))
                        pending.Enqueue(child);
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
        }
        return found;
    }

    public string Location=>First==0?"":First==Last?"строка "+First:$"строки {First}–{Last}";
    public string Caption(string name)=>First==0||RangeInTitle().IsMatch(name)?name:name+" ("+Location+")";
    public (int Start,int Length)? Selection(string text)
    {
        if(First<1)return null;
        int start=0;
        for(int i=1;i<First;i++)
        {
            int newline=text.IndexOf('\n',start);
            if(newline<0)return null;
            start=newline+1;
        }
        int end=start;
        for(int i=First;i<=Math.Max(First,Last);i++)
        {
            end=text.IndexOf('\n',end);
            if(end<0){end=text.Length;break;}
            if(i==Last||Last==0)break;
            end++;
        }
        if(end>start&&text[end-1]=='\r')end--;
        return (start,end-start);
    }
}

// Limited to one Markdown document. A folder introducing a table or list scopes
// the short file names below it, even in directories excluded from project search.
public sealed class SourceLinkContext
{
    readonly Dictionary<string,string> paths=new(StringComparer.OrdinalIgnoreCase);
    string folder="",pictureFolder="";

    // In some replies the only directory is given after the list of screenshots.
    public void Scan(MarkdownDocument document)
    {
        var folders=document.Descendants<CodeInline>().Select(c=>SourceLink.FromText(c.Content))
            .Where(s=>s?.IsFolder==true).Select(s=>s!.Path).Distinct(StringComparer.Ordinal).Take(2).ToArray();
        pictureFolder=folders.Length==1?folders[0]:"";
    }

    public void NextSection()=>folder="";
    public SourceLink Resolve(SourceLink target)
    {
        if(target.IsFolder)folder=target.Path;
        else if(!target.Bare)paths[target.Path[(target.Path.LastIndexOf('/')+1)..]]=target.Path;
        else if(folder.Length>0)return target with {Path=folder+target.Path};
        else if(paths.TryGetValue(target.Path,out var path))return target with {Path=path};
        else if(pictureFolder!=""&&target.IsPicture)return target with{Path=pictureFolder+target.Path};
        return target;
    }
}

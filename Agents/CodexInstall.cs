using System.Collections.Concurrent;
using System.Diagnostics;

namespace VibeCoder;

internal static class CodexInstall
{
    // Codex Desktop can update its CLI independently of the executable in Programs.
    static readonly ConcurrentDictionary<(string Path,long Stamp,long Size),string> versions=new();

    internal static string? Find(string local)
    {
        var bundled=Path.Combine(local,@"Programs\OpenAI\Codex\bin\codex.exe");
        var root=Path.Combine(local,@"OpenAI\Codex\bin");
        var files=new List<string>();
        if(File.Exists(bundled))files.Add(bundled);
        if(Directory.Exists(root))
        {
            var options=new EnumerationOptions{IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint};
            try
            {
                foreach(var dir in Directory.EnumerateDirectories(root,"*",options))
                {
                    if(!Path.GetFileName(dir).All(char.IsAsciiHexDigit))continue;
                    var cli=Path.Combine(dir,"codex.exe");
                    if(File.Exists(cli))files.Add(cli);
                }
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
        }
        if(files.Count<=1)return files.FirstOrDefault();
        return Select(files,ReadVersion);
    }

    internal static string? Select(IEnumerable<string> candidates,Func<string,string> version)
    {
        return candidates.Select(path=>{
            string tag=version(path).Trim();
            var parts=tag.Split('+')[0].Split('-',2);
            bool valid=Version.TryParse(parts[0],out var number);
            // Desktop can ship the current model catalog in an alpha while Programs still has an older stable CLI.
            int revision=0;
            if(valid&&parts.Length==2)int.TryParse(parts[1].Split('.').Last(),out revision);
            return (path,number,stable:valid&&parts.Length==1,revision);
        }).OrderByDescending(x=>x.number).ThenByDescending(x=>x.stable).ThenByDescending(x=>x.revision)
          .Select(x=>x.path).FirstOrDefault();
    }

    static string ReadVersion(string path)
    {
        try
        {
            var file=new FileInfo(path);
            var key=(path,file.LastWriteTimeUtc.Ticks,file.Length);
            if(versions.TryGetValue(key,out var known))return known;
            using var cli=Process.Start(new ProcessStartInfo(path,"--version")
            {
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,
                WorkingDirectory=file.DirectoryName!
            });
            if(cli==null)return "";
            var output=cli.StandardOutput.ReadToEndAsync();
            cli.BeginErrorReadLine();
            if(!cli.WaitForExit(1500)){cli.Kill(true);return "";}
            if(cli.ExitCode!=0||!output.Wait(300))return "";
            var fields=output.Result.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
            if(fields.Length<2||fields[0]!="codex-cli")return "";
            return versions[key]=fields[1];
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {return "";}
    }
}

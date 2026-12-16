namespace VibeCoder.Runtime;

// Called directly by the desktop UI. No path, program or configuration setters on the relay.
public static class LocalRepository
{
    public static Task Init(string path,string branch,CancellationToken cancel)=>
        GitSetup.Initialize(GitConfig.Current,path,branch,cancel);
    public static Task Clone(string source,string path,string branch,CancellationToken cancel)=>
        GitSetup.Clone(GitConfig.Current,source,path,branch,false,false,cancel);
    public static (string Exe,string Name,string Email) Options=>
        (GitConfig.Current.Executable,GitConfig.Current.Default.Name,GitConfig.Current.Default.Email);
    public static async Task<string> Configure(string executable,string name,string mail,CancellationToken cancel)
    {
        var identity=new GitIdentity(name.Trim(),mail.Trim());identity.Validate();
        var config=GitConfig.Current with {Executable=executable.Trim(),Default=identity};
        var version=await config.Verify(cancel);GitConfig.Current=config;
        return version;
    }
}

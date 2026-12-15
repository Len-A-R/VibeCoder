namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task RepositoryChecks(MainWindow w,CancellationToken cancel)
    {
        var parent=Directory.CreateDirectory(Path.Combine(App.DataDir,"Набор проектов")).FullName;
        var a=Directory.CreateDirectory(Path.Combine(parent,"9.2.0")).FullName;
        var b=Directory.CreateDirectory(Path.Combine(parent,"Taskman","C#")).FullName;
        var hidden=Directory.CreateDirectory(Path.Combine(parent,".agent-work","test")).FullName;
        var sub=Directory.CreateDirectory(Path.Combine(a,"src")).FullName;
        Task<string> Git(string path,params string[] args)=>MainWindow.GitRead(path,cancel,
            ["-c","user.name=Test","-c","user.email=test@example.test","-c","commit.gpgSign=false",
             "-c","core.hooksPath="+Path.Combine(App.DataDir,"no-hooks"),..args]);
        await Git(a,"init","-q","-b","feature/9.2.0");
        await Git(b,"init","-q","-b","csharp","--separate-git-dir",Path.Combine(App.DataDir,"repo-metadata"));
        await Git(hidden,"init","-q");
        var bad=Directory.CreateDirectory(Path.Combine(parent,"missing")).FullName;
        File.WriteAllText(Path.Combine(bad,".git"),"gitdir: ../not-there");
        var found=await Task.Run(()=>GitRepository.Discover(parent,cancel),cancel);
        Check(found.Select(r=>r.Name).SequenceEqual(["9.2.0","Taskman/C#"]),"recursive discovery handles .git files, skips scratch and broken repositories");
        var current=(await GitRepository.Discover(sub,cancel)).Single();
        Check(current.Folder==sub&&current.Root==a,"existing project inside working tree preserves its scope");
        Check((await GitRepository.Discover(Path.GetDirectoryName(b)!,cancel)).Single().Root==b,"only nested repository detected");
        Check((await GitRepository.Discover(a,cancel)).Single().Root==a,"direct repository recognized");
        File.WriteAllText(Path.Combine(a,"Order.txt"),"staged");
        await Git(a,"add","Order.txt");
        File.AppendAllText(Path.Combine(a,"Order.txt")," and working");
        Check(GitRepository.ChangedFiles(await MainWindow.ReadGitStatus(a,cancel))==1,"one file counted once across index and working directory");
    }
}

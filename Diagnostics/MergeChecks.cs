using System.Text;
using static VibeCoder.MainWindow;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task MergeChecks(MainWindow w,CancellationToken cancel)
    {
        var utf=GitEncoding.All[0];
        static void Refuses(Action action,string description)
        {
            try{action();}catch(IOException){Check(true,description);return;}
            throw new InvalidOperationException(description);
        }
        var markers="<<<<<<< main\none\n||||||| common\nbase\n=======\ntwo\n>>>>>>> feature\n";
        var sample=new MergeDocument("one","two",markers,7,Encoding.UTF8,false);
        Check(sample.Pending==1&&sample.Result=="one"&&sample.Blocks[0].Theirs=="two","diff3 with no final newline");
        Refuses(()=>sample.Encode(),"cannot save a pending conflict");
        sample.Choose(0,MergeChoice.Both);
        Check(Encoding.UTF8.GetString(sample.Encode()!)=="one\ntwo","accept both inserts exactly one missing line break");
        sample.Edit(0,3,"edited",0);
        Check(sample.Pending==1,"editing a chosen conflict requires review");
        sample.Choose(0,MergeChoice.Manual);
        Check(Encoding.UTF8.GetString(sample.Encode()!)=="edited\ntwo","manual resolution retains typed text");
        sample.Edit(0,0,"<<<<<<< stale\r\n",0);
        sample.Choose(0,MergeChoice.Manual);
        Refuses(()=>sample.Encode(),"refuse unresolved markers even after manual confirmation");
        Refuses(()=>new MergeDocument("a","b","<<<<<<< main\na\n=======\nb",7,Encoding.UTF8,false),"reject malformed marker set");
        var custom=new MergeDocument("first\nlast\n","first\nnew\nlast\n",
            "first\r\n<<<<<<<<< main\r\n=========\r\nnew\r\n>>>>>>>>> other\r\nlast\n",9,Encoding.UTF8,true);
        custom.Choose(0,MergeChoice.Theirs);
        Check(Encoding.UTF8.GetString(custom.Encode()!)=="\uFEFFfirst\r\nnew\r\nlast\n","empty side, custom markers, mixed endings and BOM");
        var whole=new MergeDocument("a","b","manual",7,Encoding.UTF8,false);
        Check(whole.WholeFile&&whole.Result=="manual"&&whole.Pending==1,"previously edited file without markers is retained");
        var root=Directory.CreateDirectory(Path.Combine(App.DataDir,"Merge workspace")).FullName;
        Task<string> Git(params string[] args)=>GitRead(root,cancel,args);
        await Git("init","-q","-b","main");
        await Git("config","--local","user.name","Test Author");
        await Git("config","--local","user.email","test@example.test");
        await Git("config","--local","commit.gpgSign","false");
        await Git("config","--local","core.autocrlf","false");
        await Git("config","--local","core.hooksPath",Path.Combine(root,"no-hooks"));
        await Git("config","--local","merge.conflictStyle","diff3");
        const string name="src/Доставка [1].cs";
        Directory.CreateDirectory(Path.Combine(root,"src"));
        string PathOf(string file)=>Path.Combine(root,file);
        const string initial="""
            namespace Shop.Services;

            public static class Delivery
            {
                private const int StandardDays = 5;
                private const decimal FlatRate = 350m;

                public static decimal Cost(decimal amount)
                {
                    if (amount <= 0m)
                        return 0m;

                    return FlatRate;
                }

                public static string Describe()
                {
                    return "Обычная доставка";
                }
            }
            """;
        var windows=GitEncoding.All.Single(e=>e.CodePage==1251);
        void Write(string file,string text)=>File.WriteAllText(PathOf(file),text);
        Write(name,initial);Write("gone.txt","base\n");
        File.WriteAllText(PathOf("legacy.txt"),"Сумма\r\n",windows.Charset);
        Write("binary.dat","A\0B");
        await Git("add","-A");await Git("commit","-qm","Base");
        await Git("switch","-c","feature");
        Write(name,initial.Replace("350m","250m").Replace("Обычная доставка","Быстрая доставка"));
        File.Delete(PathOf("gone.txt"));
        File.WriteAllText(PathOf("legacy.txt"),"Скидка\r\n",windows.Charset);
        Write("binary.dat","A\0X");
        await Git("add","-A");await Git("commit","-qm","Feature");
        await Git("switch","main");
        Write(name,initial.Replace("350m","300m").Replace("Обычная доставка","Доставка по городу"));
        Write("gone.txt","keep\n");
        File.WriteAllText(PathOf("legacy.txt"),"Цена\r\n",windows.Charset);
        Write("binary.dat","A\0Y");
        await Git("commit","-qam","Main");
        try{await Git("merge","--no-edit","feature");}catch(IOException){}
        var head=await Git("rev-parse","HEAD");
        var status=await ReadGitStatus(root,cancel);
        Check(status.Changes.Count(x=>x.Group==GitGroup.Conflict)==4,"real merge with four unmerged paths");
        Write("other.txt","staged\n");await Git("add","other.txt");
        Write(name,File.ReadAllText(PathOf(name)).Replace("StandardDays = 5","StandardDays = 4"));
        var merge=await GitMerge.Open(root,name,cancel);
        var doc=merge.Decode(utf);
        Check(doc.Pending==2&&doc.Left.Contains("300m")&&doc.Right.Contains("250m")&&doc.Result.Contains("StandardDays = 4"),
            "index sides and preexisting edits outside conflicts");
        doc.Choose(0,MergeChoice.Both);
        doc.Choose(1,MergeChoice.Theirs);
        Check(doc.Pending==0&&doc.Result.Contains("300m")&&doc.Result.Contains("250m")&&doc.Result.Contains("Быстрая доставка"),
            "resolve individual blocks after changing offset");
        string previous=File.ReadAllText(PathOf(name));
        Write(name,previous+"// external\n");
        bool stale=false;
        try{await merge.Save(doc,cancel);}catch(IOException ex){stale=ex.Message.Contains("диске");}
        Check(stale&&File.ReadAllText(PathOf(name)).EndsWith("// external\n"),"do not overwrite concurrent disk edits");
        Write(name,previous);
        var legacy=await GitMerge.Open(root,"legacy.txt",cancel);
        var encoded=legacy.Decode(windows);encoded.Choose(0,MergeChoice.Theirs);
        await legacy.Save(encoded,cancel);
        Check(File.ReadAllBytes(PathOf("legacy.txt")).SequenceEqual(windows.Charset.GetBytes("Скидка\r\n")),
            "Windows-1251 and CRLF preserved");
        var deleted=await GitMerge.Open(root,"gone.txt",cancel);
        var removal=deleted.Decode(utf);removal.Choose(0,MergeChoice.Theirs);
        Check(removal.Delete&&deleted.TheirsDeleted,"explicit delete choice for modify/delete");
        await deleted.Save(removal,cancel);
        Check(!File.Exists(PathOf("gone.txt"))&&(await Git("ls-files","-u","--","gone.txt"))=="","stage chosen deletion");
        bool binary=false;
        try{await GitMerge.Open(root,"binary.dat",cancel);}catch(IOException ex){binary=ex.Message.Contains("Двоичные");}
        Check(binary,"binary conflict remains untouched");
        await merge.Save(doc,cancel);
        Check((await Git("ls-files","-u","--",":(literal)"+name))==""&&(await Git("ls-files","-u","--","binary.dat"))!=""&&
            (await Git("show",":other.txt")).Trim()=="staged"&&await Git("rev-parse","HEAD")==head,
            "stage only the selected conflict, preserve unrelated index and HEAD");
        stale=false;
        try{await merge.Save(doc,cancel);}catch(IOException ex){stale=ex.Message.Contains("Индекс");}
        Check(stale,"do not overwrite external index resolution");
    }
}

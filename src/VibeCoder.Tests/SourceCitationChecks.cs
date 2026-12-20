using VibeCoder;
using VibeCoder.Runtime;

// Agents such as Kimi cite code as `Source/Unit.pas:142` instead of Markdown links.
static class SourceCitationChecks
{
    internal static void Run(string root,Action<bool,string> check)
    {
        check(SourceLink.FromText("Source/Supply/RzpVarUtils.pas:142") is {Path:"Source/Supply/RzpVarUtils.pas",First:142,Last:142}&&
            SourceLink.FromText(" RzpVarUtils.pas:525 ") is {Path:"RzpVarUtils.pas",First:525,Bare:true}&&
            SourceLink.FromText("src/app.cs:12-15") is {First:12,Last:15}&&SourceLink.FromText("src/app.cs#L7") is {First:7}&&
            SourceLink.FromText(@"D:\work\OKP\Source\Unit.pas:28") is {Path:"D:/work/OKP/Source/Unit.pas",First:28}&&
            SourceLink.FromText("CREATE_Procedure5.sql:46671:3") is {First:46671},
            "code span with a file and line is a source citation");
        check(SourceLink.FromText("CommandAPI.pas") is {Path:"CommandAPI.pas",First:0,Bare:true}&&
            SourceLink.FromText("uRZPEditorVarParams_OLD.pas") is {First:0}&&SourceLink.FromText("Source/Forms/Main.dfm") is {Path:"Source/Forms/Main.dfm"}&&
            SourceLink.FromText("appsettings.Development.json") is {First:0}&&SourceLink.FromText("README.md") is {First:0},
            "code span with a usual file name is a file citation");
        check(new[]{"TRZPVar.Execute","System.IO","Orders.Status","obj.Name","DoReadWrhInfo","TRZPEditorVarParamsForm.VariantCreating",
                "Console.WriteLine","dbo.CheckOrder"}.All(text=>SourceLink.FromText(text)==null),
            "member access is not mistaken for a file name");
        check(new[]{"OrderId","STC_POT","12:30","v1.2:3","src/app.cs:0","https://example.com/a.js:12",
                "a b.cs:12","file.cs:12x","p_stc_POT_Update"}.All(text=>SourceLink.FromText(text)==null),
            "ordinary code spans, times, versions and URLs are not citations");
        var prose="Процедура собирает данные: `x`, SQLScripts/CreateWorkDB/CREATE_Procedure5.sql:46671, Source/OKPServer/DM.pas:16085; "+
            "версия 1.2:3, время 12:30, адрес https://example.com/src/a.js:12 и RzpVarUtils.pas:610.";
        var found=SourceLink.InText(prose).ToArray();
        check(found.Length==2&&found[0].Link is {Path:"SQLScripts/CreateWorkDB/CREATE_Procedure5.sql",First:46671}&&
            prose.Substring(found[1].Index,found[1].Length)=="Source/OKPServer/DM.pas:16085",
            "prose cites only paths with a folder");
        var project=Directory.CreateDirectory(Path.Combine(root,"citations")).FullName;
        Directory.CreateDirectory(Path.Combine(project,"Source","Supply"));
        Directory.CreateDirectory(Path.Combine(project,"bin"));
        Directory.CreateDirectory(Path.Combine(project,"Old"));
        File.WriteAllText(Path.Combine(project,"Source","Supply","RzpVarUtils.pas"),"unit RzpVarUtils;");
        File.WriteAllText(Path.Combine(project,"bin","RzpVarUtils.pas"),"build copy");
        File.WriteAllText(Path.Combine(project,"Source","Supply","Twin.pas"),"one");
        File.WriteAllText(Path.Combine(project,"Old","Twin.pas"),"two");
        check(SourceLink.Find(project,"rzpvarutils.pas") is [var only]&&only.EndsWith(Path.Combine("Supply","RzpVarUtils.pas"))&&
            SourceLink.Find(project,"Twin.pas").Count==2&&SourceLink.Find(project,"Missing.pas").Count==0&&
            SourceLink.Find(project,"../RzpVarUtils.pas").Count==0&&SourceLink.Find(project,"*.pas").Count==0,
            "bare file name resolves to the only project file outside build output");
        var unique=ProjectFiles.ReadCore(project,new("read-reference",Text:"RzpVarUtils.pas"),default);
        var twin=ProjectFiles.ReadCore(project,new("read-reference",Text:"Twin.pas"),default);
        var folder=ProjectFiles.ReadCore(project,new("read-file",Text:"RzpVarUtils.pas"),default);
        check(unique.Live=="unit RzpVarUtils;"&&twin.Error.Contains("несколько")&&folder.Error!="",
            "devices open a bare citation only when its file is unique");
    }
}

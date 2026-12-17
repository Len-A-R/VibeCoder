using System.Text;
using System.Windows.Threading;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task SourceChecks(MainWindow w,CancellationToken cancel)
    {
        var folder=Directory.CreateDirectory(Path.Combine(App.DataDir,"SQL")).FullName;
        var file=Path.Combine(folder,"fix_files.sql");
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        const string query="UPDATE Orders SET Status = 'Проверено' WHERE Id = 42; -- Обновление";
        var bytes=Encoding.GetEncoding(1251).GetBytes(string.Join("\r\n",Enumerable.Repeat(query,3100)));
        File.WriteAllBytes(file,bytes);
        Check(Platform.ReadTextFile(file,0).CodePage==1251&&Platform.ReadTextFile(file,1251).Text.Contains("Проверено")&&
            !Platform.ReadTextFile(file,65001).Text.Contains("Проверено"),"auto and explicit encoding for SQL files");
        var other=Path.Combine(folder,"test.txt");
        File.WriteAllText(other,"Пример",Encoding.BigEndianUnicode);
        Check(Platform.ReadTextFile(other,0)==("Пример",1201),"recognize UTF-16BE BOM");
        w.Switch(folder);w.Width=1500;
        var chat=w.Add(new PageState{Agent="Codex",Kind=Kind.Chat,Direct=true,Title="Кодировка файлов",SideFraction=.56});
        chat.Add("Вы","Покажи запросы к таблице заказов.");
        chat.Add("Codex","[fix_files.sql, строки 2175–2178](fix_files.sql#L2175)");
        w.Arrange([chat],false);await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        var pane=(ChatPane)w.Dock.ActiveContent;
        chat.SideOpen=true;
        var space=pane.Workspace!;
        space.ShowSource(new("fix_files.sql",2175,2178));
        var side=(SideFiles)space.ActiveView!;
        var encoding=Descendants<FileEncodingPicker>(side).Single();
        TextBox? Editor()=>Descendants<TextBox>(side).FirstOrDefault(t=>t.IsReadOnly);
        await WaitForRepo(()=>Editor()?.SelectedText.Contains("Проверено")==true,"CP1251 SQL selection loads in side pane",cancel);
        encoding.SelectedItem=GitEncoding.All.Single(e=>e.CodePage==65001);
        await WaitForRepo(()=>Editor()?.SelectedText.Contains('�')==true,"explicit UTF-8 reloads the same range",cancel);
        encoding.SelectedItem=GitEncoding.All.Single(e=>e.CodePage==1251);
        await WaitForRepo(()=>Editor()?.SelectedText.Contains("Проверено")==true&&Editor()!.GetFirstVisibleLineIndex()>2000,
            "changing encoding restores the line in view",cancel);
        Check(Editor()!.SelectedText.Split('\n').Length==4&&File.ReadAllBytes(file).SequenceEqual(bytes),"decoding leaves source bytes untouched");
        await WaitForRepo(()=>Descendants<SourceLines>(side).Any(v=>v.Colors.Any(t=>t.Style=="SyntaxKeyword")),
            "SQL highlighted in a long source file opened at a line range",cancel);
        var styles=Descendants<SourceLines>(side).Single().Colors.Select(t=>t.Style).ToHashSet();
        Check(styles.IsSupersetOf(["SyntaxKeyword","SyntaxString","SyntaxComment","SyntaxNumber"]),
            "SQL styles for keywords, comments, strings and numbers: "+string.Join(",",styles));
        await Capture(w,"source-encoding");
        var shortFile=Path.Combine(folder,"fix_orders.sql");
        const string shortSql="[headline]\r\n[script]\r\n-- Проверка поставки\r\nDECLARE @OrderId INT = 42;\r\n"+
            "EXEC dbo.CheckOrder @OrderId;\r\nUPDATE Orders SET Status = 'Проверено'\r\nWHERE Id = @OrderId;";
        File.WriteAllText(shortFile,shortSql,Encoding.GetEncoding(1251));
        space.ShowSource(new("fix_orders.sql"));
        await WaitForRepo(()=>space.ActiveView is SideFiles small&&Descendants<SourceLines>(small).Any(v=>
            v.Editor.Text==shortSql&&v.Colors.Any(t=>t.Style=="SyntaxKeyword")&&v.Colors.Any(t=>t.Style=="SyntaxComment")),
            "mixed header and SQL script without a line anchor uses syntax colors",cancel);
        await Capture(w,"source-sql");
        w.OpenFile(file);
        await WaitForRepo(()=>Descendants<FileEncodingPicker>((FrameworkElement)w.Dock.ActiveContent).Any(x=>x.CodePage==1251),
            "file tab shares encoding choice for this file",cancel);
        await WaitForRepo(()=>Descendants<SourceLines>((FrameworkElement)w.Dock.ActiveContent).Any(v=>v.Colors.Count>0),
            "ordinary file tab highlights SQL",cancel);
        w.OpenFile(other);
        await WaitForRepo(()=>Descendants<FileEncodingPicker>((FrameworkElement)w.Dock.ActiveContent).Any(x=>x.CodePage==0),
            "other files retain automatic decoding",cancel);
    }
}

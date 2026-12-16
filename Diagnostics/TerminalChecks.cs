namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task TerminalChecks(MainWindow w,CancellationToken cancel)
    {
        var root=Directory.CreateDirectory(Path.Combine(App.DataDir,"Консоль проекта")).FullName;
        var window=Dialog(w,"Терминал",720,440);
        window.WindowStartupLocation=WindowStartupLocation.Manual;window.Left=-12000;
        using var term=new TerminalPane(root,true);
        window.Content=term;
        try
        {
            window.Show();
            for(int i=0;i<80&&!term.Running;i++)await Task.Delay(60,cancel);
            if(!term.Running)
            {
                var extra=term.Web==null?"":await term.Web.ExecuteScriptAsync("JSON.stringify([location.href.slice(0,40), typeof Terminal,typeof term,typeof FitAddon])");
                throw new Exception(string.Join(", ",Descendants<TextBlock>(term).Select(t=>t.Text))+" "+extra);
            }
            Check(term.Running,"interactive ConPTY started");
            var web=term.Web!;
            term.Send("Set-Content -LiteralPath 'console-check.txt' -Value (6*7); Write-Output (32*37)\r");
            var output=Path.Combine(root,"console-check.txt");
            await WaitForRepo(()=>File.Exists(output)&&File.ReadAllText(output).Trim()=="42","PowerShell receives commands in project directory",cancel);
            const string text="Array.from({length:term.buffer.active.length},(_,i)=>term.buffer.active.getLine(i)?.translateToString(true)).join(' ')";
            for(int i=0;i<80;i++)
            {
                if((await web.ExecuteScriptAsync(text)).Contains("1184"))break;
                await Task.Delay(50,cancel);
            }
            Check((await web.ExecuteScriptAsync(text)).Contains("1184"),"terminal renders shell output");
            await Capture(window,"terminal-check");
            term.Send("exit\r");
            await WaitForRepo(()=>!term.Running,"shell exits without a residual console",cancel);
        }
        finally{window.Close();}
    }
}

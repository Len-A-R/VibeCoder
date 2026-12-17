using System.Windows.Threading;

namespace VibeCoder;

internal static partial class SelfTest
{
    internal static async Task ComponentChecks(MainWindow w)
    {
        File.WriteAllText(Path.Combine(Out,"test-output.txt"),"");
        static Button Find(Window dialog,string label)=>Descendants<Button>(dialog).Single(x=>x.Content as string==label);
        static void Press(Window dialog,string label)=>Find(dialog,label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        static Task Layout(Window window)=>window.Dispatcher.InvokeAsync(()=>window.UpdateLayout(),DispatcherPriority.ApplicationIdle).Task;
        foreach(var kind in Enum.GetValues<ComponentKind>())
            Check(!string.IsNullOrEmpty(WindowsComponents.VersionOf(kind)),"found "+kind+" without downloading");

        int calls=0;
        bool present=false;
        var dialog=ComponentSetup.Create(w,ComponentKind.Browser,_=>present?"123":null,(_,_,_,_)=>{calls++;return Task.CompletedTask;});
        dialog.WindowStartupLocation=WindowStartupLocation.Manual;dialog.Left=-12000;dialog.Show();await Layout(dialog);
        await Capture(dialog,"webview-missing");
        Press(dialog,"Позже");
        Check(!dialog.IsVisible&&calls==0&&w.IsVisible,"skip with no installation or exit");
        dialog=ComponentSetup.Create(w,ComponentKind.Browser,_=>present?"123":null,async (_,_,cancel,start)=>{
            calls++;
            if(calls==1){await Task.Delay(Timeout.Infinite,cancel);return;}
            if(calls==2)throw new IOException("Недоступен сервер загрузки.");
            start();present=true;
        });
        dialog.WindowStartupLocation=WindowStartupLocation.Manual;dialog.Left=-12000;dialog.Show();await Layout(dialog);
        Press(dialog,"Скачать и установить");
        Press(dialog,"Отменить");await Task.Delay(100);await Layout(dialog);
        Check(calls==1&&dialog.IsVisible&&Find(dialog,"Скачать и установить").IsEnabled,"cancellation keeps retry available");
        Press(dialog,"Скачать и установить");await Layout(dialog);
        Check(calls==2&&dialog.IsVisible&&Descendants<TextBlock>(dialog).Any(t=>t.Text.Contains("Недоступен сервер")),
            "download failure stays in the app");
        Press(dialog,"Скачать и установить");
        Check(present&&!dialog.IsVisible&&calls==3,"successful verification dismisses the prompt");
        dialog=ComponentSetup.Create(w,null,WindowsComponents.VersionOf,(_,_,_,_)=>throw new InvalidOperationException());
        dialog.WindowStartupLocation=WindowStartupLocation.Manual;dialog.Left=-12000;dialog.Show();await Layout(dialog);
        await Capture(dialog,"components");
        Check(!Descendants<Button>(dialog).Any(b=>b.Content as string=="Скачать и установить"),"installed components offer no duplicate installation");
        dialog.Close();
        var invalid=Path.Combine(App.DataDir,"invalid.exe");File.WriteAllText(invalid,"Not a program");
        foreach(var kind in Enum.GetValues<ComponentKind>())
        {
            using var input=File.OpenRead(invalid);
            bool rejected=false;
            try{WindowsComponents.Verify(WindowsComponents.Source(kind),input);}
            catch(InvalidDataException){rejected=true;}
            Check(rejected,"reject invalid "+kind+" payload");
        }
        // Explicit QA only. Verify the same files as the install path, without executing any of them.
        if(Environment.GetCommandLineArgs().Contains("--verify-downloads"))
        {
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(3));
            foreach(var kind in Enum.GetValues<ComponentKind>())
            {
                var file=Path.Combine(App.DataDir,kind+(kind==ComponentKind.Git?".zip":".exe"));
                try
                {
                    var package=WindowsComponents.Source(kind);
                    await WindowsComponents.Download(package,file,new Progress<string>(),timeout.Token);
                    using var input=File.OpenRead(file);
                    await Task.Run(()=>WindowsComponents.Verify(package,input));
                    Check(true,"downloaded and verified "+kind+" without launching");
                }
                finally{File.Delete(file);}
            }
        }
    }
}

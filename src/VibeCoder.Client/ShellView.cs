using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;

namespace VibeCoder.Client;

public sealed partial class WorkspaceView
{
    // One local pseudo-terminal per tab. No terminal operations exist in the device protocol.
    sealed class ShellView : UserControl,IDisposable
    {
        readonly Process shell;
        readonly SelectableTextBlock output=new(){Foreground=Ink,FontFamily=FontFamily.Parse("Menlo, DejaVu Sans Mono, monospace"),
            FontSize=14,TextWrapping=TextWrapping.Wrap,LineHeight=20};
        readonly ScrollViewer log;
        readonly TextBox input=Field("Команда · Enter");
        readonly List<string> history=[];
        readonly StringBuilder pending=new();
        readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(70)};
        int cursor;
        bool closed;
        public ShellView(string project)
        {
            var info=new ProcessStartInfo("/usr/bin/script"){WorkingDirectory=project,UseShellExecute=false,
                RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};
            string[] args=OperatingSystem.IsMacOS()?["-q","/dev/null","/bin/bash","--noprofile","--norc","-i"]:
                ["-qefc","/bin/bash --noprofile --norc -i","/dev/null"];
            foreach(var arg in args)info.ArgumentList.Add(arg);
            info.Environment["TERM"]="dumb";info.Environment["NO_COLOR"]="1";
            info.Environment["HISTFILE"]="/dev/null";info.Environment["PS1"]=@"\w \$ ";
            log=Scroll(output);
            void Send()
            {
                var text=input.Text??"";
                if(text.Length>0)history.Add(text);
                cursor=history.Count;input.Text="";
                _=Write(text+"\n");
            }
            input.KeyDown+=(_,e)=>{
                if(e.Key==Key.Enter)Send();
                else if(e.Key is Key.Up or Key.Down)
                {
                    cursor=Math.Clamp(cursor+(e.Key==Key.Up?-1:1),0,history.Count);
                    input.Text=cursor==history.Count?"":history[cursor];input.CaretIndex=input.Text.Length;
                }
                else if(e.Key==Key.C&&e.KeyModifiers==KeyModifiers.Control&&input.SelectedText=="")_=Write("\x03");
                else return;
                e.Handled=true;
            };
            var title=Columns("*,Auto",Single(project,13,Accent,true),Click("Очистить",()=>output.Text=""));
            Content=Frame(Box(Rows("Auto,*,Auto",title,log,
                Columns("*,Auto,Auto",input,Click("Ctrl+C",()=>_=Write("\x03")),Click("↵",Send,true))),BackgroundColor,15));
            Margin=new Thickness(6);
            shell=Process.Start(info)??throw new IOException("Не удалось открыть терминал.");
            timer.Tick+=(_,_)=>Flush();timer.Start();
            _=Read(shell.StandardOutput);_=Read(shell.StandardError);
        }
        async Task Read(StreamReader reader)
        {
            var buffer=new char[4096];
            try
            {
                while(await reader.ReadAsync(buffer.AsMemory()).ConfigureAwait(false) is int n&&n>0)
                {
                    lock(pending)
                    {
                        pending.Append(buffer,0,n);
                        if(pending.Length>120_000)pending.Remove(0,pending.Length-100_000);
                    }
                }
            }
            catch(Exception e) when(e is IOException or ObjectDisposedException){}
        }
        async Task Write(string data)
        {
            if(closed)return;
            try{await shell.StandardInput.WriteAsync(data);await shell.StandardInput.FlushAsync();}
            catch(Exception e) when(e is IOException or ObjectDisposedException or InvalidOperationException)
            {input.IsEnabled=false;}
        }
        void Flush()
        {
            if(closed)return;
            string chunk;
            lock(pending){chunk=pending.ToString();pending.Clear();}
            if(chunk!="")
            {
                var clean=Regex.Replace(chunk,@"\x1b\[[0-?]*[ -/]*[@-~]","").Replace("\r","").Replace("\b","");
                var text=output.Text+clean;
                output.Text=text.Length>100_000?text[^90_000..]:text;
                log.ScrollToEnd();
            }
            if(shell.HasExited&&input.IsEnabled)
            {
                input.IsEnabled=false;
                output.Text+="\nПроцесс завершён · "+shell.ExitCode;
            }
        }
        internal async Task Check()
        {
            await Write("printf 'VC-%s\\n' OK; pwd\n");
            for(int i=0;i<60;i++)
            {
                await Task.Delay(100);
                if(output.Text?.Contains("VC-OK")==true)return;
            }
            throw new IOException("Терминал не ответил.");
        }
        public void Dispose()
        {
            closed=true;timer.Stop();
            try{if(!shell.HasExited)shell.Kill(true);}
            catch(Exception e) when(e is InvalidOperationException or System.ComponentModel.Win32Exception){}
            finally{shell.Dispose();}
        }
    }
}

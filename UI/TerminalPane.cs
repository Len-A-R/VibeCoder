using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using System.Text;
using System.Text.Json;
using System.Windows.Threading;

namespace VibeCoder;

internal sealed class TerminalPane : Grid,IDisposable
{
    readonly WebView2CompositionControl surface=new();
    readonly string folder;
    readonly string address="https://terminal-"+Guid.NewGuid().ToString("N")+".invalid/index.html";
    readonly TextBlock message=Text("Открываю PowerShell…",13,"Muted");
    readonly Border prompt;
    readonly Button restart;
    readonly bool dark;
    readonly StringBuilder pending=new();
    ProjectTerminal? shell;
    bool started,disposed,scheduled;
    internal bool Running=>shell?.Running==true;
    internal CoreWebView2? Web=>disposed?null:surface.CoreWebView2;
    internal event Action? Finished;
    internal TerminalPane(string folder,bool dark)
    {
        this.folder=folder;this.dark=dark;
        Background=Paint("Paper");
        surface.Margin=new Thickness(7,5,4,4);
        Children.Add(surface);
        var row=new StackPanel{HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        row.Children.Add(message);
        restart=Btn("Перезапустить",()=>StartProcess(80,24),"Tile");
        restart.Visibility=Visibility.Collapsed;restart.Margin=new Thickness(0,8,0,0);
        row.Children.Add(restart);
        prompt=PanelBox(row,"Rail",12);prompt.VerticalAlignment=VerticalAlignment.Center;prompt.HorizontalAlignment=HorizontalAlignment.Center;
        Children.Add(prompt);
        Loaded+=Start;
    }

    static string Asset(string name)=>Encoding.UTF8.GetString(ResultBrowser.ReadBundle(name));
    static string Page(bool dark)
    {
        string bg=dark?"#1e2226":"#ffffff",fg=dark?"#e1e6eb":"#20272f";
        return $$$"""
        <!doctype html><meta charset="utf-8">
        <meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'">
        <style>{{{Asset("xterm-5.5.0.css")}}}
        html,body,#terminal{margin:0;width:100%;height:100%;overflow:hidden;background:{{{bg}}}}</style>
        <div id="terminal"></div>
        <script>{{{Asset("xterm-5.5.0.js")}}}
        </script><script>{{{Asset("addon-fit-0.10.0.js")}}}
        </script><script>
        const term=new Terminal({fontFamily:'Cascadia Mono, Consolas, monospace',fontSize:14,scrollback:5000,
          cursorBlink:true,theme:{background:'{{{bg}}}',foreground:'{{{fg}}}',cursor:'{{{fg}}}',selectionBackground:'#6699cc80'}});
        const fit=new FitAddon.FitAddon();term.loadAddon(fit);term.open(document.getElementById('terminal'));
        const post=(type,text='')=>window.chrome.webview.postMessage({type,text,cols:term.cols,rows:term.rows});
        term.onData(data=>post('input',data));
        term.attachCustomKeyEventHandler(e=>{
          if(e.type==='keydown' && e.ctrlKey && e.key.toLowerCase()==='c' && term.hasSelection()){
            post('copy',term.getSelection());return false;
          }
          if(e.ctrlKey && e.key.toLowerCase()==='v'){
            if(e.type==='keydown')post('paste');return false;
          }
          return true;
        });
        window.chrome.webview.addEventListener('message',e=>{
            if(e.data.type==='write')term.write(e.data.text);
            if(e.data.type==='paste')term.paste(e.data.text);
            if(e.data.type==='reset'){term.reset();fit.fit();term.focus();post('size')}
        });
        new ResizeObserver(()=>{if(innerWidth>24&&innerHeight>24){fit.fit();post('size')}}).observe(document.body);
        fit.fit();term.focus();post('ready');
        </script>
        """;
    }
    async void Start(object sender,RoutedEventArgs e)
    {
        if(started||disposed)return;
        started=true;
        try
        {
            var env=await ResultBrowser.EnvironmentTask.Value;
            if(disposed)return;
            var options=env.CreateCoreWebView2ControllerOptions();
            options.IsInPrivateModeEnabled=true;
            options.ProfileName="VibeCoderTerminal";
            await surface.EnsureCoreWebView2Async(env,options);
            if(disposed)return;
            var web=Web!;
            web.Settings.AreHostObjectsAllowed=false;web.Settings.AreDevToolsEnabled=false;
            web.Settings.AreDefaultContextMenusEnabled=false;web.Settings.AreBrowserAcceleratorKeysEnabled=false;
            web.Settings.IsStatusBarEnabled=false;web.Settings.IsZoomControlEnabled=false;
            web.PermissionRequested+=(_,args)=>args.State=CoreWebView2PermissionState.Deny;
            web.NewWindowRequested+=(_,args)=>args.Handled=true;
            web.DownloadStarting+=(_,args)=>args.Cancel=true;
            web.LaunchingExternalUriScheme+=(_,args)=>args.Cancel=true;
            web.NavigationStarting+=(_,args)=>args.Cancel=args.Uri!=address;
            web.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All,CoreWebView2WebResourceRequestSourceKinds.All);
            web.WebResourceRequested+=(_,args)=>{
                args.Response=args.Request.Uri==address&&args.Request.Method=="GET"
                    ?env.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(Page(dark))),200,"OK","Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store")
                    :env.CreateWebResourceResponse(null,403,"Blocked","Content-Type: text/plain");
            };
            web.FrameNavigationStarting+=(_,args)=>args.Cancel=true;
            web.WebMessageReceived+=Message;
            web.Navigate(address);
        }
        catch(Exception ex){if(!disposed)Fail(ex.Message);}
    }
    void Message(object? sender,CoreWebView2WebMessageReceivedEventArgs e)
    {
        if(disposed||e.Source!=address||Web?.Source!=address)return;
        try
        {
            using var json=JsonDocument.Parse(e.WebMessageAsJson);
            var obj=json.RootElement;
            int cols=obj.GetProperty("cols").GetInt32(),rows=obj.GetProperty("rows").GetInt32();
            var text=obj.GetProperty("text").GetString()??"";
            switch(obj.GetProperty("type").GetString())
            {
                case "ready":StartProcess(cols,rows);break;
                case "size":shell?.Resize(cols,rows);break;
                case "input":shell?.Send(text);break;
                case "copy":if(text!="")Clipboard.SetText(text);break;
                case "paste":
                    if(!Clipboard.ContainsText())break;
                    var value=Clipboard.GetText();
                    if(value.IndexOfAny(['\r','\n'])>=0&&MessageBox.Show(Window.GetWindow(this),
                        "Вставить несколько строк в терминал? Команды могут выполниться сразу.","Терминал",
                        MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)break;
                    Post("paste",value);break;
            }
        }
        catch(Exception ex){Fail(ex.Message);}
    }
    void Post(string type,string text)=>Web?.PostWebMessageAsJson(JsonSerializer.Serialize(new{type,text}));
    void Fail(string error){message.Text=error.Short(165);prompt.Visibility=Visibility.Visible;}
    void StartProcess(int cols,int rows)
    {
        if(disposed||Running)return;
        try
        {
            var process=shell=new ProjectTerminal(folder,cols,rows);
            prompt.Visibility=Visibility.Collapsed;
            process.Output+=value=>{
                lock(pending)
                {
                    if(disposed||shell!=process)return;
                    pending.Append(value);
                    if(scheduled)return;
                    scheduled=true;
                }
                Dispatcher.InvokeAsync(Flush,DispatcherPriority.Background);
            };
            process.Exited+=()=>Dispatcher.InvokeAsync(()=>{
                if(disposed||process!=shell)return;
                Fail("PowerShell завершил работу");restart.Visibility=Visibility.Visible;Finished?.Invoke();
            });
            process.Pump();
            Post("reset","");
            surface.Focus();
        }
        catch(Exception ex){Fail(ex.Message);}
    }
    void Flush()
    {
        string data;
        lock(pending){scheduled=false;data=pending.ToString();pending.Clear();}
        if(!disposed&&data!="")Post("write",data);
    }
    internal void Send(string value)=>shell?.Send(value);
    internal void FocusTerminal()=>surface.Focus();
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;shell?.Dispose();surface.Dispose();
    }
}

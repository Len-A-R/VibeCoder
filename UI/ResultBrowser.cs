using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Reflection;
using System.Text.RegularExpressions;

namespace VibeCoder;

// A per-view synthetic origin. The document may only request the assets explicitly served here.
internal sealed partial class ResultBrowser : Grid,IDisposable
{
    static Task<CoreWebView2Environment>? environment;
    internal static Task<CoreWebView2Environment> EnvironmentTask
    {
        get
        {
            if(environment is {IsFaulted:false,IsCanceled:false})return environment;
            if(WindowsComponents.VersionOf(ComponentKind.Browser)==null)
                throw new InvalidOperationException("Установите WebView2 в разделе «Настройки → Компоненты».");
            return environment=CoreWebView2Environment.CreateAsync(App.BrowserRuntime,Path.Combine(App.DataDir,"WebView2"));
        }
    }
    static readonly Lazy<byte[]> Mermaid=new(()=>ReadBundle("mermaid-12.4.1.js"));
    static readonly Lazy<byte[]> Charts=new(()=>ReadBundle("chart-4.6.3.js"));
    static readonly Lazy<string> Icons=new(()=>Encoding.UTF8.GetString(ReadBundle("lucide-1.92.0.js")));
    readonly string origin="https://vc-"+Guid.NewGuid().ToString("N")+".invalid/";
    readonly WebView2CompositionControl browser=new();
    readonly TextBlock status=Text("Загрузка…",13,"Muted");
    readonly ResultFile file;
    readonly string source;
    readonly bool dark;
    readonly TaskCompletionSource<bool> ready=new(TaskCreationOptions.RunContinuationsAsynchronously);
    bool disposed,started;
    internal Task<bool> LoadedPage=>ready.Task;
    internal CoreWebView2? Core=>disposed?null:browser.CoreWebView2;
    internal CoreWebView2Frame? PreviewFrame { get; private set; }

    public ResultBrowser(ResultFile file,string source,bool dark)
    {
        this.file=file;this.source=source;this.dark=dark;
        ClipToBounds=true;Background=Paint("Paper");
        status.HorizontalAlignment=HorizontalAlignment.Center;status.Margin=new Thickness(10);
        Children.Add(browser);Children.Add(status);Loaded+=Start;
    }

    internal static byte[] ReadBundle(string name)
    {
        using var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("VibeCoder.Vendor."+name)
            ??throw new IOException("Отсутствует модуль "+name);
        using var bytes=new MemoryStream();s.CopyTo(bytes);return bytes.ToArray();
    }
    void Fail(string message)
    {
        if(disposed)return;
        status.Text=message;status.Visibility=Visibility.Visible;browser.Visibility=Visibility.Hidden;
        ready.TrySetResult(false);
    }

    async void Start(object s,RoutedEventArgs args)
    {
        if(started||disposed)return;
        started=true;
        try
        {
            var env=await EnvironmentTask;
            if(disposed)return;
            var options=env.CreateCoreWebView2ControllerOptions();
            options.IsInPrivateModeEnabled=true;
            await browser.EnsureCoreWebView2Async(env,options);
            if(disposed)return;
            var web=browser.CoreWebView2;
            var cfg=web.Settings;
            cfg.AreHostObjectsAllowed=false;cfg.IsWebMessageEnabled=false;
            cfg.AreDefaultScriptDialogsEnabled=false;cfg.AreDevToolsEnabled=false;
            cfg.AreDefaultContextMenusEnabled=false;cfg.IsStatusBarEnabled=false;
            cfg.AreBrowserAcceleratorKeysEnabled=false;cfg.IsPasswordAutosaveEnabled=false;
            cfg.IsGeneralAutofillEnabled=false;cfg.IsZoomControlEnabled=true;
            cfg.HiddenPdfToolbarItems=CoreWebView2PdfToolbarItems.Save|CoreWebView2PdfToolbarItems.SaveAs|CoreWebView2PdfToolbarItems.Print;
            var url=origin+(file.Format=="pdf"?"document.pdf":"index.html");
            web.NavigationStarting+=(_,e)=>e.Cancel=e.Uri.Split('#')[0]!=url;
            web.FrameCreated+=(_,e)=>PreviewFrame=e.Frame;
            web.FrameNavigationStarting+=(_,e)=>{
                if(e.Uri is not ("about:srcdoc" or "about:blank")&&
                    !(file.Format=="pdf"&&e.Uri.StartsWith("chrome-extension:",StringComparison.Ordinal)))e.Cancel=true;
            };
            web.NewWindowRequested+=(_,e)=>e.Handled=true;
            web.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
            web.DownloadStarting+=(_,e)=>e.Cancel=true;
            web.LaunchingExternalUriScheme+=(_,e)=>e.Cancel=true;
            web.ProcessFailed+=(_,_)=>Fail("Просмотр прерван. Откройте результат заново.");
            web.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All,CoreWebView2WebResourceRequestSourceKinds.All);
            web.WebResourceRequested+=Resource;
            web.NavigationCompleted+=(_,e)=>{
                if(disposed)return;
                if(e.IsSuccess){status.Visibility=Visibility.Collapsed;ready.TrySetResult(true);}
                else Fail("Не удалось открыть результат. "+e.WebErrorStatus);
            };
            web.Navigate(url);
        }
        catch(Exception ex){Fail("Просмотр недоступен. "+ex.Message.Short());}
    }
    // Only numeric selection indices cross between views. No message bridge or page HTML.
    internal async Task<int[]?> SelectedVariants()
    {
        if(disposed||file.Format!="html"||PreviewFrame is not {} frame||!ResultVariants.HasVariants(source))return null;
        try
        {
            var json=await frame.ExecuteScriptAsync("""
                Array.from(document.querySelectorAll('.viz-carousel[data-vc-index]')).slice(0,64)
                  .map(el=>Number(el.dataset.vcIndex))
                """);
            return JsonSerializer.Deserialize<int[]>(json);
        }
        catch(Exception e) when(e is InvalidOperationException or JsonException or System.Runtime.InteropServices.COMException){return null;}
    }
    internal async Task SelectVariants(int[] indices)
    {
        if(disposed||file.Format!="html"||PreviewFrame is not {} frame||!ResultVariants.HasVariants(source))return;
        try
        {
            await frame.ExecuteScriptAsync($$"""
                (()=>{
                    const indices={{JsonSerializer.Serialize(indices)}};
                    document.querySelectorAll('.viz-carousel[data-vc-index]').forEach((group,i)=>{
                        const bar=group.querySelector(':scope > [data-vc-variants]');
                        bar?.shadowRoot?.querySelectorAll('.choices button')[indices[i]]?.click();
                    });
                })()
                """);
        }
        catch(Exception e) when(e is InvalidOperationException or System.Runtime.InteropServices.COMException){/* View closed. */}
    }

    public void Zoom(double factor)
    {
        if(Core!=null)browser.ZoomFactor=Math.Clamp(factor,0.25,4);
    }

    void Resource(object? sender,CoreWebView2WebResourceRequestedEventArgs e)
    {
        if(Core is not {} web)return;
        var env=web.Environment;
        CoreWebView2WebResourceResponse Reply(Stream stream,string mime,string extra="",int code=200)=>
            env.CreateWebResourceResponse(stream,code,code==206?"Partial Content":"OK",
                "Content-Type: "+mime+"\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\n"+extra);
        try
        {
            var uri=e.Request.Uri;
            if(uri.StartsWith(origin,StringComparison.Ordinal)&&e.Request.Method=="GET")
            {
                var path=Uri.UnescapeDataString(new Uri(uri).AbsolutePath.TrimStart('/'));
                if(path=="index.html"&&file.Format!="pdf")
                {
                    var html=Encoding.UTF8.GetBytes(BuildPage(file,source,dark));
                    var csp="default-src 'none'; script-src 'unsafe-inline' "+origin+"; style-src 'unsafe-inline' "+origin+
                        "; img-src "+origin+" data: blob:; media-src "+origin+" blob: data:; font-src data:; "+
                        "connect-src 'none'; object-src 'none'; base-uri 'none'; form-action 'none'; frame-src about:; worker-src 'none'";
                    e.Response=Reply(new MemoryStream(html),"text/html; charset=utf-8","Content-Security-Policy: "+csp+"\r\n");return;
                }
                if(path=="plot.js"&&file.Format is "mermaid" or "chart")
                {
                    var js=file.Format=="mermaid"?Mermaid.Value:Charts.Value;
                    e.Response=Reply(new MemoryStream(js,false),"text/javascript; charset=utf-8");return;
                }
                if(path=="document.pdf"&&file.Format=="pdf"||path=="media"&&(file.Media||file.Picture))
                {
                    var stream=new FileStream(file.Location,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                    var length=stream.Length;
                    var headers="Accept-Ranges: bytes\r\nContent-Disposition: inline\r\n";
                    var range=e.Request.Headers.Contains("Range")?e.Request.Headers.GetHeader("Range"):"";
                    if(range.StartsWith("bytes=")&&long.TryParse(range[6..].Split('-')[0],out var offset)&&offset>=0&&offset<length)
                    {
                        stream.Position=offset;
                        e.Response=Reply(stream,file.Mime,headers+$"Content-Range: bytes {offset}-{length-1}/{length}\r\nContent-Length: {length-offset}\r\n",206);
                    }
                    else e.Response=Reply(stream,file.Mime,headers+$"Content-Length: {length}\r\n");
                    return;
                }
                if(file.Format=="html"&&file.Location!=""&&path.Length>0&&!path.Contains(':')&&!path.Contains('\\'))
                {
                    var folder=Path.GetDirectoryName(file.Location)!;
                    var local=Results.Local(path,folder);
                    if(local!=null&&Results.InDirectory(local.Location,folder)&&(local.Picture||local.Format is "css" or "javascript" or "svg"))
                    {
                        e.Response=Reply(File.OpenRead(local.Location),local.Mime,"Access-Control-Allow-Origin: *\r\n");return;
                    }
                }
            }
        }
        catch(Exception ex) when(ex is IOException or ArgumentException or UnauthorizedAccessException or InvalidOperationException or RegexMatchTimeoutException)
        { Fail(ex.Message); }
        e.Response=env.CreateWebResourceResponse(null,403,"Blocked","Content-Type: text/plain\r\n");
    }

    internal static string BuildPage(ResultFile file,string source,bool dark)
    {
        string theme=dark?"dark":"light";
        var shell="<meta charset='utf-8'><style>html,body{height:100%;margin:0;overflow:hidden;font:14px 'Segoe UI';color-scheme:"+theme+
            "}iframe{width:100%;height:100%;border:0;display:block}main{box-sizing:border-box;height:100%;overflow:auto;display:grid;place-items:center;padding:12px}"+
            "img,video,svg{max-height:100%;max-width:100%;object-fit:contain}pre{white-space:pre-wrap;overflow-wrap:anywhere}</style>";
        if(file.Picture)return shell+"<main><img alt='Изображение' src='/media'></main>";
        if(file.Media)
        {
            var tag=file.Format is "mp3" or "wav" or "ogg"?"audio":"video";
            return shell+"<main><"+tag+" controls preload='metadata' src='/media'></"+tag+"></main>";
        }
        if(file.Format is "mermaid" or "chart")
        {
            var code=file.Format=="mermaid"
                ?"mermaid.initialize({startOnLoad:false,securityLevel:'strict',theme:'"+(dark?"dark":"default")+"'});"+
                  "const result=await mermaid.render('diagram',data);node.innerHTML=result.svg;result.bindFunctions?.(node);"
                :"const options=JSON.parse(data);options.options={...options.options,responsive:true,maintainAspectRatio:false};"+
                 "Chart.defaults.color='"+(dark?"#cbd5dc":"#334155")+"';new Chart(node.appendChild(document.createElement('canvas')),options);";
            return shell+"<main id='plot'></main><script src='/plot.js'></script><script>(async()=>{const node=document.getElementById('plot');try{const data="+
                JsonSerializer.Serialize(source)+";"+code+"}catch(e){let error=document.createElement('pre');error.textContent=e.message;node.replaceChildren(error)}})()</script>";
        }
        var body=file.Format switch
        {
            "svg"=>"<style>body{display:grid;place-items:center;height:98vh}svg{max-width:100%;max-height:97vh}</style>"+source,
            "javascript"=>"<div id='app'></div><script>window.onerror=m=>document.body.innerText=m;const script=document.createElement('script');script.textContent="+JsonSerializer.Serialize(source)+";document.body.appendChild(script);</script>",
            "css"=>"<style>"+source+"</style><main><h1>VibeCoder</h1><p>Образец текста</p><button>Кнопка</button> <input placeholder='Ввод'></main>",
            "html" when file.Location!=""=>EmbedAssets(source,file.Location),
            _=>source
        };
        if(file.Format=="html"&&source.Contains("data-lucide",StringComparison.OrdinalIgnoreCase))
            body="<script>"+Icons.Value+"\n</script>"+body+"<script>lucide.createIcons({attrs:{width:16,height:16}})</script>";
        if(file.Format=="html")body=ResultVariants.Preview(body,dark);
        var bridge=file.Format=="mcp"?McpBridge(file,theme):"";
        return shell+bridge+"<iframe id='view' title='Результат' sandbox='allow-scripts' referrerpolicy='no-referrer' srcdoc=\""+
            WebUtility.HtmlEncode(body)+"\"></iframe>";
    }

    [GeneratedRegex("""(?is)<(?<tag>link|script|img)\b(?<left>[^<>]*?)\b(?:href|src)\s*=\s*['"](?<path>[^'"<>]+)['"](?<right>[^<>]*)>""",RegexOptions.CultureInvariant,150)]
    private static partial Regex AssetTags();

    static string EmbedAssets(string html,string location)
    {
        // srcdoc runs with an opaque origin. Embed only explicit references next to the file.
        var directory=Path.GetDirectoryName(location)!;
        long remaining=12_000_000;
        return AssetTags().Replace(html,m=>{
            var tag=m.Groups["tag"].Value.ToLowerInvariant();
            var name=m.Groups["path"].Value.Split('?','#')[0];
            if(name.Length==0||Path.IsPathRooted(name)||name.Contains(':'))return m.Value;
            var asset=Results.Local(name,directory);
            if(asset==null||!Results.InDirectory(asset.Location,directory))return m.Value;
            var length=new FileInfo(asset.Location).Length;
            if(length>remaining)return m.Value;
            remaining-=length;
            var attrs=m.Groups["left"].Value+" "+m.Groups["right"].Value;
            if(tag=="link"&&asset.Format=="css")return "<style>"+asset.ReadSource()+"</style>";
            if(tag=="script"&&asset.Format=="javascript")return "<script "+attrs+">"+asset.ReadSource();
            if(tag=="img"&&(asset.Picture||asset.Format=="svg"))
                return "<img src=\"data:"+asset.Mime+";base64,"+Convert.ToBase64String(File.ReadAllBytes(asset.Location))+"\" "+attrs+">";
            return m.Value;
        });
    }

    // Only the result and original arguments of this tool call are available to the isolated UI.
    static string McpBridge(ResultFile file,string theme)
    {
        return """
            <script>
            window.addEventListener('message',e=>{
              const view=document.getElementById('view');
              const msg=e.data;
              if(!view||e.source!==view.contentWindow||msg?.jsonrpc!=='2.0')return;
              const send=obj=>e.source.postMessage({jsonrpc:'2.0',...obj},'*');
              if(msg.method==='ui/initialize'){
                send({id:msg.id,result:{protocolVersion:msg.params?.protocolVersion??'2026-01-26',hostCapabilities:{},
                  hostInfo:{name:'VibeCoder',version:'0.3.0'},hostContext:{theme:'THEME',displayMode:'inline',locale:'ru-RU'}}});
              }else if(msg.method==='ui/notifications/initialized'){
                send({method:'ui/notifications/tool-input',params:{arguments:JSON.parse(INPUT)}});
                send({method:'ui/notifications/tool-result',params:JSON.parse(OUTPUT)});
              }else if(msg.id!=null)send({id:msg.id,error:{code:-32601,message:'Read-only preview'}});
            });
            </script>
            """.Replace("THEME",theme).Replace("INPUT",JsonSerializer.Serialize(file.ToolInput??"{}"))
                .Replace("OUTPUT",JsonSerializer.Serialize(file.ToolOutput??"{}"));
    }
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;ready.TrySetResult(false);
        browser.Dispose();
    }
}

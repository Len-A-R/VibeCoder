using System.Text;
using System.Windows.Threading;
using System.Text.Json.Nodes;
using System.Windows.Media.Imaging;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task ResultChecks(MainWindow w)
    {
        static async Task Layout()
        {
            await Task.Delay(150);
            await Application.Current.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        }
        static async Task<ResultBrowser> Wait(ResultPane pane)
        {
            await Layout();
            var view=pane.Browser??throw new InvalidOperationException("No result browser");
            if(!await view.LoadedPage.WaitAsync(TimeSpan.FromSeconds(15)))
                throw new InvalidOperationException("Preview failed: "+string.Join(" ",view.Children.OfType<TextBlock>().Select(x=>x.Text)));
            await Task.Delay(250);
            return view;
        }
        static async Task<bool> WaitScript(ResultBrowser view,string script,bool frame=false)
        {
            for(int i=0;i<30;i++)
            {
                var value=frame?view.PreviewFrame==null?"null":await view.PreviewFrame.ExecuteScriptAsync(script):
                    await view.Core!.ExecuteScriptAsync(script);
                if(value=="true")return true;
                await Task.Delay(100);
            }
            return false;
        }
        w.Pref.Dark=false;w.ApplyTheme();
        var folder=Path.Combine(App.DataDir,"examples");Directory.CreateDirectory(folder);
        if(Environment.GetCommandLineArgs().Contains("--variants-only"))
        {
            var fixture=Environment.GetEnvironmentVariable("VIBECODER_TEST_VARIANTS");
            var source=string.IsNullOrEmpty(fixture)?"""
                <div class="viz-carousel">
                    <section data-variant="Раскрывающаяся строка"><button id="state" onclick="this.textContent='Готово'">Изменить</button></section>
                    <section data-variant="Отдельная вкладка" hidden><div>Содержимое</div></section>
                </div>
                <div class="viz-carousel">
                    <section data-variant="Первый">Раз</section>
                    <section data-variant="Второй" hidden>Два</section>
                    <section data-variant="Третий" hidden>Три</section>
                </div>
                """:File.ReadAllText(fixture);
            var filePath=Path.Combine(folder,"variants.html");
            File.WriteAllText(filePath,source);
            var chat=new PageState{Agent="Codex",Direct=true,Kind=Kind.Chat,Title="Варианты интерфейса",Folder=folder};
            chat.Add("Codex","Два варианта макета.\n\nvisualize{\"path\":\"variants.html\"}");
            w.Add(chat);w.Arrange([chat],false);await Layout();
            var card=Descendants<ResultPane>(w).Single(x=>x.IsVisible);
            card.Edit(false);var view=await Wait(card);
            async Task Shot(string name)
            {
                await Layout();
                using var output=File.Create(Path.Combine(Out,name+".png"));
                await view.Core!.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png,output);
            }
            const string bar="document.querySelector('[data-vc-variants]').shadowRoot";
            const string active="document.querySelector('.viz-carousel > [data-variant]:not([hidden])').dataset.variant";
            Check(!Descendants<TextBlock>(card).Any(t=>t.Text.StartsWith("Не удалось отобразить результат")),"no inline zoom exception");
            Check(await WaitScript(view,active+"==='Раскрывающаяся строка' && "+bar+".querySelector('output').textContent==='1 / 2'",true),"named variant picker in inline preview");
            await Shot("variants-first");
            bool demo=string.IsNullOrEmpty(fixture);
            var change=demo?"document.querySelector('#state').click()":"document.querySelector('.stock-head').click()";
            var retained=demo?"document.querySelector('#state').textContent==='Готово'":"document.querySelector('.stock-head').getAttribute('aria-expanded')==='false'";
            await view.PreviewFrame!.ExecuteScriptAsync(change+";"+bar+".querySelectorAll('button.arrow')[1].click()");
            Check(await WaitScript(view,active+"==='Отдельная вкладка'",true),"next reveals initially hidden sibling");
            await Shot("variants-second");
            if(!demo)
                Check(await WaitScript(view,"document.querySelector('.tabs button').click();!document.getElementById('goz-order-view').hidden && document.getElementById('goz-extra-view').hidden",true),"second design retains interactive inner tabs");
            else
                Check(await WaitScript(view,"document.querySelectorAll('.viz-carousel')[1].dataset.vcIndex==='0'",true),"independent carousel selection");
            await view.PreviewFrame.ExecuteScriptAsync(bar+".querySelector('.arrow').click()");
            Check(await WaitScript(view,active+"==='Раскрывающаяся строка' && "+retained,true),"previous restores first design with its own UI state");
            await view.PreviewFrame.ExecuteScriptAsync(bar+".querySelectorAll('.choices button')[1].click()");
            Check(await WaitScript(view,active+"==='Отдельная вкладка'",true),"select variant by name");
            Check(await WaitScript(view,"document.querySelector('iframe').sandbox.value==='allow-scripts'")&&!view.Core!.Settings.IsWebMessageEnabled,"sandbox intact");
            card.Width=404;await Layout();
            Check(await WaitScript(view,"getComputedStyle("+bar+".querySelector('select')).display!=='none' && "+bar+".querySelector('select').selectedIndex===1",true),"compact picker follows selection in a narrow chat");
            await view.PreviewFrame.ExecuteScriptAsync("(()=>{const s="+bar+".querySelector('select');s.selectedIndex=0;s.dispatchEvent(new Event('change'));})()");
            Check(await WaitScript(view,active+"==='Раскрывающаяся строка'",true),"narrow picker changes visible design");
            await view.PreviewFrame.ExecuteScriptAsync(bar+".querySelector('.arrow').dispatchEvent(new KeyboardEvent('keydown',{key:'ArrowRight',bubbles:true}))");
            Check(await WaitScript(view,active+"==='Отдельная вкладка'",true),"keyboard navigation selects next design");
            await card.OpenInTab();await Layout();
            var separate=Descendants<ResultPane>(w).First(x=>x.IsVisible&&x!=card);
            var opened=await Wait(separate);
            Check(await WaitScript(opened,active+"==='Отдельная вкладка'",true),"open tab at selected variant");
            var copy=Path.Combine(folder,"saved-variants.html");separate.SaveTo(copy);
            Check(File.ReadAllText(copy)==source,"viewer controls never enter saved source");
            return;
        }
        var html="""
            <!doctype html><html lang="ru"><meta charset="utf-8">
            <style>body{background:#f7f8fb;color:#213342;font:16px Segoe UI;padding:22px}
            button{background:#246e65;color:white;padding:10px 22px;border:none;border-radius:8px;font-size:15px}
            h2{margin-bottom:5px}output{display:block;font-size:42px;font-weight:600;margin:12px 0}</style>
            <h2>План на день</h2>Завершено задач
            <output id="count">2</output><button onclick="count.value=+count.value+1">Завершить задачу</button>
            </html>
            """;
        var sample=Path.Combine(folder,"test.html");File.WriteAllText(sample,html);
        var image=Path.Combine(folder,"рисунок.png");File.Copy(Path.Combine(Out,"start.png"),image,true);
        var syntax="Пример\n\n~~~html\n"+html+"\n~~~\n\n![Пример](рисунок.png)";
        var parsed=Results.Extract(syntax,folder);
        Check(parsed.Files.Count==2&&parsed.Text=="Пример","Markdown HTML and image");
        Check(Results.Extract("visualize{\"path\":\"test.html\"}",folder).Files.Single().Location==sample,"Codex visualization path");
        Check(Results.Local(@"..\unrelated.png",folder)==null&&Results.Local("https://example.com/image.jpg",folder)==null,"reject out-of-scope paths");
        var origin=new PageState{Agent="Codex",Direct=true,Kind=Kind.Chat,Title="Интерактивный пример",Folder=folder};
        Results.Block(origin,new JsonObject {["type"]="imageGeneration",["savedPath"]=image});
        Check(origin.History.Single().File?.Format=="png","Codex image event");
        origin.History.Clear();
        var pixels=Convert.ToBase64String(File.ReadAllBytes(image));
        foreach(var agent in MainWindow.Agents)
        {
            var request=new PageState{Agent=agent};
            request.History.Add(new Entry("Вы","Пример",DateTime.Now,File:parsed.Files[1]));
            var t=new Turn(request,w.Pref,"Пример",CancellationToken.None,_=>false,_=>{}){Image=parsed.Files[1]};
            using var api=Api.Build(t,"dummy");
            Check(t.Content().Length==2&&(await api.Content!.ReadAsStringAsync()).Contains("image"),agent+" local + API image handoff");
        }
        Results.Block(origin,new JsonObject {["type"]="image",["source"]=new JsonObject{["media_type"]="image/png",["data"]=pixels}});
        Check(File.Exists(origin.History.Single().File?.Location),"Claude base64 image");
        origin.History.Clear();
        Results.Block(origin,new JsonObject {["type"]="image",["mimeType"]="image/png",["data"]=pixels});
        Check(File.Exists(origin.History.Single().File?.Location),"Kimi ACP image");
        origin.History.Clear();
        origin.Add("Codex",syntax);
        w.Add(origin);w.Arrange([origin],false);
        await Layout();
        var cards=Descendants<ResultPane>(w).Where(x=>x.IsVisible).ToArray();
        var photo=Descendants<ChatThumbnail>(w).Single(x=>x.IsVisible);
        Check(cards.Length==1&&photo.Picture.File.Location==image,"inline HTML plus compact photo thumbnail");
        cards[0].Edit(false);
        var inline=await Wait(cards[0]);
        Check(await WaitScript(inline,"document.querySelector('button')?.click();document.querySelector('output')?.value==='3'",true),"HTML button works inside chat");
        Check(photo.Decoded,"image thumbnail decoded inline");
        Check(!inline.Core!.Settings.IsWebMessageEnabled&&!inline.Core.Settings.AreHostObjectsAllowed&&
            await WaitScript(inline,"document.querySelector('iframe').sandbox.value==='allow-scripts'"),"isolated HTML, no native bridge");
        var tab=w.ResultTab(parsed.Files[0],origin);
        w.Arrange([origin,tab],true);
        await Layout();
        var tabView=Descendants<ResultPane>(w).First(x=>x.DataContext==tab&&x.IsVisible);
        var browser=await Wait(tabView);
        Check(await WaitScript(browser,"document.querySelector('output')?.value==='2'",true),"preview reopened in tab");
        await Capture(w,"result");
        tabView.Edit(true);
        var editor=Descendants<TextBox>(tabView).First(x=>x.IsVisible);
        editor.Text=html.Replace(">2</output>",">9</output>");
        tabView.Edit(false);
        browser=await Wait(tabView);
        Check(await WaitScript(browser,"document.querySelector('output')?.value==='9'",true),"source changes reflected in tab");
        var export=Path.Combine(folder,"export.html");tabView.SaveTo(export);
        Check(File.ReadAllText(export)==tab.Body&&File.ReadAllText(sample)==html,"save edited copy without overwriting original");
        w.Flush();
        Check(w.Db.Load().Single(x=>x.Id==tab.Id).Result?.Format=="html","persist result");
        async Task<ResultBrowser> Show(ResultFile file)
        {
            var next=w.ResultTab(file,origin);
            w.Arrange([next],false);await Layout();
            return await Wait(Descendants<ResultPane>(w).First(x=>x.IsVisible));
        }
        var cssFile=Path.Combine(folder,"sample.css");
        File.WriteAllText(cssFile,"p{color:rgb(24, 55, 199)}");
        File.WriteAllText(sample,"<link rel='stylesheet' href='sample.css'><p>OK</p>");
        var linked=await Show(new("Страница","html",sample));
        Check(await WaitScript(linked,"getComputedStyle(document.querySelector('p')).color==='rgb(24, 55, 199)'",true),"local CSS asset loaded");
        var split=Results.Extract("~~~html\n<p>Hi</p>\n~~~\n~~~js\ndocument.querySelector('p').textContent='Ready';\n~~~\n~~~css\np { color: red }\n~~~",folder);
        var combined=await Show(split.Files[0]);
        Check(await WaitScript(combined,"document.querySelector('p').textContent==='Ready' && getComputedStyle(document.querySelector('p')).color==='rgb(255, 0, 0)'",true),"HTML CSS JS fences combined");
        var vector=await Show(new("SVG","svg",Source:"<svg viewBox='0 0 24 24'><circle r='6' cx='12' cy='12'/></svg>"));
        Check(await WaitScript(vector,"document.querySelector('svg circle').r.baseVal.value===6",true),"SVG rendering");
        if(Environment.GetEnvironmentVariable("VIBECODER_TEST_MOCKUP") is {} path&&File.Exists(path))
        {
            var original=await Show(new("VibeCoder","html",path));
            Check(await WaitScript(original,"document.querySelector('#aw-layout-picker').value='pair'; document.querySelector('#aw-layout-picker').dispatchEvent(new Event('change',{bubbles:true}));document.querySelectorAll('.aw-compose').length===2",true),"existing interactive VibeCoder mockup");
            await Capture(w,"mockup");
        }
        var chart=await Show(new("Статистика","chart",Source:"""{"type":"bar","data":{"labels":["A","B"],"datasets":[{"label":"Задачи","data":[1,3]}]}}"""));
        Check(await WaitScript(chart,"Chart.getChart(document.querySelector('canvas'))?.data.datasets[0].data[1]===3"),"offline Chart.js");
        var mermaid=await Show(new("Блок-схема","mermaid",Source:"flowchart LR\n A[Задача] --> B[Проверка]"));
        if(!await WaitScript(mermaid,"!!document.querySelector('svg .node')"))
            throw new InvalidOperationException("Mermaid: "+await mermaid.Core!.ExecuteScriptAsync("document.body.innerText.slice(0,300)"));
        Check(true,"offline Mermaid SVG");
        var tree=AnswerMap.Project("Карта",[],[]);
        var test=tree.Apply(tree.Initial(),new("create",Style:new("Вариант \"А\"","Тест.",2,1,"Анализ")));
        test=tree.Apply(test,new("create",Style:new("Вариант Б",Region:"Анализ")));
        test=tree.Apply(test,new("link",1,2,"проверяет"));
        var diagram=Encoding.UTF8.GetString(AnswerMapScene.Export(tree,test,"mmd"));
        var exported=await Show(new("Карта проекта","mermaid",Source:diagram));
        Check(await WaitScript(exported,"document.querySelectorAll('svg .node').length>=4 && document.querySelectorAll('svg .cluster').length>0"),
            "Mermaid export renders in VibeCoder with nodes, comment, links and area");
        var mcp=await Show(new("MCP","mcp",Source:"""
           <script>window.onmessage=e=>{if(e.data.id===1)parent.postMessage({jsonrpc:'2.0',method:'ui/notifications/initialized'},'*');
           if(e.data.method==='ui/notifications/tool-result')document.body.innerText=e.data.params.content[0].text};
           parent.postMessage({jsonrpc:'2.0',id:1,method:'ui/initialize'},'*');</script><body></body>
           """,ToolOutput:"""{"content":[{"type":"text","text":"ok"}]}"""));
        Check(await WaitScript(mcp,"document.body.innerText==='ok'",true),"read-only MCP handshake");
        var pdf=Path.Combine(folder,"sample.pdf");
        var data=new StringBuilder("%PDF-1.4\n");
        var offsets=new List<int>();
        foreach(var body in new[]{"<< /Type /Catalog /Pages 2 0 R >>","<< /Type /Pages /Kids [3 0 R] /Count 1 >>","<< /Type /Page /Parent 2 0 R /MediaBox [0 0 300 300] >>"})
        {
            offsets.Add(data.Length);data.Append($"{offsets.Count} 0 obj\n{body}\nendobj\n");
        }
        var offset=data.Length;
        data.Append("xref\n0 4\n0000000000 65535 f \n");
        foreach(var n in offsets)data.Append($"{n:0000000000} 00000 n \n");
        File.WriteAllText(pdf,data+$"trailer << /Size 4 /Root 1 0 R >>\nstartxref\n{offset}\n%%EOF\n",Encoding.ASCII);
        var document=await Show(new("PDF","pdf",pdf));
        Check(document.Core!.Source.EndsWith("document.pdf"),"local PDF navigation");
        await Task.Delay(500);
        await Capture(w,"pdf-view");
        var audio=Path.Combine(folder,"sample.wav");
        using(var writer=new BinaryWriter(File.Create(audio)))
        {
            writer.Write("RIFF"u8);writer.Write(8036);writer.Write("WAVEfmt "u8);writer.Write(16);writer.Write((short)1);
            writer.Write((short)1);writer.Write(8000);writer.Write(8000);writer.Write((short)1);writer.Write((short)8);
            writer.Write("data"u8);writer.Write(8000);writer.Write(new byte[8000]);
        }
        var player=await Show(new("Аудио","wav",audio));
        Check(await WaitScript(player,"document.querySelector('audio')?.duration===1"),"embedded media stream");
        if(Environment.GetEnvironmentVariable("VIBECODER_TEST_VIDEO") is {} video&&File.Exists(video))
        {
            var media=await Show(new("Sample","webm",video));
            Check(await WaitScript(media,"document.querySelector('video')?.videoWidth>0"),"WebM video decoded");
        }
        w.Arrange([tab],false);await Layout();
        Descendants<ResultPane>(w).Single(x=>x.IsVisible).Forward("Claude");
        Check(w.Pages.Last().Agent=="Claude"&&w.Pages.Last().Draft.Contains(tab.Body)&&!w.Pages.Last().Busy,"handoff to draft only");
    }
}

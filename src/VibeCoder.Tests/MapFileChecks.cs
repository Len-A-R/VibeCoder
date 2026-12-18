using System.IO.Compression;
using System.Text;
using System.Text.Json;
using VibeCoder;
using VibeCoder.Runtime;

internal static class MapFileChecks
{
    static byte[] Archive(string name,string text)
    {
        using var buffer=new MemoryStream();
        using(var zip=new ZipArchive(buffer,ZipArchiveMode.Create,true))
        using(var stream=zip.CreateEntry(name).Open())stream.Write(Encoding.UTF8.GetBytes(text));
        return buffer.ToArray();
    }
    internal static void Run(string root,Action<bool,string> check)
    {
        const string classic="""
            <xmap-content xmlns="urn:xmind:xmap:xmlns:content:2.0">
              <sheet><topic id="root"><title>Проверка</title>
                <children><topics type="attached">
                  <topic id="a"><title>Склад</title><notes><plain>Проверить остатки</plain></notes></topic>
                  <topic id="b"><title>Заявка</title></topic>
                </topics></children>
              </topic><relationships><relationship end1="a" end2="b"><title>Поставка</title></relationship></relationships></sheet>
            </xmap-content>
            """;
        var legacy=MapFiles.Load(Archive("content.xml",classic),"xmind",out _);
        check(legacy.Title=="Проверка"&&legacy.State.Links.Single().Label=="Поставка"&&legacy.State.Styles[1].Comment=="Проверить остатки",
            "XMind XML workbook with namespace and relationships");
        const string modern="""
            [{"rootTopic":{"id":"a","title":"Первая","children":{"attached":[{"id":"b","title":"Узел","labels":["М2"]}]}}},
             {"rootTopic":{"id":"c","title":"Вторая","href":"xmind:#b"}}]
            """;
        var multiple=MapFiles.Load(Archive("content.json",modern),"xmind",out _);
        check(multiple.State.Styles[2].Details?.Tag=="М2"&&multiple.State.Styles[3].Details?.Reference?.Node==2&&
            multiple.Root().Edited(multiple.State).Nodes[0].Children.Count==2,"XMind multiple sheets and internal reference");
        // Inspect the ZIP independently. Our importer can read content.json even
        // when XMind cannot locate metadata through the manifest.
        using(var archive=new ZipArchive(new MemoryStream(MapFiles.XMind(legacy.Root(),legacy.State)),ZipArchiveMode.Read))
        {
            JsonDocument Read(string name)
            {
                using var input=archive.GetEntry(name)!.Open();
                return JsonDocument.Parse(input);
            }
            using var manifest=Read("manifest.json");
            check(manifest.RootElement.TryGetProperty("file-entries",out var entries)&&
                entries.ValueKind==JsonValueKind.Object&&
                new[]{"content.json","metadata.json"}.All(name=>entries.TryGetProperty(name,out var entry)&&
                    entry.ValueKind==JsonValueKind.Object&&archive.GetEntry(name)!=null),
                "XMind file-entries manifest lists the workbook and metadata");
            using var metadata=Read("metadata.json");
            using var sheets=Read("content.json");
            var active=metadata.RootElement.GetProperty("activeSheetId").GetString();
            check(!string.IsNullOrEmpty(active)&&sheets.RootElement.EnumerateArray().Any(s=>s.GetProperty("id").GetString()==active),
                "XMind metadata points to an existing sheet");
        }
        var mm=MapFiles.Load("""
            <map version="1.0.1"><node ID="top" TEXT="Задачи">
              <node ID="1" LINK="#2"><richcontent TYPE="NODE"><html><body><p>Заявка № 1</p></body></html></richcontent></node>
              <node ID="2" TEXT="Проверка" FOLDED="true"/>
            </node></map>
            """u8.ToArray(),"mm",out _);
        check(mm.State.Styles[1].Title=="Заявка № 1"&&mm.State.Styles[1].Details?.Reference?.Node==2&&mm.State.Folded.Contains(2),
            "FreeMind HTML caption, fold and node reference");
        foreach(var (ext,bytes) in new (string,byte[])[]{
            ("vmap",Archive("document.json","{}")),("xmind",Archive("content.json","[")),("mm","<map/>"u8.ToArray()),
            ("mm","<!DOCTYPE map [<!ENTITY x 'test'>]><map><node TEXT='&x;'/></map>"u8.ToArray()),("vmap",[1,2,3])})
        {
            bool refused=false;
            try{MapFiles.Load(bytes,ext,out _);}catch(IOException){refused=true;}
            check(refused,"reject invalid document · "+ext);
        }
        var folder=Path.Combine(root,"map-history");
        var map=new AnswerMap("# Ответ\n\n- Ветка",DateTime.UnixEpoch,"Codex");
        using(var db=new Store(folder))
        {
            for(int i=1;i<=53;i++)AnswerMaps.Save(db,"history-test",map,new("move",1,X:i));
        }
        using(var db=new Store(folder))
        {
            var versions=AnswerMaps.Versions(db,"history-test",map);
            check(versions.Length==50&&versions[0].Revision==52&&versions[^1].Revision==3,"last fifty history entries retained after restart");
            var restored=AnswerMaps.Save(db,"history-test",map,new("restore-version",Label:versions[^1].Id,Expected:53));
            check(restored.Revision==54&&restored.Offsets[1].X==3,"restore a compressed snapshot after restart");
        }
    }
}

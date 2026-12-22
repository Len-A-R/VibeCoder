using System.IO.Enumeration;
using System.Text.Json;

namespace VibeCoder;

public sealed record FileListOptions
{
    public static readonly string[] Modes=["Подробный","Компактный","Только имена","Краткий · по колонкам"];
    public static readonly string[] Light=["#155EB0","#8446BA","#A45206","#157449","#B42D52","#0A7383"];
    public static readonly string[] Dark=["#82BBFF","#CEA3FF","#F9BC72","#82DDA8","#FF93AC","#7FDDEB"];
    public int Mode {get;init;}
    public bool Colors {get;init;}=true;
    public bool Extension {get;init;}=true;
    public bool Size {get;init;}=true;
    public bool Modified {get;init;}=true;
    public string[] Masks {get;init;}=[
        "*.pas;*.cs;*.cpp;*.py;*.js;*.ts;*.sql;*.java;*.h;*.dpr",
        "*.zip;*.7z;*.rar;*.tar;*.gz;*.bz2;*.xz",
        "*.jpg;*.jpeg;*.png;*.gif;*.bmp;*.svg;*.webp",
        "*.md;*.txt;*.pdf;*.doc*;*.xls*;*.rtf",
        "*.exe;*.msi;*.dll;*.bat;*.cmd;*.sh;*.ps1",
        "*.json;*.xml;*.ini;*.config;*.yaml;*.yml;*.xaml"];
    static string SettingsFile=>Path.Combine(Platform.DataDirectory,"file-list.json");
    public static FileListOptions Load()
    {
        try
        {
            if(File.Exists(SettingsFile)&&JsonSerializer.Deserialize<FileListOptions>(File.ReadAllText(SettingsFile)) is
                {Mode:>=0 and <=3,Masks:{} masks} settings&&masks.Length==Light.Length&&masks.All(m=>m is {Length:<=1024}))
                return settings;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException){}
        return new();
    }
    public void Save()
    {
        Directory.CreateDirectory(Platform.DataDirectory);
        var temp=SettingsFile+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllText(temp,JsonSerializer.Serialize(this));File.Move(temp,SettingsFile,true);}
        finally{if(File.Exists(temp))File.Delete(temp);}
    }

    public Func<string,int> Matcher()
    {
        var patterns=Masks.Select(m=>m.Split(';',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)).ToArray();
        return name=>{
            if(Colors)
                for(int i=0;i<patterns.Length;i++)
                    foreach(var pattern in patterns[i])
                        if(FileSystemName.MatchesSimpleExpression(pattern,name,true))return i;
            return -1;
        };
    }
}

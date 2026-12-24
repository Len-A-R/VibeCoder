using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace VibeCoder;

internal sealed record AgentLimitWindow(string Name,double? Percent,double? Remaining,double? Total,bool Blocked,DateTimeOffset? ResetAt)
{
    internal string PercentText=>Percent is { } value?Math.Round(value,MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture)+"%":"—";
    internal string Details
    {
        get
        {
            string amount=Remaining is { } left&&Total is { } total?
                $"осталось {Credit(left)} из {Credit(total)} кредитов":Remaining is { } value?
                $"осталось {Credit(value)} кредитов":"осталось "+PercentText;
            if(Blocked)amount="лимит исчерпан"+(Remaining!=null?" · "+amount:"");
            else amount+=" · "+PercentText;
            if(When(ResetAt,DateTimeOffset.Now) is { } reset)amount+=" · сброс "+reset;
            return Name==""?amount:Name+": "+amount;
        }
    }
    internal static string Credit(double value)=>Math.Round(value).ToString("N0",CultureInfo.GetCultureInfo("ru-RU"));
    internal static string? When(DateTimeOffset? value,DateTimeOffset now)
    {
        if(value is not { } time)return null;
        time=time.ToOffset(now.Offset);
        int days=(time.Date-now.Date).Days;
        var russian=CultureInfo.GetCultureInfo("ru-RU");
        if(days<=0)return time.ToString("HH:mm",russian);
        if(days<7)return time.ToString("ddd HH:mm",russian).ToLower(russian);
        return time.ToString("d MMM",russian).ToLower(russian).TrimEnd('.');
    }
}

internal sealed record AgentLimit(string Agent,AgentLimitWindow Quota,AgentLimitWindow[] Bands)
{
    internal string Details=>string.Join("\n",new[]{Quota with{Name=Agent}}.Concat(Bands.Select(band=>band with{Name=Agent+" · "+band.Name}))
        .Select(window=>window.Details));
}

internal static class AgentLimits
{
    static readonly HttpClient Http=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false})
        {Timeout=TimeSpan.FromSeconds(20)};

    internal static async Task<AgentLimit[]> Fetch(CancellationToken cancel)
    {
        var settings=await Task.Run(ReadSettings,cancel);
        if(settings==null)return [];
        var (origin,key)=settings.Value;
        using var request=new HttpRequestMessage(HttpMethod.Get,origin+"/api/relay/limits");
        request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",key);
        request.Headers.Add("X-Requested-With","boatswain");
        using var response=await Http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,cancel);
        response.EnsureSuccessStatusCode();
        return Parse(await response.Content.ReadAsStringAsync(cancel));
    }

    static (string Origin,string Key)? ReadSettings()
    {
        string home=Environment.GetEnvironmentVariable("BOATSWAIN_HOME") is {Length:>0} configured?configured:
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Boatswain");
        string path=Path.Combine(home,"boatswain.json");
        if(!File.Exists(path))return null;
        using var json=JsonDocument.Parse(File.ReadAllText(path));
        var root=json.RootElement;
        string origin=root.TryGetProperty("portal",out var portal)&&portal.ValueKind==JsonValueKind.String?
            (portal.GetString()??"").TrimEnd('/'):"";
        string key=root.TryGetProperty("key",out var secret)&&secret.ValueKind==JsonValueKind.String?secret.GetString()??"":"";
        if(origin.Length==0||key.Length==0)return null;
        if(!Uri.TryCreate(origin,UriKind.Absolute,out var address)||address.Scheme!=Uri.UriSchemeHttps||address.Host.Length==0)
            throw new InvalidDataException("Адрес портала Boatswain должен использовать HTTPS.");
        return (origin,key);
    }

    internal static AgentLimit[] Parse(string text)
    {
        if(JsonNode.Parse(text) is not JsonObject root)return [];
        var rows=root["limits"] as JsonArray??root["providers"] as JsonArray??[];
        return rows.OfType<JsonObject>().Select(row=>
        {
            string name=Text(row,"name") is {Length:>0} label?label:Text(row,"provider");
            string agent=AgentName(name);
            var quota=Window(row,"");
            var bands=row["bands"] as JsonArray??[];
            return new AgentLimit(agent,quota,bands.OfType<JsonObject>().Select(band=>
                Window(band,BandName(Text(band,"name"),Text(band,"band")))).ToArray());
        }).Where(limit=>limit.Agent.Length>0).GroupBy(limit=>limit.Agent,StringComparer.OrdinalIgnoreCase)
            .Select(group=>group.First()).ToArray();
    }

    static AgentLimitWindow Window(JsonObject row,string name)
    {
        bool blocked=Bool(row,"blocked")||Bool(row,"budget_blocked")||Bool(row,"budgetBlocked");
        double? total=Number(row,"personal_limit_credits","personalLimitCredits","limit_credits","limitCredits");
        double? used=Number(row,"personal_used_credits","personalUsedCredits","spent_credits","spentCredits",
            "used_credits","usedCredits","ledger_used_credits","ledgerUsedCredits");
        double? remaining=Number(row,"remaining_credits","remainingCredits","left_credits","leftCredits");
        if(remaining==null&&total!=null&&used!=null)remaining=Math.Max(0,total.Value-used.Value);
        double? percent=Number(row,"left","remaining_percent","remainingPercent");
        if(percent==null&&Number(row,"used_percent","usedPercent") is { } spent)percent=100-spent;
        if(percent==null&&total is >0&&remaining!=null)percent=remaining/total*100;
        if(percent!=null)percent=Math.Clamp(percent.Value,0,100);
        if(blocked)percent=0;
        DateTimeOffset? reset=null;
        if(DateTimeOffset.TryParse(Text(row,"resetAt") is {Length:>0} camel?camel:Text(row,"reset_at"),
               CultureInfo.InvariantCulture,DateTimeStyles.None,out var at))reset=at;
        return new(name,percent,remaining,total,blocked,reset);
    }

    static string AgentName(string name)
    {
        if(name.Contains("codex",StringComparison.OrdinalIgnoreCase))return "Codex";
        if(name.Contains("claude",StringComparison.OrdinalIgnoreCase))return "Claude";
        if(name.Contains("kimi",StringComparison.OrdinalIgnoreCase))return "Kimi";
        return name;
    }

    static string BandName(string name,string band)
    {
        if(name.Length>0)return name;
        if(band=="7d")return "неделя";
        if(band=="month")return "месяц";
        if(band.EndsWith('h')&&int.TryParse(band[..^1],out int hours))return hours+" ч";
        return band;
    }

    static string Text(JsonObject row,string name)=>row[name]?.GetValueKind()==JsonValueKind.String?row[name]!.GetValue<string>():"";
    static bool Bool(JsonObject row,string name)=>row[name] is JsonValue value&&value.TryGetValue<bool>(out bool result)&&result;
    static double? Number(JsonObject row,params string[] names)
    {
        foreach(string name in names)
        {
            if(row[name] is not JsonValue value)continue;
            if(value.TryGetValue<double>(out double number)&&double.IsFinite(number))return number;
            if(value.TryGetValue<string>(out string? text)&&double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out number)&&double.IsFinite(number))return number;
        }
        return null;
    }
}

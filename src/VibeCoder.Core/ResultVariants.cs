namespace VibeCoder;

public static class ResultVariants
{
    static readonly Lazy<string> Script=new(()=>{
        using var resource=typeof(ResultVariants).Assembly.GetManifestResourceStream("VibeCoder.ResultVariants.js")
            ??throw new IOException("Отсутствует модуль переключения макетов.");
        using var reader=new StreamReader(resource);
        return reader.ReadToEnd();
    });

    public static bool HasVariants(string html)=>html.Contains("viz-carousel",StringComparison.Ordinal)
        &&html.Contains("data-variant",StringComparison.OrdinalIgnoreCase);

    // Only decorate the isolated preview. Saving and forwarding keep the original markup.
    public static string Preview(string html,bool? dark=null)
    {
        if(!HasVariants(html))return html;
        var theme=dark switch{true=>"dark",false=>"light",null=>"light dark"};
        return html+"<style>:root{color-scheme:"+theme+"}</style><script>"+Script.Value+"</script>";
    }
}

namespace VibeCoder;

internal static class AgentLimitChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var relay=AgentLimits.Parse("""
            {"limits":[
              {"name":"Codex","left":45,"resetAt":"2026-12-28T03:00:00+00:00","blocked":false,"bands":[]},
              {"name":"Claude","left":92,"resetAt":"2026-12-28T03:00:00+00:00","blocked":false,"bands":[
                {"name":"5 ч","left":96,"resetAt":"2026-12-24T06:00:00+00:00","blocked":false},
                {"name":"Fable","left":100,"resetAt":"2026-12-28T03:00:00+00:00","blocked":false}
              ]},
              {"name":"Kimi","left":100,"resetAt":"2026-12-28T03:00:00+00:00","blocked":false,"bands":[]}
            ]}
            """);
        check(relay.Select(row=>row.Agent).SequenceEqual(["Codex","Claude","Kimi"]),"read Boatswain agents");
        check(relay[0].Quota.Percent==45&&relay[0].Quota.PercentText=="45%"&&relay[0].Quota.ResetAt!=null,"read Boatswain percent and reset");
        check(relay[1].Bands.Select(row=>row.Name).SequenceEqual(["5 ч","Fable"])&&relay[1].Bands[0].Percent==96,"read Boatswain bands");
        check(relay[1].Details.Contains("Claude · 5 ч")&&relay[1].Details.Contains("сброс"),"Boatswain tooltip includes band and reset");

        var portal=AgentLimits.Parse("""
            {"providers":[
              {"provider":"claude","limit_credits":20000,"spent_credits":5000,"used_percent":25,"reset_at":"2026-12-28T03:00:00+00:00","bands":[
                {"band":"5h","limit_credits":4000,"used_credits":1000,"blocked":false}
              ]},
              {"provider":"codex","personal_limit_credits":10000,"personal_used_credits":3640,"personal_used_percent":36.4,"bands":[]},
              {"provider":"kimi","limit_credits":5000,"used_credits":5000,"used_percent":100,"blocked":true}
            ]}
            """);
        var claude=portal.Single(row=>row.Agent=="Claude");
        check(claude.Quota is {Percent:75,Remaining:15000,Total:20000},"calculate portal remainder in credits");
        check(claude.Details.Contains(AgentLimitWindow.Credit(15000))&&claude.Details.Contains(AgentLimitWindow.Credit(20000)),"tooltip contains absolute credits");
        check(claude.Bands[0] is {Name:"5 ч",Percent:75,Remaining:3000,Total:4000},"read portal band names and absolute remainder");
        var codex=portal.Single(row=>row.Agent=="Codex");
        check(codex.Quota.Remaining==6360&&codex.Quota.Total==10000&&Math.Abs(codex.Quota.Percent!.Value-63.6)<1e-9&&
            codex.Quota.PercentText=="64%","read Codex personal quota and round percent");
        var kimi=portal.Single(row=>row.Agent=="Kimi");
        check(kimi.Quota.Blocked&&kimi.Quota.Percent==0&&kimi.Quota.Remaining==0&&kimi.Quota.Details.Contains("лимит исчерпан"),"blocked quota reports exhaustion");
        check(AgentLimitWindow.When(null,DateTimeOffset.Now)==null,"missing reset is optional");
    }
}

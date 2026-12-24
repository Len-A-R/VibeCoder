using System.Windows.Threading;

namespace VibeCoder;

internal static partial class SelfTest
{
    static async Task AgentLimitChecks(MainWindow w)
    {
        var limits=AgentLimits.Parse("""
            {"providers":[
              {"provider":"codex","personal_limit_credits":10000,"personal_used_credits":3640,"personal_used_percent":36.4,"reset_at":"2026-12-28T03:00:00+00:00"},
              {"provider":"claude","limit_credits":20000,"spent_credits":5000,"used_percent":25,"bands":[
                {"name":"5 ч","limit_credits":4000,"used_credits":1000,"reset_at":"2026-12-24T06:00:00+00:00"}
              ]},
              {"provider":"kimi","limit_credits":5000,"used_credits":0,"used_percent":0}
            ]}
            """);
        w.RenderLimits(limits);
        await w.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
        w.UpdateLayout();
        Check(w.CodexLimit.Text=="64%"&&w.ClaudeLimit.Text=="75%"&&w.KimiLimit.Text=="100%","agent percentages in window title toolbar");
        Check(w.CodexLimit.IsVisible&&w.ClaudeLimit.IsVisible&&w.KimiLimit.IsVisible,"all agent percentages visible");
        string codex=w.CodexLimitButton.ToolTip.ToString()!,claude=w.ClaudeLimitButton.ToolTip.ToString()!;
        Check(codex.Contains(AgentLimitWindow.Credit(6360))&&codex.Contains(AgentLimitWindow.Credit(10000))&&
            codex.Contains("Новый диалог Codex · Ctrl+1"),"absolute credits and chat action in tooltip");
        Check(claude.Contains("Claude · 5 ч")&&claude.Contains(AgentLimitWindow.Credit(3000))&&claude.Contains("сброс"),
            "band credits and reset in tooltip");
        Check(w.DragArea.ActualWidth>=70,"limits leave a draggable title area");
        await Capture(w,"agent-limits");
        w.RenderLimits(limits,"портал недоступен");
        Check(w.CodexLimit.Text=="64%"&&w.CodexLimitButton.ToolTip.ToString()!.Contains("портал недоступен"),"last known limits survive refresh errors");
        w.RenderLimits([],"портал недоступен");
        Check(w.CodexLimitButton.ToolTip.ToString()!.Contains("портал недоступен"),"initial refresh error is visible in agent tooltip");
        w.RenderLimits([]);
        Check(!w.CodexLimit.IsVisible&&!w.ClaudeLimit.IsVisible&&!w.KimiLimit.IsVisible&&
            w.CodexLimitButton.ToolTip.ToString()=="Новый диалог Codex · Ctrl+1","missing limits leave ordinary agent tools");
    }
}

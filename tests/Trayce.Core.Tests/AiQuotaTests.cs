using Trayce.Core;

namespace Trayce.Core.Tests;

[TestClass]
public sealed class AiQuotaTests
{
    [TestMethod]
    public void Parses_real_agy_usage_json()
    {
        const string json = """
        {
          "status": "SUCCESS",
          "command": {
            "name": "usage",
            "data": {
              "groups": [
                {
                  "name": "Gemini Models",
                  "buckets": [
                    { "id": "gemini-weekly", "window": "weekly", "remaining_fraction": 0.8584 },
                    { "id": "gemini-5h", "window": "5h", "remaining_fraction": 0.7542 }
                  ]
                },
                {
                  "name": "Claude and GPT models",
                  "buckets": [
                    { "id": "3p-weekly", "window": "weekly", "remaining_fraction": 1 },
                    { "id": "3p-5h", "window": "5h", "remaining_fraction": 0.9 }
                  ]
                }
              ]
            }
          }
        }
        """;
        var q = AntigravityQuota.TryParseJson(json);
        Assert.IsNotNull(q);
        Assert.AreEqual(75.42, q.Value.Gemini5hPct, 0.01);
        Assert.AreEqual(85.84, q.Value.GeminiWeeklyPct, 0.01);
        Assert.AreEqual(90.0, q.Value.ThirdParty5hPct, 0.01);
        Assert.AreEqual(100.0, q.Value.ThirdPartyWeeklyPct, 0.01);
    }

    [TestMethod]
    public void Parses_grok_claude_and_codex_quotas()
    {
        var grok = GrokQuotaParser.TryParseJson("""{"status":"ok","plan":"Pro","period":"weekly","usedPercent":42.5}""");
        Assert.IsNotNull(grok);
        Assert.AreEqual(57.5, grok.Value, 0.01);

        var claude = ClaudeQuotaParser.TryParseJson("""{"rate_limits":{"five_hour":{"used_percentage":25},"seven_day":{"used_percentage":60},"fable_five_hour":{"used_percentage":15}}}""");
        Assert.IsNotNull(claude);
        Assert.AreEqual(75.0, claude.Value.FiveHourPct, 0.01);
        Assert.AreEqual(40.0, claude.Value.WeeklyPct, 0.01);
        Assert.AreEqual(85.0, claude.Value.FableFiveHourPct, 0.01);

        var codex = CodexQuotaParser.TryParseSessionLine("""{"payload":{"rate_limits":{"primary":{"used_percent":10},"secondary":{"used_percent":35}}}}""");
        Assert.IsNotNull(codex);
        Assert.AreEqual(90.0, codex.Value.FiveHourPct, 0.01);
        Assert.AreEqual(65.0, codex.Value.WeeklyPct, 0.01);
    }

    [TestMethod]
    public void Presenter_shows_ai_quotas_when_present_and_hides_numbers_in_discreet_mode()
    {
        var snap = SystemSnapshot.Empty with
        {
            Cpu = 20,
            AgyGemini5hPct = 75, AgyGeminiWeeklyPct = 86, Agy3p5hPct = 100,
            Claude5hPct = 80, ClaudeWeeklyPct = 20,
            Codex5hPct = 90, CodexWeeklyPct = 65,
            GrokRemainingPct = 58,
        };
        var normal = new TrayPresenter().Build(snap, Mode.Live, new()).Menu;
        Assert.AreEqual("Antigravity: Gemini 75% (5h) · 86% (sem) | 3P 100%", normal.First(e => e.Id == TrayPresenter.IdAiQuota).Label);
        Assert.AreEqual("Claude: 80% (5h) · 20% (sem)", normal.First(e => e.Id == TrayPresenter.IdClaudeQuota).Label);
        Assert.AreEqual("Codex: 90% (5h) · 65% (sem)", normal.First(e => e.Id == TrayPresenter.IdCodexQuota).Label);
        Assert.AreEqual("Grok: 58% restante", normal.First(e => e.Id == TrayPresenter.IdGrokQuota).Label);

        var discreet = new TrayPresenter().Build(snap, Mode.Live, new(Discreet: true)).Menu;
        Assert.AreEqual("Antigravity: Normal", discreet.First(e => e.Id == TrayPresenter.IdAiQuota).Label);
        Assert.AreEqual("Claude: Baixa", discreet.First(e => e.Id == TrayPresenter.IdClaudeQuota).Label);
        Assert.AreEqual("Codex: Normal", discreet.First(e => e.Id == TrayPresenter.IdCodexQuota).Label);
        Assert.AreEqual("Grok: Normal", discreet.First(e => e.Id == TrayPresenter.IdGrokQuota).Label);
    }

    [TestMethod]
    public void Bad_inputs_return_null()
    {
        Assert.IsNull(AntigravityQuota.TryParseJson(""));
        Assert.IsNull(AntigravityQuota.TryParseJson("{"));
        Assert.IsNull(GrokQuotaParser.TryParseJson("{}"));
        Assert.IsNull(ClaudeQuotaParser.TryParseJson("{}"));
        Assert.IsNull(CodexQuotaParser.TryParseSessionLine("{\"payload\":{}}"));
    }

    [TestMethod]
    public void Ring_metric_supports_ai_quotas_with_remaining_label_and_used_band()
    {
        var snap = SystemSnapshot.Empty with
        {
            AgyGemini5hPct = 72,
            Agy3p5hPct = 100,
            Claude5hPct = 20,
            ClaudeFable5hPct = 85,
            GrokRemainingPct = 55,
            Codex5hPct = 5,
        };
        var p = new TrayPresenter();
        var gem = p.Build(snap, Mode.Live, new(RingMetric.AgyGemini5h));
        Assert.AreEqual("72%", gem.Label);
        Assert.AreEqual(TrayceMonitor.Core.Band.Normal, gem.Band);

        var low = new TrayPresenter().Build(snap, Mode.Live, new(RingMetric.Claude5h));
        Assert.AreEqual("20%", low.Label);
        Assert.AreEqual(TrayceMonitor.Core.Band.High, low.Band);

        var crit = new TrayPresenter().Build(snap, Mode.Live, new(RingMetric.Codex5h));
        Assert.AreEqual("5%", crit.Label);
        Assert.AreEqual(TrayceMonitor.Core.Band.Critical, crit.Band);

        var fable = new TrayPresenter().Build(snap, Mode.Live, new(RingMetric.ClaudeFable5h));
        Assert.AreEqual("85%", fable.Label);
        Assert.AreEqual(TrayceMonitor.Core.Band.Normal, fable.Band);
    }
}

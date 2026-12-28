using TrayceMonitor.Core;

namespace Trayce.Core;

/// <summary>Qual leitura move o anel (a mesma ideia do "No icone" do Windows, incluindo cotas de IA).</summary>
public enum RingMetric
{
    Cpu,
    Memory,
    Gpu,
    AgyGemini5h,
    Agy3p5h,
    Claude5h,
    ClaudeFable5h,
    Grok,
    Codex5h,
}

public enum MenuKind { Info, Action, Toggle, Separator }

/// <summary>Um item do menu do indicador. Info = habilitado e sem acao (EXT-L3: item desabilitado fica esmaecido demais).</summary>
public sealed record MenuEntry(int Id, MenuKind Kind, string Label, string? ActionKey = null, bool Checked = false)
{
    public bool Enabled => true;
}

public enum Mode { Collecting, Live, Paused }

/// <summary>O que o indicador mostra: anel, rotulo ao lado do icone, frase de reserva (leitor de tela) e itens do menu.</summary>
public sealed record TrayContent(int RingLevel, Band Band, Mode Mode, string Label, string Title, IReadOnlyList<MenuEntry> Menu);

public sealed record PresenterOptions(RingMetric Metric = RingMetric.Cpu, bool Discreet = false, bool AutostartOn = false);

/// <summary>
/// Texto do indicador a partir de uma leitura. Modo discreto (EXT-M7, opcao A do Dono): esconde NUMEROS e NOMES
/// (valores, GB, taxas, temperatura, latencia, endereco), deixa so palavras de faixa; o anel continua igual.
/// Ids do menu fixos: o shell atualiza so o que mudou.
/// </summary>
public sealed class TrayPresenter
{
    public const double HotCpuTempC = 80.0;
    public const double HotGpuTempC = 80.0;
    public const double HotNvmeTempC = 70.0;
    public const int IdHeader = 1, IdSub = 2, IdCpu = 3, IdMem = 4, IdGpu = 5, IdDisk = 6, IdNet = 7, IdLat = 8,
        IdSep1 = 9, IdOpen = 10, IdPause = 11, IdDiscreet = 12, IdAutostart = 13, IdSep2 = 14, IdQuit = 15,
        IdAiQuota = 16, IdGrokQuota = 17, IdClaudeQuota = 18, IdCodexQuota = 19, IdSepAi = 20, IdClaudeFableQuota = 21;

    private readonly BandTracker _ring = new();

    /// <summary>Reinicia a memoria de faixa (ex.: trocou a metrica do anel).</summary>
    public void Reset() => _ring.Update(double.NaN);

    public TrayContent Build(SystemSnapshot s, Mode mode, PresenterOptions o)
    {
        bool isQuota = IsQuotaMetric(o.Metric);
        double raw = Pick(s, o.Metric);
        // Para cotas de IA, o anel mede o USO (100 - restante), mas o rotulo mostra o % RESTANTE.
        double ringValue = isQuota && !double.IsNaN(raw) ? Math.Clamp(100.0 - raw, 0.0, 100.0) : raw;
        bool noRing = mode != Mode.Live || double.IsNaN(ringValue);
        var band = noRing ? Band.NoData : _ring.Update(ringValue);
        if (noRing) _ring.Update(double.NaN);
        int level = noRing ? -1 : Bands.RingLevel(ringValue);
        string name = MetricName(o.Metric);

        string label = mode switch
        {
            Mode.Paused => "Pausado",
            Mode.Collecting => "…",
            _ => o.Discreet
                ? (isQuota ? QuotaWord(raw) : Word(band))
                : AnyHot(s) ? $"{Format.Percent(raw)} 🔥" : Format.Percent(raw),
        };
        var menu = BuildMenu(s, mode, o, band, name);
        string title = TitleText(s, mode, o, band, name);
        return new TrayContent(level, band, mode, label, title, menu);
    }

    public static bool IsQuotaMetric(RingMetric m) => m is not (RingMetric.Cpu or RingMetric.Memory or RingMetric.Gpu);

    public static string MetricName(RingMetric m) => m switch
    {
        RingMetric.Memory => "Memória",
        RingMetric.Gpu => "GPU",
        RingMetric.AgyGemini5h => "Gemini (5h)",
        RingMetric.Agy3p5h => "AGY Claude/GPT (5h)",
        RingMetric.Claude5h => "Claude (5h)",
        RingMetric.ClaudeFable5h => "Claude Fable (5h)",
        RingMetric.Grok => "Grok",
        RingMetric.Codex5h => "Codex (5h)",
        _ => "CPU",
    };

    public static string Word(Band b) => b switch { Band.Critical => "Crítica", Band.High => "Alta", Band.NoData => "—", _ => "Normal" };

    private static string TitleText(SystemSnapshot s, Mode mode, PresenterOptions o, Band band, string name)
    {
        if (mode == Mode.Paused) return "Trayce Monitor, pausado";
        if (mode == Mode.Collecting) return "Trayce Monitor, coletando";
        string head = band switch { Band.Critical => $"{name} crítica", Band.High => $"{name} alta", _ => "Tudo normal" };
        if (o.Discreet) return $"Trayce Monitor, {head}";
        return Format.Clip($"Trayce Monitor, CPU {Format.Percent(s.Cpu)}, memória {Format.Percent(s.MemPercent)}, GPU {Format.Percent(s.Gpu)}", 125);
    }

    private static List<MenuEntry> BuildMenu(SystemSnapshot s, Mode mode, PresenterOptions o, Band band, string name)
    {
        var m = new List<MenuEntry>();
        bool live = mode == Mode.Live, d = o.Discreet;
        string head = !live ? (mode == Mode.Paused ? "Pausado" : "Coletando…") : band == Band.Critical ? $"{name} crítica" : band == Band.High ? $"{name} alta" : "Tudo normal";
        string sub = !live ? (mode == Mode.Paused ? "Mostrando o último valor" : "Aguarde um instante")
            : d ? "Modo discreto" : band is Band.High or Band.Critical ? $"{Format.Percent(Pick(s, o.Metric))} de uso" : "Nada perto do limite";
        m.Add(new(IdHeader, MenuKind.Info, head));
        m.Add(new(IdSub, MenuKind.Info, live && !d && mode == Mode.Live ? sub + " · ao vivo" : sub));
        string cv = double.IsNaN(s.CpuTempC) ? Format.Percent(s.Cpu) : $"{Format.Percent(s.Cpu)} · {TempText(s.CpuTempC, HotCpuTempC)}";
        m.Add(new(IdCpu, MenuKind.Info, Line("CPU", live, d, cv, s.Cpu, Bands.Of(s.Cpu))));
        m.Add(new(IdMem, MenuKind.Info, Line("Memória", live, d, $"{Format.Percent(s.MemPercent)} ({Format.Memory(s.MemUsedGb, s.MemTotalGb)})", s.MemPercent, Bands.Of(s.MemPercent))));
        if (double.IsNaN(s.Gpu) && live) m.Add(new(IdGpu, MenuKind.Info, "GPU: sem medição"));
        else
        {
            string gv = double.IsNaN(s.GpuTempC) ? Format.Percent(s.Gpu) : $"{Format.Percent(s.Gpu)} · {TempText(s.GpuTempC, HotGpuTempC)}";
            m.Add(new(IdGpu, MenuKind.Info, Line("GPU", live, d, gv, s.Gpu, Bands.Of(s.Gpu))));
        }
        string diskLine = !live ? "Disco: —"
            : d ? "Disco: " + (Active(s.DiskReadBps, s.DiskWriteBps) ? "Ativo" : "Normal")
            : double.IsNaN(s.NvmeTempC) ? $"Disco: ↓ {Format.Rate(s.DiskReadBps)} · ↑ {Format.Rate(s.DiskWriteBps)}"
            : $"Disco: ↓ {Format.Rate(s.DiskReadBps)} · ↑ {Format.Rate(s.DiskWriteBps)} · {TempText(s.NvmeTempC, HotNvmeTempC)}";
        m.Add(new(IdDisk, MenuKind.Info, diskLine));
        m.Add(new(IdNet, MenuKind.Info, live ? (d ? "Rede: " + (Active(s.NetRxBps, s.NetTxBps) ? "Ativa" : "Parada") : $"Rede: ↓ {Format.Rate(s.NetRxBps)} · ↑ {Format.Rate(s.NetTxBps)}") : "Rede: —"));
        if (s.LatencyEnabled)
            m.Add(new(IdLat, MenuKind.Info, !live ? "Latência: —" : d ? "Latência: " + LatWord(s.GatewayMs) : $"Latência: roteador {Format.Latency(s.GatewayMs)} · internet {Format.Latency(s.InternetMs)}"));
        bool anyAi = s.Antigravity.HasAny || s.ExtraAi.HasClaude || s.ExtraAi.HasClaudeFable || s.ExtraAi.HasCodex || s.ExtraAi.HasGrok;
        if (anyAi) m.Add(new(IdSepAi, MenuKind.Separator, ""));
        if (s.Antigravity.HasAny)
            m.Add(new(IdAiQuota, MenuKind.Info, !live ? "Antigravity: —" : FormatAntigravity(s.Antigravity, d)));
        if (s.ExtraAi.HasClaude)
            m.Add(new(IdClaudeQuota, MenuKind.Info, !live ? "Claude: —" : FormatPair("Claude", s.ExtraAi.Claude5hPct, s.ExtraAi.ClaudeWeeklyPct, d)));
        if (s.ExtraAi.HasClaudeFable)
            m.Add(new(IdClaudeFableQuota, MenuKind.Info, !live ? "Claude Fable: —" : d ? $"Claude Fable: {QuotaWord(s.ExtraAi.ClaudeFable5hPct)}" : $"Claude Fable: {Format.Percent(s.ExtraAi.ClaudeFable5hPct)} (5h)"));
        if (s.ExtraAi.HasCodex)
            m.Add(new(IdCodexQuota, MenuKind.Info, !live ? "Codex: —" : FormatPair("Codex", s.ExtraAi.Codex5hPct, s.ExtraAi.CodexWeeklyPct, d)));
        if (s.ExtraAi.HasGrok)
            m.Add(new(IdGrokQuota, MenuKind.Info, !live ? "Grok: —" : d ? $"Grok: {QuotaWord(s.ExtraAi.GrokRemainingPct)}" : $"Grok: {Format.Percent(s.ExtraAi.GrokRemainingPct)} restante"));
        m.Add(new(IdSep1, MenuKind.Separator, ""));
        m.Add(new(IdOpen, MenuKind.Action, "Abrir painel", "open"));
        m.Add(new(IdPause, MenuKind.Action, mode == Mode.Paused ? "Retomar atualização" : "Pausar atualização", "pause"));
        m.Add(new(IdDiscreet, MenuKind.Toggle, "Modo discreto", "discreet", o.Discreet));
        m.Add(new(IdAutostart, MenuKind.Toggle, "Iniciar com o sistema", "autostart", o.AutostartOn));
        m.Add(new(IdSep2, MenuKind.Separator, ""));
        m.Add(new(IdQuit, MenuKind.Action, "Sair do Trayce Monitor", "quit"));
        return m;
    }

    private static bool IsHot(double tempC, double limitC) => !double.IsNaN(tempC) && tempC > limitC;
    private static bool AnyHot(SystemSnapshot s) => IsHot(s.CpuTempC, HotCpuTempC) || IsHot(s.GpuTempC, HotGpuTempC) || IsHot(s.NvmeTempC, HotNvmeTempC);
    private static string TempText(double tempC, double limitC) => IsHot(tempC, limitC) ? $"{Format.Temperature(tempC)} 🔥" : Format.Temperature(tempC);
    private static double Pick(SystemSnapshot s, RingMetric m) => m switch
    {
        RingMetric.Memory => s.MemPercent,
        RingMetric.Gpu => s.Gpu,
        RingMetric.AgyGemini5h => s.AgyGemini5hPct,
        RingMetric.Agy3p5h => s.Agy3p5hPct,
        RingMetric.Claude5h => s.Claude5hPct,
        RingMetric.ClaudeFable5h => s.ClaudeFable5hPct,
        RingMetric.Grok => s.GrokRemainingPct,
        RingMetric.Codex5h => s.Codex5hPct,
        _ => s.Cpu,
    };
    private static bool Active(double a, double b) => (!double.IsNaN(a) && a >= 1024) || (!double.IsNaN(b) && b >= 1024);
    private static string LatWord(double ms) => double.IsNaN(ms) ? "—" : ms < 50 ? "Boa" : ms < 150 ? "Alta" : "Muito alta";

    private static string QuotaWord(double remainingPct) =>
        double.IsNaN(remainingPct) ? "—" : remainingPct <= 5 ? "Esgotada" : remainingPct <= 25 ? "Baixa" : "Normal";

    private static string FormatPair(string name, double h5, double wk, bool discreet)
    {
        if (discreet)
        {
            double min = double.IsNaN(h5) ? wk : double.IsNaN(wk) ? h5 : Math.Min(h5, wk);
            return $"{name}: {QuotaWord(min)}";
        }
        var p = new List<string>();
        if (!double.IsNaN(h5)) p.Add($"{Format.Percent(h5)} (5h)");
        if (!double.IsNaN(wk)) p.Add($"{Format.Percent(wk)} (sem)");
        return p.Count == 0 ? $"{name}: —" : $"{name}: {string.Join(" · ", p)}";
    }

    private static string FormatAntigravity(AntigravityQuota q, bool discreet)
    {
        if (discreet) return $"Antigravity: {QuotaWord(q.MinKnownPct())}";
        var parts = new List<string>();
        if (!double.IsNaN(q.Gemini5hPct) || !double.IsNaN(q.GeminiWeeklyPct))
        {
            var g = new List<string>();
            if (!double.IsNaN(q.Gemini5hPct)) g.Add($"{Format.Percent(q.Gemini5hPct)} (5h)");
            if (!double.IsNaN(q.GeminiWeeklyPct)) g.Add($"{Format.Percent(q.GeminiWeeklyPct)} (sem)");
            parts.Add($"Gemini {string.Join(" · ", g)}");
        }
        if (!double.IsNaN(q.ThirdParty5hPct) || !double.IsNaN(q.ThirdPartyWeeklyPct))
        {
            double tp = double.IsNaN(q.ThirdParty5hPct) ? q.ThirdPartyWeeklyPct : q.ThirdParty5hPct;
            parts.Add($"3P {Format.Percent(tp)}");
        }
        return parts.Count == 0 ? "Antigravity: —" : $"Antigravity: {string.Join(" | ", parts)}";
    }

    private static string Line(string name, bool live, bool discreet, string value, double pct, Band b)
    {
        if (!live) return $"{name}: —";
        if (discreet) return $"{name}: {Word(b)}";
        return b switch { Band.Critical => $"{name}: {value} · Crítica", Band.High => $"{name}: {value} · Alta", _ => $"{name}: {value}" };
    }
}

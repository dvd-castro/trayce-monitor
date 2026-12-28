using TrayceMonitor.Core;

namespace Trayce.Core;

/// <summary>Qual leitura move o anel (a mesma ideia do "No icone" do Windows).</summary>
public enum RingMetric { Cpu, Memory, Gpu }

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
        IdSep1 = 9, IdOpen = 10, IdPause = 11, IdDiscreet = 12, IdAutostart = 13, IdSep2 = 14, IdQuit = 15;

    private readonly BandTracker _ring = new();

    /// <summary>Reinicia a memoria de faixa (ex.: trocou a metrica do anel).</summary>
    public void Reset() => _ring.Update(double.NaN);

    public TrayContent Build(SystemSnapshot s, Mode mode, PresenterOptions o)
    {
        double v = o.Metric switch { RingMetric.Memory => s.MemPercent, RingMetric.Gpu => s.Gpu, _ => s.Cpu };
        bool noRing = mode != Mode.Live || double.IsNaN(v);
        var band = noRing ? Band.NoData : _ring.Update(v);
        if (noRing) _ring.Update(double.NaN);
        int level = noRing ? -1 : Bands.RingLevel(v);
        string name = o.Metric switch { RingMetric.Memory => "Memória", RingMetric.Gpu => "GPU", _ => "CPU" };

        string label = mode switch
        {
            Mode.Paused => "Pausado",
            Mode.Collecting => "…",
            _ => o.Discreet ? Word(band) : AnyHot(s) ? $"{Format.Percent(v)} 🔥" : Format.Percent(v),
        };
        var menu = BuildMenu(s, mode, o, band, name);
        string title = TitleText(s, mode, o, band, name);
        return new TrayContent(level, band, mode, label, title, menu);
    }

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
    private static double Pick(SystemSnapshot s, RingMetric m) => m switch { RingMetric.Memory => s.MemPercent, RingMetric.Gpu => s.Gpu, _ => s.Cpu };
    private static bool Active(double a, double b) => (!double.IsNaN(a) && a >= 1024) || (!double.IsNaN(b) && b >= 1024);
    private static string LatWord(double ms) => double.IsNaN(ms) ? "—" : ms < 50 ? "Boa" : ms < 150 ? "Alta" : "Muito alta";

    private static string Line(string name, bool live, bool discreet, string value, double pct, Band b)
    {
        if (!live) return $"{name}: —";
        if (discreet) return $"{name}: {Word(b)}";
        return b switch { Band.Critical => $"{name}: {value} · Crítica", Band.High => $"{name}: {value} · Alta", _ => $"{name}: {value}" };
    }
}

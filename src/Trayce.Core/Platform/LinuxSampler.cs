namespace Trayce.Core;

/// <summary>Junta os coletores de /proc numa leitura (<see cref="SystemSnapshot"/>). Roda na thread do amostrador.</summary>
public sealed class LinuxSampler
{
    private readonly FsRoot _fs;
    private readonly Func<long> _nowMs;
    private readonly CpuCollector _cpu;
    private readonly MemoryCollector _mem;
    private readonly DiskCollector _disk;
    private readonly NetCollector _net;
    private readonly HwmonTempReader _temps;
    private readonly GpuProbe? _gpu;
    private readonly LatencyProbe? _latency;
    private readonly AntigravityProbe? _antigravity;
    private readonly ExtraAiQuotaProbe? _extraAi;

    public LinuxSampler(FsRoot? fs = null, Func<long>? nowMs = null, GpuProbe? gpu = null, LatencyProbe? latency = null, HwmonTempReader? temps = null, AntigravityProbe? antigravity = null, ExtraAiQuotaProbe? extraAi = null)
    {
        _fs = fs ?? new FsRoot();
        _nowMs = nowMs ?? (() => Environment.TickCount64);
        _gpu = gpu; _latency = latency; _antigravity = antigravity; _extraAi = extraAi;
        _cpu = new CpuCollector(_fs); _mem = new MemoryCollector(_fs); _disk = new DiskCollector(_fs); _net = new NetCollector(_fs);
        _temps = temps ?? new HwmonTempReader(_fs);
    }

    public SystemSnapshot Sample()
    {
        long now = _nowMs();
        var (mp, mu, mt) = _mem.Sample();
        var (dr, dw) = _disk.Sample(now);
        var (rx, tx) = _net.Sample(now);
        var g = _gpu?.Read() ?? GpuReading.None;
        var t = _temps.Read();
        var agy = _antigravity?.Current ?? AntigravityQuota.None;
        var ex = _extraAi?.Current ?? ExtraAiQuotas.None;
        return SystemSnapshot.Empty with
        {
            Cpu = _cpu.Sample(), CpuTempC = t.CpuTempC, NvmeTempC = t.NvmeTempC,
            MemPercent = mp, MemUsedGb = mu, MemTotalGb = mt,
            DiskReadBps = dr, DiskWriteBps = dw, NetRxBps = rx, NetTxBps = tx,
            Gpu = g.Usage, GpuTempC = g.TempC,
            LatencyEnabled = _latency is { Running: true }, InternetMs = _latency?.InternetMs ?? double.NaN, GatewayMs = _latency?.GatewayMs ?? double.NaN,
            AgyGemini5hPct = agy.Gemini5hPct, AgyGeminiWeeklyPct = agy.GeminiWeeklyPct,
            Agy3p5hPct = agy.ThirdParty5hPct, Agy3pWeeklyPct = agy.ThirdPartyWeeklyPct,
            GrokRemainingPct = ex.GrokRemainingPct,
            Claude5hPct = ex.Claude5hPct, ClaudeWeeklyPct = ex.ClaudeWeeklyPct, ClaudeFable5hPct = ex.ClaudeFable5hPct,
            Codex5hPct = ex.Codex5hPct, CodexWeeklyPct = ex.CodexWeeklyPct,
        };
    }
}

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

    public LinuxSampler(FsRoot? fs = null, Func<long>? nowMs = null, GpuProbe? gpu = null, LatencyProbe? latency = null, HwmonTempReader? temps = null)
    {
        _fs = fs ?? new FsRoot();
        _nowMs = nowMs ?? (() => Environment.TickCount64);
        _gpu = gpu; _latency = latency;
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
        return SystemSnapshot.Empty with
        {
            Cpu = _cpu.Sample(), CpuTempC = t.CpuTempC, NvmeTempC = t.NvmeTempC,
            MemPercent = mp, MemUsedGb = mu, MemTotalGb = mt,
            DiskReadBps = dr, DiskWriteBps = dw, NetRxBps = rx, NetTxBps = tx,
            Gpu = g.Usage, GpuTempC = g.TempC,
            LatencyEnabled = _latency is { Running: true }, InternetMs = _latency?.InternetMs ?? double.NaN, GatewayMs = _latency?.GatewayMs ?? double.NaN,
        };
    }
}

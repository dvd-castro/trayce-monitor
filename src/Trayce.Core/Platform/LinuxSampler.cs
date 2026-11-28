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

    public LinuxSampler(FsRoot? fs = null, Func<long>? nowMs = null)
    {
        _fs = fs ?? new FsRoot();
        _nowMs = nowMs ?? (() => Environment.TickCount64);
        _cpu = new CpuCollector(_fs); _mem = new MemoryCollector(_fs); _disk = new DiskCollector(_fs); _net = new NetCollector(_fs);
    }

    public SystemSnapshot Sample()
    {
        long now = _nowMs();
        var (mp, mu, mt) = _mem.Sample();
        var (dr, dw) = _disk.Sample(now);
        var (rx, tx) = _net.Sample(now);
        return SystemSnapshot.Empty with
        {
            Cpu = _cpu.Sample(), MemPercent = mp, MemUsedGb = mu, MemTotalGb = mt,
            DiskReadBps = dr, DiskWriteBps = dw, NetRxBps = rx, NetTxBps = tx,
        };
    }
}

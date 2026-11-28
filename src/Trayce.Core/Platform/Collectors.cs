using TrayceMonitor.Core;
namespace Trayce.Core;

/// <summary>Raiz dos arquivos do sistema. Em producao "/", nos testes uma pasta com proc/ e sys/ gravados.</summary>
public sealed class FsRoot(string root = "/")
{
    public string Root { get; } = root;
    public string Path(string rel) => System.IO.Path.Combine(Root, rel);
    public string? Read(string rel)
    {
        try { return File.ReadAllText(Path(rel)); }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }
    public bool Exists(string rel) { string p = Path(rel); return File.Exists(p) || Directory.Exists(p); }
}

/// <summary>CPU: variacao de /proc/stat entre duas leituras. A primeira leitura devolve NaN.</summary>
public sealed class CpuCollector(FsRoot fs)
{
    private (ulong Busy, ulong Total)? _last;

    public double Sample()
    {
        var cur = fs.Read("proc/stat") is { } t ? ProcParsers.CpuStat(t) : null;
        double pct = double.NaN;
        if (cur is not null && _last is not null && cur.Value.Total > _last.Value.Total && cur.Value.Busy >= _last.Value.Busy)
            pct = Math.Clamp(100.0 * (cur.Value.Busy - _last.Value.Busy) / (cur.Value.Total - _last.Value.Total), 0, 100);
        _last = cur;
        return pct;
    }
}

/// <summary>Memoria: usada = total - disponivel (MemAvailable), a mesma conta do Windows (total - disponivel).</summary>
public sealed class MemoryCollector(FsRoot fs)
{
    public (double Percent, double UsedGb, double TotalGb) Sample()
    {
        var m = fs.Read("proc/meminfo") is { } t ? ProcParsers.MemInfo(t) : null;
        if (m is null) return (double.NaN, double.NaN, double.NaN);
        double total = m.Value.TotalKb * 1024.0, used = (m.Value.TotalKb - m.Value.AvailableKb) * 1024.0;
        return (100.0 * used / total, used / 1073741824.0, total / 1073741824.0);
    }
}

/// <summary>
/// Disco: taxa de leitura e escrita dos discos FISICOS inteiros. Conta so o que tem /sys/block/NOME/device (sda, nvme0n1,
/// mmcblk0), o que exclui particoes (sem entrada em /sys/block), loop, zram, ram, dm-* e md*: sem dupla contagem.
/// </summary>
public sealed class DiskCollector(FsRoot fs)
{
    public const int SectorBytes = 512;
    private readonly CounterRate _read = new(), _write = new();
    private readonly Dictionary<string, bool> _physical = new();

    internal bool IsPhysicalDisk(string name)
    {
        if (_physical.TryGetValue(name, out bool known)) return known;
        bool ok = !name.StartsWith("loop", StringComparison.Ordinal) && !name.StartsWith("zram", StringComparison.Ordinal)
                  && !name.StartsWith("ram", StringComparison.Ordinal) && !name.StartsWith("dm-", StringComparison.Ordinal)
                  && !name.StartsWith("md", StringComparison.Ordinal) && fs.Exists($"sys/block/{name}/device");
        _physical[name] = ok;
        return ok;
    }

    public (double ReadBps, double WriteBps) Sample(long nowMs)
    {
        var d = fs.Read("proc/diskstats") is { } t ? ProcParsers.DiskStats(t, IsPhysicalDisk) : null;
        if (d is null) return (double.NaN, double.NaN);
        return (_read.Update(d.Value.SectorsRead * SectorBytes, nowMs), _write.Update(d.Value.SectorsWritten * SectorBytes, nowMs));
    }
}

/// <summary>Rede: soma das interfaces FISICAS (sem lo, bridges, veth, VPN, virbr). Ver <see cref="NetInterfaceFilter"/>.</summary>
public sealed class NetCollector(FsRoot fs)
{
    private readonly CounterRate _rx = new(), _tx = new();
    private readonly Dictionary<string, bool> _counted = new();

    private bool Counted(string name)
    {
        if (_counted.TryGetValue(name, out bool known)) return known;
        bool ok = NetInterfaceFilter.IsCounted(name, fs.Exists($"sys/class/net/{name}") ? fs.Exists($"sys/class/net/{name}/device") : null);
        _counted[name] = ok;
        return ok;
    }

    public (double RxBps, double TxBps) Sample(long nowMs)
    {
        var n = fs.Read("proc/net/dev") is { } t ? ProcParsers.NetDev(t, Counted) : null;
        if (n is null) return (double.NaN, double.NaN);
        return (_rx.Update(n.Value.RxBytes, nowMs), _tx.Update(n.Value.TxBytes, nowMs));
    }
}

public static class NetInterfaceFilter
{
    private static readonly string[] VirtualPrefixes =
        ["lo", "docker", "br-", "br0", "virbr", "veth", "tun", "tap", "wg", "tailscale", "zt", "ppp", "vboxnet", "vmnet", "lxc", "lxd", "cni", "flannel", "cali", "dummy", "ifb", "bond", "sit", "ip6tnl", "gre", "nordlynx", "proton", "utun"];

    /// <summary>
    /// Conta a interface? Nome virtual (lo, bridges, veth, VPN) nunca conta. Se o sysfs informa (hasDevice != null),
    /// so conta quem tem hardware (/sys/class/net/NOME/device); sem sysfs, vale o nome.
    /// </summary>
    public static bool IsCounted(string name, bool? hasDevice)
    {
        foreach (var p in VirtualPrefixes)
            if (name.StartsWith(p, StringComparison.Ordinal)) return false;
        return hasDevice ?? true;
    }
}

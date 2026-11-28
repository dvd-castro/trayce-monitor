using Trayce.Core;

namespace Trayce.Core.Tests;

[TestClass]
public sealed class CollectorTests
{
    private static FsRoot Fx(string t) => new(Path.Combine(AppContext.BaseDirectory, "fixtures", "linux1", t));

    [TestMethod]
    public void Cpu_first_sample_is_nan_then_delta_of_proc_stat()
    {
        // t0 -> t1: ocupado +52 jiffies, total +82
        var seq = new SwitchRoot("t0", "t1");
        var cs = new CpuCollector(seq.Fs);
        Assert.IsTrue(double.IsNaN(cs.Sample()));
        seq.Next();
        Assert.AreEqual(100.0 * 52 / 82, cs.Sample(), 0.01);
    }

    [TestMethod]
    public void Memory_is_total_minus_available()
    {
        var (p, used, total) = new MemoryCollector(Fx("t0")).Sample();
        Assert.AreEqual(23958020 * 1024.0 / 1073741824.0, total, 1e-9);
        Assert.AreEqual((23958020 - 17479216) * 1024.0 / 1073741824.0, used, 1e-9);
        Assert.AreEqual(100.0 * (23958020 - 17479216) / 23958020, p, 1e-9);
    }

    [TestMethod]
    public void Disk_counts_only_whole_physical_disks()
    {
        var seq = new SwitchRoot("t0", "t1");
        var d = new DiskCollector(seq.Fs);
        var first = d.Sample(0);
        Assert.IsTrue(double.IsNaN(first.ReadBps));
        seq.Next();
        var (r, w) = d.Sample(1000);
        // nvme0n1 +2048 setores lidos (1 MiB) e +4096 escritos (2 MiB); sdb +1024 lidos (512 KiB); loop, zram, dm e particoes nao contam
        Assert.AreEqual(1048576 + 524288, r, 1e-6);
        Assert.AreEqual(2097152, w, 1e-6);
    }

    [TestMethod]
    public void Disk_rate_scales_with_elapsed_time()
    {
        var seq = new SwitchRoot("t0", "t1");
        var d = new DiskCollector(seq.Fs); d.Sample(0); seq.Next();
        Assert.AreEqual((1048576 + 524288) / 2.0, d.Sample(2000).ReadBps, 1e-6);
    }

    [TestMethod]
    public void Net_counts_only_physical_interfaces()
    {
        var seq = new SwitchRoot("t0", "t1");
        var n = new NetCollector(seq.Fs);
        Assert.IsTrue(double.IsNaN(n.Sample(0).RxBps));
        seq.Next();
        var (rx, tx) = n.Sample(1000);
        Assert.AreEqual(204800 + 10240, rx, 1e-6);   // enp5s0 + wlp3s0; lo, docker0, veth, br-, virbr, tun, wg, tailscale ficam fora
        Assert.AreEqual(40960 + 2048, tx, 1e-6);
    }

    [TestMethod]
    [DataRow("lo", null, false)] [DataRow("docker0", null, false)] [DataRow("br-1f2e3d", null, false)] [DataRow("virbr0", null, false)]
    [DataRow("veth9a1", null, false)] [DataRow("tun0", null, false)] [DataRow("tap1", null, false)] [DataRow("wg0", null, false)]
    [DataRow("tailscale0", null, false)] [DataRow("ppp0", null, false)] [DataRow("zt1234", null, false)]
    [DataRow("enp5s0", null, true)] [DataRow("wlp3s0", null, true)] [DataRow("eth0", null, true)] [DataRow("enx001122", null, true)]
    [DataRow("enp5s0", true, true)] [DataRow("enp5s0", false, false)] [DataRow("wlan0", false, false)]
    public void Interface_filter(string name, bool? hasDevice, bool expected) => Assert.AreEqual(expected, NetInterfaceFilter.IsCounted(name, hasDevice));

    [TestMethod]
    public void Counter_reset_gives_nan_instead_of_negative_rate()
    {
        string tmp = Path.Combine(Path.GetTempPath(), "trayce-t-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(tmp, "proc", "net"));
        string dev = Path.Combine(tmp, "proc", "net", "dev");
        string H = "Inter-|   Receive |  Transmit\n face |bytes packets errs drop fifo frame compressed multicast|bytes packets errs drop fifo colls carrier compressed\n";
        try
        {
            File.WriteAllText(dev, H + "  eth0: 5000 1 0 0 0 0 0 0 6000 1 0 0 0 0 0 0\n");
            var n = new NetCollector(new FsRoot(tmp)); n.Sample(0);
            File.WriteAllText(dev, H + "  eth0: 100 1 0 0 0 0 0 0 100 1 0 0 0 0 0 0\n");
            Assert.IsTrue(double.IsNaN(n.Sample(1000).RxBps));
        }
        finally { Directory.Delete(tmp, true); }
    }

    [TestMethod]
    public void Missing_or_garbage_files_give_nan_never_throw()
    {
        var empty = new FsRoot(Path.Combine(Path.GetTempPath(), "trayce-nao-existe-" + Guid.NewGuid().ToString("N")));
        Assert.IsTrue(double.IsNaN(new CpuCollector(empty).Sample()));
        Assert.IsTrue(double.IsNaN(new MemoryCollector(empty).Sample().Percent));
        Assert.IsTrue(double.IsNaN(new DiskCollector(empty).Sample(0).ReadBps));
        Assert.IsTrue(double.IsNaN(new NetCollector(empty).Sample(0).RxBps));
        Assert.IsNull(ProcParsers.CpuStat("lixo\ncpu  a b c"));
        Assert.IsNull(ProcParsers.MemInfo("MemTotal: x kB"));
        Assert.IsNull(ProcParsers.NetDev("sem dois pontos", _ => true));
    }

    [TestMethod]
    public void Default_gateway_from_recorded_route_table()
    {
        string route = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "linux1", "t0", "proc", "net", "route"));
        Assert.AreEqual("192.168.1.254", ProcParsers.Ipv4(ProcParsers.DefaultGateway(route)!.Value));
        Assert.IsNull(ProcParsers.DefaultGateway("Iface\tDestination\tGateway\tFlags\tRefCnt\tUse\tMetric\tMask\nenp5s0\t0001A8C0\t00000000\t0001\t0\t0\t100\t00FFFFFF\n"));
    }

    /// <summary>Raiz que alterna entre as pastas t0 e t1 gravadas (copiadas para uma pasta temporaria unica).</summary>
    private sealed class SwitchRoot
    {
        private readonly string _tmp = Path.Combine(Path.GetTempPath(), "trayce-sw-" + Guid.NewGuid().ToString("N"));
        private readonly string[] _names;
        private int _i;
        public FsRoot Fs { get; }
        public SwitchRoot(params string[] names)
        {
            _names = names; Fs = new FsRoot(_tmp); Directory.CreateDirectory(_tmp);
            Copy(_names[0]);
        }
        public void Next() { _i++; Copy(_names[_i]); }
        private void Copy(string t)
        {
            string src = Path.Combine(AppContext.BaseDirectory, "fixtures", "linux1", t);
            foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
            {
                string dst = Path.Combine(_tmp, Path.GetRelativePath(src, f));
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                File.Copy(f, dst, true);
            }
        }
    }
}

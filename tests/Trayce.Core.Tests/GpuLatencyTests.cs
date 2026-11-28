using System.Net;
using Trayce.Core;

namespace Trayce.Core.Tests;

[TestClass]
public sealed class GpuTests
{
    private sealed class FakeGpu(bool available, GpuReading r) : IGpuReader
    {
        public bool Available => available; public GpuReading Read() => r; public void Dispose() { }
    }

    [TestMethod]
    public void Amdgpu_sysfs_is_read_from_recorded_files()
    {
        var amd = new AmdGpuReader(new FsRoot(Path.Combine(AppContext.BaseDirectory, "fixtures", "amd1")));
        Assert.IsTrue(amd.Available);
        var g = amd.Read();
        Assert.AreEqual(37, g.Usage);
        Assert.AreEqual(54.0, g.TempC);
    }

    [TestMethod]
    public void Amdgpu_without_hardware_is_null_not_zero()
    {
        var amd = new AmdGpuReader(new FsRoot(Path.Combine(Path.GetTempPath(), "trayce-sem-gpu-" + Guid.NewGuid().ToString("N"))));
        Assert.IsFalse(amd.Available);
        var g = amd.Read();
        Assert.IsTrue(double.IsNaN(g.Usage) && double.IsNaN(g.TempC));
    }

    [TestMethod]
    public void Nvml_missing_library_is_unavailable_and_never_throws()
    {
        using var n = new NvmlGpuReader("libnao-existe-trayce.so.9");
        Assert.IsFalse(n.Available);
        Assert.IsTrue(double.IsNaN(n.Read().Usage));
    }

    [TestMethod]
    public void Probe_takes_the_max_of_available_readers_and_skips_absent_ones()
    {
        using var p = new GpuProbe(new FakeGpu(true, new(20, 50)), new FakeGpu(false, new(99, 99)), new FakeGpu(true, new(35, double.NaN)));
        var g = p.Read();
        Assert.AreEqual(35, g.Usage);
        Assert.AreEqual(50, g.TempC);
        using var none = new GpuProbe(new FakeGpu(false, new(1, 1)));
        Assert.IsFalse(none.Available);
        Assert.IsTrue(double.IsNaN(none.Read().Usage));
    }

    [TestMethod]
    public void Nvml_real_read_on_this_machine_is_in_range_when_a_driver_exists()
    {
        using var n = new NvmlGpuReader();
        if (!n.Available) { Assert.Inconclusive("sem libnvidia-ml.so.1 ou sem GPU NVIDIA nesta maquina"); return; }
        var g = n.Read();
        Assert.IsTrue(g.Usage is >= 0 and <= 100, $"uso {g.Usage}");
        Assert.IsTrue(g.TempC is > 0 and < 130, $"temp {g.TempC}");
    }
}

[TestClass]
public sealed class LatencyTests
{
    private sealed class FakeEcho(Func<IPAddress, float> f) : IEcho
    {
        public readonly List<string> Calls = new();
        public float Echo(IPAddress d, int t) { Calls.Add(d.ToString()); return f(d); }
        public void Dispose() { }
    }

    private static FsRoot Route(string text)
    {
        string d = Path.Combine(Path.GetTempPath(), "trayce-rt-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(d, "proc", "net"));
        File.WriteAllText(Path.Combine(d, "proc", "net", "route"), text);
        return new FsRoot(d);
    }

    private static readonly string RouteOk = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "linux1", "t0", "proc", "net", "route"));

    [TestMethod]
    public void Gateway_comes_from_proc_net_route_and_is_measured()
    {
        var echo = new FakeEcho(_ => 1.5f);
        using var p = new LatencyProbe(echo, Route(RouteOk), useDefaultInternet: false);
        p.RunTick();
        CollectionAssert.AreEqual(new[] { "192.168.1.254" }, echo.Calls);
        Assert.AreEqual(1.5, p.GatewayMs);
        Assert.IsTrue(double.IsNaN(p.InternetMs));
    }

    [TestMethod]
    public void No_default_route_means_no_gateway_reading()
    {
        var echo = new FakeEcho(_ => 1f);
        using var p = new LatencyProbe(echo, Route("Iface\tDestination\tGateway\tFlags\n"), useDefaultInternet: false);
        p.RunTick();
        Assert.AreEqual(0, echo.Calls.Count);
        Assert.IsTrue(double.IsNaN(p.GatewayMs));
    }

    [TestMethod]
    public void Failures_back_off_then_recover()
    {
        bool up = false;
        var echo = new FakeEcho(_ => up ? 2f : float.NaN);
        using var p = new LatencyProbe(echo, Route(RouteOk), useDefaultInternet: false);
        p.RunTick();                 // falha 1: proximo tick pula
        Assert.AreEqual(1, echo.Calls.Count);
        p.RunTick();                 // pulado (nenhum eco novo)
        Assert.AreEqual(1, echo.Calls.Count);
        p.RunTick();                 // tenta de novo (falha 2: pula 3)
        Assert.AreEqual(2, echo.Calls.Count);
        for (int i = 0; i < 3; i++) p.RunTick();
        Assert.AreEqual(2, echo.Calls.Count);
        up = true;
        p.RunTick();
        Assert.AreEqual(3, echo.Calls.Count);
        Assert.AreEqual(2.0, p.GatewayMs);
    }

    [TestMethod]
    public void Pause_clears_readings_and_start_stop_is_idempotent()
    {
        var echo = new FakeEcho(_ => 3f);
        using var p = new LatencyProbe(echo, Route(RouteOk), useDefaultInternet: false);
        p.RunTick(); Assert.AreEqual(3.0, p.GatewayMs);
        p.Paused = true; Assert.IsTrue(double.IsNaN(p.GatewayMs));
        p.Stop(); p.Stop();
        Assert.IsFalse(p.Running);
    }

    [TestMethod]
    public void Real_icmp_echo_to_loopback_when_the_kernel_allows_ping_sockets()
    {
        using var e = new IcmpEcho();
        if (!e.Available) { Assert.Inconclusive("sem permissao de ping socket (net.ipv4.ping_group_range): " + e.Error); return; }
        float ms = e.Echo(IPAddress.Loopback, 1000);
        Assert.IsFalse(float.IsNaN(ms), "sem resposta do loopback");
        Assert.IsTrue(ms is >= 0 and < 500);
    }
}

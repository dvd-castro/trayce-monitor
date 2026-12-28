using Trayce.Core;

namespace Trayce.Core.Tests;

[TestClass]
public sealed class TempReaderTests
{
    private static string TempRoot()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"trayce-temp-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void Write(string root, string rel, string content)
    {
        string full = Path.Combine(root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    [TestMethod]
    public void Prefers_coretemp_package_over_acpitz_and_reads_nvme_composite()
    {
        string root = TempRoot();
        try
        {
            Write(root, "sys/class/hwmon/hwmon0/name", "acpitz\n");
            Write(root, "sys/class/hwmon/hwmon0/temp1_input", "56000\n");

            Write(root, "sys/class/hwmon/hwmon1/name", "coretemp\n");
            Write(root, "sys/class/hwmon/hwmon1/temp1_input", "62000\n");
            Write(root, "sys/class/hwmon/hwmon1/temp1_label", "Package id 0\n");
            Write(root, "sys/class/hwmon/hwmon1/temp2_input", "58000\n");
            Write(root, "sys/class/hwmon/hwmon1/temp2_label", "Core 0\n");

            Write(root, "sys/class/hwmon/hwmon2/name", "nvme\n");
            Write(root, "sys/class/hwmon/hwmon2/temp1_input", "39850\n");
            Write(root, "sys/class/hwmon/hwmon2/temp1_label", "Composite\n");

            var reader = new HwmonTempReader(new FsRoot(root));
            var t = reader.Read();
            Assert.IsTrue(reader.HasCpuTemp);
            Assert.IsTrue(reader.HasNvmeTemp);
            Assert.AreEqual(62.0, t.CpuTempC, 0.001);
            Assert.AreEqual(39.85, t.NvmeTempC, 0.001);
        }
        finally { Directory.Delete(root, true); }
    }

    [TestMethod]
    public void Falls_back_to_acpitz_when_no_cpu_driver_exists_and_ignores_zero()
    {
        string root = TempRoot();
        try
        {
            Write(root, "sys/class/hwmon/hwmon0/name", "acpitz\n");
            Write(root, "sys/class/hwmon/hwmon0/temp1_input", "0\n");
            Write(root, "sys/class/hwmon/hwmon0/temp2_input", "47000\n");

            var reader = new HwmonTempReader(new FsRoot(root));
            var t = reader.Read();
            Assert.AreEqual(47.0, t.CpuTempC, 0.001);
            Assert.IsTrue(double.IsNaN(t.NvmeTempC));
        }
        finally { Directory.Delete(root, true); }
    }

    [TestMethod]
    public void Presenter_shows_cpu_and_nvme_temps_only_outside_discreet_mode()
    {
        var snap = SystemSnapshot.Empty with
        {
            Cpu = 35, CpuTempC = 58.2, NvmeTempC = 41.0,
            MemPercent = 50, MemUsedGb = 8, MemTotalGb = 16,
            DiskReadBps = 2048, DiskWriteBps = 0,
        };
        var normal = new TrayPresenter().Build(snap, Mode.Live, new()).Menu;
        Assert.AreEqual("CPU: 35% · 58 °C", normal.First(e => e.Id == TrayPresenter.IdCpu).Label);
        StringAssert.EndsWith(normal.First(e => e.Id == TrayPresenter.IdDisk).Label, "· 41 °C");

        var discreet = new TrayPresenter().Build(snap, Mode.Live, new(Discreet: true));
        string all = string.Join("\n", discreet.Menu.Select(e => e.Label)) + "\n" + discreet.Title + "\n" + discreet.Label;
        Assert.IsFalse(all.Contains("°C"), all);
        Assert.IsFalse(all.Contains("58"), all);
        Assert.IsFalse(all.Contains("41"), all);
    }

    [TestMethod]
    public void Presenter_adds_fire_icon_when_cpu_gpu_above_80c_or_nvme_above_70c()
    {
        var warm = SystemSnapshot.Empty with { Cpu = 40, CpuTempC = 80.0, Gpu = 10, GpuTempC = 80.0, NvmeTempC = 70.0 };
        var warmContent = new TrayPresenter().Build(warm, Mode.Live, new());
        Assert.AreEqual("40%", warmContent.Label);
        Assert.AreEqual("CPU: 40% · 80 °C", warmContent.Menu.First(e => e.Id == TrayPresenter.IdCpu).Label);
        Assert.AreEqual("GPU: 10% · 80 °C", warmContent.Menu.First(e => e.Id == TrayPresenter.IdGpu).Label);

        var hotCpu = warm with { CpuTempC = 84.0 };
        var hotContent = new TrayPresenter().Build(hotCpu, Mode.Live, new());
        Assert.AreEqual("40% 🔥", hotContent.Label);
        Assert.AreEqual("CPU: 40% · 84 °C 🔥", hotContent.Menu.First(e => e.Id == TrayPresenter.IdCpu).Label);
        Assert.AreEqual("GPU: 10% · 80 °C", hotContent.Menu.First(e => e.Id == TrayPresenter.IdGpu).Label);

        var hotNvme = warm with { NvmeTempC = 71.0 };
        var nvmeContent = new TrayPresenter().Build(hotNvme, Mode.Live, new());
        Assert.AreEqual("40% 🔥", nvmeContent.Label);
        StringAssert.EndsWith(nvmeContent.Menu.First(e => e.Id == TrayPresenter.IdDisk).Label, "· 71 °C 🔥");

        var hotDiscreet = new TrayPresenter().Build(hotCpu, Mode.Live, new(Discreet: true));
        Assert.IsFalse(hotDiscreet.Label.Contains("🔥"));
    }
}

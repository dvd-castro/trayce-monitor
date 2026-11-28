using Trayce.Core;
using TrayceMonitor.Core;

namespace Trayce.Core.Tests;

[TestClass]
public sealed class PresenterTests
{
    private static SystemSnapshot Snap(double cpu = 34.2) => SystemSnapshot.Empty with
    {
        Cpu = cpu, MemPercent = 61, MemUsedGb = 14.6, MemTotalGb = 23.9, Gpu = double.NaN, GpuTempC = double.NaN,
        DiskReadBps = 1048576, DiskWriteBps = 0, NetRxBps = 20480, NetTxBps = 4096,
    };

    [TestMethod]
    public void Label_follows_the_ring_metric_and_the_states()
    {
        var p = new TrayPresenter();
        Assert.AreEqual("34%", p.Build(Snap(), Mode.Live, new()).Label);
        Assert.AreEqual("…", p.Build(Snap(), Mode.Collecting, new()).Label);
        Assert.AreEqual("Pausado", p.Build(Snap(), Mode.Paused, new()).Label);
        Assert.AreEqual("61%", p.Build(Snap(), Mode.Live, new(RingMetric.Memory)).Label);
    }

    [TestMethod]
    public void Ring_band_and_level_use_the_shared_core_with_hysteresis()
    {
        var p = new TrayPresenter();
        Assert.AreEqual(Band.Normal, p.Build(Snap(50), Mode.Live, new()).Band);
        Assert.AreEqual(Band.High, p.Build(Snap(72), Mode.Live, new()).Band);
        Assert.AreEqual(Band.High, p.Build(Snap(66), Mode.Live, new()).Band);   // histerese
        Assert.AreEqual(Band.Critical, p.Build(Snap(95), Mode.Live, new()).Band);
        var c = p.Build(Snap(double.NaN), Mode.Live, new());
        Assert.AreEqual(Band.NoData, c.Band); Assert.AreEqual(-1, c.RingLevel);
        Assert.AreEqual(Band.NoData, p.Build(Snap(10), Mode.Collecting, new()).Band);
    }

    [TestMethod]
    public void Menu_has_readings_first_then_actions_and_quit_last_and_everything_enabled()
    {
        var m = new TrayPresenter().Build(Snap(), Mode.Live, new()).Menu;
        Assert.AreEqual("CPU: 34%", m.First(e => e.Id == TrayPresenter.IdCpu).Label);
        StringAssert.Contains(m.First(e => e.Id == TrayPresenter.IdMem).Label, "14,6 / 23,9 GB");
        Assert.AreEqual("GPU: sem medição", m.First(e => e.Id == TrayPresenter.IdGpu).Label);
        Assert.IsTrue(m.Index().First(x => x.Item.Id == TrayPresenter.IdCpu).Index < m.Index().First(x => x.Item.Id == TrayPresenter.IdOpen).Index);
        Assert.AreEqual("quit", m[^1].ActionKey);
        Assert.IsTrue(m.All(e => e.Enabled));
        Assert.IsFalse(m.Any(e => e.Id == TrayPresenter.IdLat), "latencia desligada nao aparece");
        Assert.AreEqual(m.Count, m.Select(e => e.Id).Distinct().Count());
    }

    [TestMethod]
    public void Discreet_mode_hides_numbers_and_names_but_keeps_band_words()
    {
        var s = Snap(76) with { LatencyEnabled = true, GatewayMs = 1.2, InternetMs = 12, Gpu = 40, GpuTempC = 60 };
        var c = new TrayPresenter().Build(s, Mode.Live, new(Discreet: true));
        Assert.AreEqual("Alta", c.Label);
        string all = string.Join("\n", c.Menu.Select(e => e.Label)) + "\n" + c.Title + "\n" + c.Label;
        foreach (var bad in new[] { "%", "GB", "B/s", "KB", "MB", "°C", " ms", "76", "14,6", "enp", "wlp", "/" })
            Assert.IsFalse(all.Contains(bad), $"vazou '{bad}' no modo discreto:\n{all}");
        StringAssert.Contains(all, "CPU: Alta");
        StringAssert.Contains(all, "Memória: Normal");
    }

    [TestMethod]
    public void Normal_mode_shows_alta_and_critica_words_next_to_the_numbers()
    {
        var c = new TrayPresenter().Build(Snap(95), Mode.Live, new());
        Assert.AreEqual("CPU: 95% · Crítica", c.Menu.First(e => e.Id == TrayPresenter.IdCpu).Label);
        Assert.AreEqual("CPU crítica", c.Menu[0].Label);
        Assert.AreEqual("95% de uso", c.Menu[1].Label.Split(" · ")[0]);
    }

    [TestMethod]
    public void Latency_line_only_when_enabled_and_toggles_reflect_options()
    {
        var m = new TrayPresenter().Build(Snap() with { LatencyEnabled = true, GatewayMs = 0.7, InternetMs = double.NaN }, Mode.Live, new(Discreet: false, AutostartOn: true)).Menu;
        Assert.AreEqual("Latência: roteador <1 ms · internet —", m.First(e => e.Id == TrayPresenter.IdLat).Label);
        Assert.IsTrue(m.First(e => e.Id == TrayPresenter.IdAutostart).Checked);
        Assert.IsFalse(m.First(e => e.Id == TrayPresenter.IdDiscreet).Checked);
    }

    [TestMethod]
    public void Title_is_a_short_sentence_for_screen_readers()
    {
        var t = new TrayPresenter().Build(Snap(), Mode.Live, new()).Title;
        Assert.IsTrue(t.Length <= 125);
        StringAssert.StartsWith(t, "Trayce Monitor");
    }
}

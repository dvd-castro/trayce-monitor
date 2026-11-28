using System.Text.Json;
using Trayce.Core;
using TrayceMonitor.Core;

namespace Trayce.Core.Tests;

[TestClass]
public sealed class ContractTests
{
    private static string Vec(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "vectors", name));

    [TestMethod]
    [DataRow("snapshot-ok.json")]
    [DataRow("snapshot-collecting.json")]
    public void Vector_roundtrips_through_the_contract(string file)
    {
        string json = Vec(file);
        var s = SnapshotV1.TryParse(json);
        Assert.IsNotNull(s);
        using var expected = JsonDocument.Parse(json);
        using var actual = JsonDocument.Parse(s.ToJson());
        Assert.AreEqual(Canon(expected.RootElement), Canon(actual.RootElement));
    }

    private static string Canon(JsonElement e) => JsonSerializer.Serialize(e, new JsonSerializerOptions { WriteIndented = false });

    [TestMethod]
    public void Nan_becomes_null_and_back()
    {
        var snap = SystemSnapshot.Empty with { Cpu = 12.5, MemPercent = double.NaN };
        var v = SnapshotV1.From(snap, SnapshotState.Ok, 7, new DateTimeOffset(2026, 11, 28, 14, 0, 0, TimeSpan.Zero), 1000);
        string json = v.ToJson();
        StringAssert.Contains(json, "\"cpu\":12.5");
        StringAssert.Contains(json, "\"memPercent\":null");
        StringAssert.Contains(json, "\"ts\":\"2026-11-28T14:00:00Z\"");
        StringAssert.Contains(json, "\"state\":\"ok\"");
        var back = SnapshotV1.TryParse(json)!.ToSystem();
        Assert.AreEqual(12.5, back.Cpu);
        Assert.IsTrue(double.IsNaN(back.MemPercent));
    }

    [TestMethod]
    public void Contract_has_no_names_or_addresses()
    {
        string json = Vec("snapshot-ok.json").ToLowerInvariant();
        foreach (var bad in new[] { "iface", "interface", "mount", "volume", "hostname", "\"ip\"", "wlan", "eth0", "/dev/" })
            Assert.IsFalse(json.Contains(bad), bad);
    }

    [TestMethod]
    [DataRow(null)] [DataRow("")] [DataRow("{")] [DataRow("[]")] [DataRow("{\"schema\":2}")] [DataRow("{\"schema\":\"x\"}")]
    public void Bad_or_future_schema_is_null_and_never_throws(string? json) => Assert.IsNull(SnapshotV1.TryParse(json));

    [TestMethod]
    public void Band_vectors_agree_with_the_shared_core()
    {
        using var doc = JsonDocument.Parse(Vec("bands.json"));
        int n = 0;
        foreach (var c in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            double p = c.GetProperty("percent").ValueKind == JsonValueKind.Null ? double.NaN : c.GetProperty("percent").GetDouble();
            Assert.AreEqual(Enum.Parse<Band>(c.GetProperty("band").GetString()!), Bands.Of(p), $"band {p}");
            Assert.AreEqual(c.GetProperty("level").GetInt32(), Bands.RingLevel(p), $"level {p}");
            n++;
        }
        Assert.AreEqual(11, n);
    }

    [TestMethod]
    public void Backoff_matches_the_windows_rule()
    {
        var b = new Backoff();
        Assert.IsTrue(b.Due());
        b.Result(false);                         // 1 falha: espera 1 tick (2 s)
        Assert.IsFalse(b.Due()); Assert.IsTrue(b.Due());
        b.Result(false);                         // 2 falhas: 3 ticks
        Assert.IsFalse(b.Due()); Assert.IsFalse(b.Due()); Assert.IsFalse(b.Due()); Assert.IsTrue(b.Due());
        b.Result(false);                         // 3 falhas: teto de 8 ticks -> 7 pulos
        for (int i = 0; i < 7; i++) Assert.IsFalse(b.Due());
        Assert.IsTrue(b.Due());
        b.Result(true);
        Assert.IsTrue(b.Due());
    }

    [TestMethod]
    public void Shared_ring_rasterizer_compiles_and_renders_on_linux()
    {
        uint[] px = TrayceMonitor.RingIcon.Render(22, 12, Band.Normal, RingPalette.DarkBar);
        Assert.AreEqual(22 * 22, px.Length);
        Assert.IsTrue(px.Any(p => (p >> 24) != 0));
        Assert.IsTrue(TrayceMonitor.RingIcon.Render(22, 24, Band.Critical, RingPalette.DarkBar).Count(p => (p >> 24) == 0xFF) > 100);
    }
}

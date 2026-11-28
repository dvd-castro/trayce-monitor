using Tmds.DBus.Protocol;
using Trayce.Core;
using Trayce.Linux.Tray;
using TrayceMonitor.Core;

namespace Trayce.Linux.Tests;

/// <summary>Host SNI de mentira: nome org.kde.StatusNotifierWatcher, host registrado = true, anota os registros.</summary>
internal sealed class FakeWatcher : IPathMethodHandler
{
    public readonly List<string> Registered = new();
    public string Path => "/StatusNotifierWatcher";
    public bool HandlesChildPaths => false;
    public ValueTask HandleMethodAsync(MethodContext ctx)
    {
        string m = ctx.Request.MemberAsString ?? "";
        if (m == "Get") { var w = ctx.CreateReplyWriter("v"); w.WriteVariantBool(true); ctx.Reply(w.CreateMessage()); }
        else if (m == "RegisterStatusNotifierItem") { var r = ctx.Request.GetBodyReader(); Registered.Add(r.ReadString()); Names.ReplyEmpty(ctx); }
        else ctx.ReplyUnknownMethodError();
        return default;
    }
}

[TestClass]
public sealed class TrayIntegrationTests
{
    private static TrayContent Content(double cpu, bool latency = false, bool discreet = false)
    {
        var s = SystemSnapshot.Empty with { Cpu = cpu, MemPercent = 61, MemUsedGb = 14.6, MemTotalGb = 23.9, DiskReadBps = 0, DiskWriteBps = 0, NetRxBps = 10, NetTxBps = 10, LatencyEnabled = latency, GatewayMs = 1 };
        return new TrayPresenter().Build(s, Mode.Live, new(Discreet: discreet));
    }

    private static IReadOnlyList<Pixmap> Ring(int level, Band band) => [Pixmap.FromRing(16, level, band, RingPalette.DarkBar), Pixmap.FromRing(24, level, band, RingPalette.DarkBar)];

    private static async Task<T> WaitFor<T>(Func<T?> f, int ms = 8000) where T : class
    {
        for (int i = 0; i < ms / 50; i++) { var v = f(); if (v is not null) return v; await Task.Delay(50); }
        throw new TimeoutException("condicao nao atendida");
    }

    private static Task<Dictionary<string, VariantValue>> GetAll(DBusConnection c, string dest, string path, string iface)
    {
        var w = c.GetMessageWriter();
        w.WriteMethodCallHeader(dest, path, "org.freedesktop.DBus.Properties", "GetAll", "s"); w.WriteString(iface);
        return c.CallMethodAsync(w.CreateMessage(), (Message m, object? _) => m.GetBodyReader().ReadDictionaryOfStringToVariantValue(), null);
    }

    [TestMethod]
    public async Task Waits_for_the_host_then_registers_and_serves_valid_properties_and_menu()
    {
        using var bus = new PrivateBus();
        if (!bus.Available) { Assert.Inconclusive("sem dbus-daemon no PATH"); return; }
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var logs = new List<string>();
        using var tray = new TrayService(m => { lock (logs) logs.Add(m); }, bus.Address);
        Assert.IsTrue(await tray.ConnectAsync(cts.Token), "primeira instancia deve tomar o nome");
        tray.Update(Content(34), Ring(8, Band.Normal));
        var run = tray.SuperviseAsync(cts.Token);

        // 1) host AUSENTE: o app segue vivo e nao esta registrado
        await Task.Delay(2500);
        Assert.IsFalse(tray.Registered);
        Assert.IsFalse(run.IsCompleted, "o app nao pode sair por falta do host");
        lock (logs) Assert.IsTrue(logs.Any(l => l.Contains("host SNI ausente")));

        // 2) host APARECE depois: o app registra sozinho
        using var hostConn = new DBusConnection(bus.Address); await hostConn.ConnectAsync();
        var watcher = new FakeWatcher();
        hostConn.AddMethodHandler(watcher);
        await hostConn.RequestNameAsync("org.kde.StatusNotifierWatcher", RequestNameOptions.Default);
        string item = await WaitFor(() => watcher.Registered.FirstOrDefault());
        StringAssert.StartsWith(item, "org.kde.StatusNotifierItem-");
        Assert.IsTrue(tray.Registered);

        // 3) o que o host le: propriedades do SNI (mesma chamada que o GNOME faz)
        var props = await GetAll(hostConn, item, "/StatusNotifierItem", "org.kde.StatusNotifierItem");
        Assert.AreEqual("ApplicationStatus", props["Category"].GetString());
        Assert.AreEqual("Active", props["Status"].GetString());
        Assert.IsTrue(props["ItemIsMenu"].GetBool());
        Assert.AreEqual("/MenuBar", props["Menu"].GetObjectPathAsString());
        Assert.AreEqual("34%", props["XAyatanaLabel"].GetString());
        var pm = props["IconPixmap"];
        Assert.AreEqual(2, pm.Count);
        Assert.AreEqual(16, pm.GetItem(0).GetItem(0).GetInt32());
        Assert.AreEqual(16 * 16 * 4, pm.GetItem(0).GetItem(2).Count);

        // 4) menu: layout com as leituras no topo e "Sair" no fim
        var w = hostConn.GetMessageWriter();
        w.WriteMethodCallHeader(item, "/MenuBar", "com.canonical.dbusmenu", "GetLayout", "iias");
        w.WriteInt32(0); w.WriteInt32(-1); var a = w.WriteArrayStart(DBusType.String); w.WriteArrayEnd(a);
        var labels = await hostConn.CallMethodAsync(w.CreateMessage(), (Message m, object? _) =>
        {
            var r = m.GetBodyReader(); r.ReadUInt32(); r.AlignStruct(); r.ReadInt32(); r.ReadDictionaryOfStringToVariantValue();
            var kids = r.ReadArrayOfVariantValue();
            return kids.Select(k => k.GetItem(1).GetDictionary<string, VariantValue>().TryGetValue("label", out var l) ? l.GetString() : "--").ToList();
        }, null);
        Assert.AreEqual("Tudo normal", labels[0]);
        Assert.AreEqual("CPU: 34%", labels[2]);
        Assert.AreEqual("Sair do Trayce Monitor", labels[^1]);

        // 5) mudanca de estado: o host recebe o sinal do rotulo
        string? sigLabel = null;
        using var sub = await hostConn.WatchSignalAsync(item, "/StatusNotifierItem", "org.kde.StatusNotifierItem", "XAyatanaNewLabel",
            (Message m, object? _) => m.GetBodyReader().ReadString(), (Exception? ex, string l) => { if (ex is null) sigLabel = l; }, null, true, ObserverFlags.None);
        tray.Update(Content(95), Ring(23, Band.Critical));
        Assert.AreEqual("95%", await WaitFor(() => sigLabel));
        var props2 = await GetAll(hostConn, item, "/StatusNotifierItem", "org.kde.StatusNotifierItem");
        Assert.AreEqual("95%", props2["XAyatanaLabel"].GetString());

        // 6) clique em "Sair" chega ao app
        string? action = null; tray.MenuAction += k => action = k;
        var ev = hostConn.GetMessageWriter();
        ev.WriteMethodCallHeader(item, "/MenuBar", "com.canonical.dbusmenu", "Event", "isvu");
        ev.WriteInt32(TrayPresenter.IdQuit); ev.WriteString("clicked"); ev.WriteVariantInt32(0); ev.WriteUInt32(0);
        await hostConn.CallMethodAsync(ev.CreateMessage());
        Assert.AreEqual("quit", await WaitFor(() => action));

        // 7) o host SOME e VOLTA (ex.: extensao recarregada): o app registra de novo
        await hostConn.ReleaseNameAsync("org.kde.StatusNotifierWatcher");
        await Task.Delay(500);
        watcher.Registered.Clear();
        using var host2 = new DBusConnection(bus.Address); await host2.ConnectAsync();
        var watcher2 = new FakeWatcher(); host2.AddMethodHandler(watcher2);
        await host2.RequestNameAsync("org.kde.StatusNotifierWatcher", RequestNameOptions.Default);
        await WaitFor(() => watcher2.Registered.FirstOrDefault(), 15000);

        // 8) segunda instancia: nao toma o nome e sai sem erro
        using var second = new TrayService(_ => { }, bus.Address);
        Assert.IsFalse(await second.ConnectAsync(cts.Token), "segunda instancia deve ver que ja existe uma");

        cts.Cancel();
        await run;
    }

    [TestMethod]
    public async Task Missing_bus_is_retried_with_backoff_and_never_throws_until_cancelled()
    {
        var logs = new List<string>();
        using var tray = new TrayService(m => { lock (logs) logs.Add(m); }, "unix:path=/tmp/trayce-nao-existe-" + Guid.NewGuid().ToString("N")[..8]);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        var task = tray.ConnectAsync(cts.Token);
        await Assert.ThrowsAsync<OperationCanceledException>(() => task);
        lock (logs) { Assert.IsTrue(logs.Count is >= 2 and <= 4, $"tentativas: {logs.Count}"); StringAssert.Contains(logs[0], "em 1 s"); StringAssert.Contains(logs[1], "em 2 s"); }
    }
}

[TestClass]
public sealed class SingleInstanceLeakTests
{
    [TestMethod]
    public async Task Failure_after_taking_the_instance_name_releases_it_and_the_retry_wins_instead_of_saying_already_running()
    {
        using var bus = new PrivateBus();
        if (!bus.Available) { Assert.Inconclusive("sem dbus-daemon no PATH"); return; }
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var logs = new List<string>();
        using var tray = new TrayService(m => { lock (logs) logs.Add(m); }, bus.Address);
        int calls = 0;
        tray.AfterNameAcquired = () => { if (++calls == 1) throw new IOException("falha simulada depois de tomar o nome"); };
        // antes da correcao: a conexao da 1a tentativa vazava o nome e a 2a tentativa devolvia false ("ja esta rodando")
        Assert.IsTrue(await tray.ConnectAsync(cts.Token), "a nova tentativa deve tomar o nome, nao concluir que ja ha outra instancia");
        Assert.AreEqual(2, calls);
        lock (logs) Assert.IsTrue(logs.Any(l => l.Contains("nova tentativa")));
        // e o nome continua unico: uma segunda instancia de verdade ainda e barrada
        using var second = new TrayService(_ => { }, bus.Address);
        Assert.IsFalse(await second.ConnectAsync(cts.Token));
    }
}

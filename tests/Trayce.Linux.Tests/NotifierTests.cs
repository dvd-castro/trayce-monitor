using Tmds.DBus.Protocol;
using Trayce.Core;
using Trayce.Linux.Alerts;

namespace Trayce.Linux.Tests;

/// <summary>Servico org.freedesktop.Notifications de mentira: grava o Notify e devolve o id 7.</summary>
internal sealed class FakeNotifications : IPathMethodHandler
{
    public string? Summary, Body; public string[] Actions = []; public string? Hints; public uint ReplacesId = 99;
    public string Path => "/org/freedesktop/Notifications";
    public bool HandlesChildPaths => false;
    public ValueTask HandleMethodAsync(MethodContext ctx)
    {
        if (ctx.Request.MemberAsString == "Notify")
        {
            var r = ctx.Request.GetBodyReader();
            r.ReadString(); ReplacesId = r.ReadUInt32(); r.ReadString(); Summary = r.ReadString(); Body = r.ReadString(); Actions = r.ReadArrayOfString();
            Hints = string.Join(",", r.ReadDictionaryOfStringToVariantValue().Keys.Order());
            var w = ctx.CreateReplyWriter("u"); w.WriteUInt32(7); ctx.Reply(w.CreateMessage());
        }
        else ctx.ReplyUnknownMethodError();
        return default;
    }
}

[TestClass]
public sealed class NotifierTests
{
    [TestMethod]
    public async Task Sends_notify_with_actions_and_forwards_the_clicked_action()
    {
        using var bus = new PrivateBus();
        if (!bus.Available) { Assert.Inconclusive("sem dbus-daemon no PATH"); return; }
        using var srv = new DBusConnection(bus.Address); await srv.ConnectAsync();
        var fake = new FakeNotifications(); srv.AddMethodHandler(fake);
        await srv.RequestNameAsync("org.freedesktop.Notifications", RequestNameOptions.None);

        using var n = new Notifier(_ => { }, bus.Address);
        string? got = null; n.Action += k => got = k;
        await n.SendAsync(new AlertMessage("GPU quente", "92 °C · limite 90 °C"));
        Assert.AreEqual("GPU quente", fake.Summary);
        Assert.AreEqual("92 °C · limite 90 °C", fake.Body);
        CollectionAssert.AreEqual(new[] { "open", "Abrir", "silence", "Silenciar por 1 hora" }, fake.Actions);
        Assert.AreEqual("desktop-entry,urgency", fake.Hints);

        var w = srv.GetMessageWriter();
        w.WriteSignalHeader(null, "/org/freedesktop/Notifications", "org.freedesktop.Notifications", "ActionInvoked", "us");
        w.WriteUInt32(7); w.WriteString("silence");
        srv.TrySendMessage(w.CreateMessage());
        for (int i = 0; i < 100 && got is null; i++) await Task.Delay(50);
        Assert.AreEqual("silence", got);

        await n.SendAsync(new AlertMessage("GPU quente", "93 °C"));
        Assert.AreEqual(7u, fake.ReplacesId, "o segundo aviso substitui o primeiro");
    }

    [TestMethod]
    public async Task Missing_notification_service_is_logged_and_never_throws()
    {
        var logs = new List<string>();
        using var n = new Notifier(m => logs.Add(m), "unix:path=/tmp/trayce-nao-existe-" + Guid.NewGuid().ToString("N")[..8]);
        await n.SendAsync(new AlertMessage("x", "y"));
        Assert.AreEqual(1, logs.Count);
    }
}

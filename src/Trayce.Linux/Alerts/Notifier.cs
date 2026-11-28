using Tmds.DBus.Protocol;
using Trayce.Core;

namespace Trayce.Linux.Alerts;

/// <summary>
/// Notificacao do sistema (org.freedesktop.Notifications) com os botoes "Abrir" e "Silenciar por 1 hora". Usa conexao
/// propria, aberta na primeira vez que precisa, e a refaz se cair. Qualquer falha so vai para o log: alerta nunca derruba o app.
/// </summary>
internal sealed class Notifier : IDisposable
{
    private const string Dest = "org.freedesktop.Notifications", Path = "/org/freedesktop/Notifications";
    private readonly string? _address;
    private readonly Action<string> _log;
    private DBusConnection? _conn;
    private IDisposable? _sub;
    private uint _lastId;

    public event Action<string>? Action; // "open" ou "silence"

    public Notifier(Action<string> log, string? address = null) { _log = log; _address = address; }

    public async Task SendAsync(AlertMessage m)
    {
        try
        {
            var conn = await ConnectAsync();
            var w = conn.GetMessageWriter();
            w.WriteMethodCallHeader(Dest, Path, Dest, "Notify", "susssasa{sv}i");
            w.WriteString("Trayce Monitor");
            w.WriteUInt32(_lastId);                       // substitui o aviso anterior em vez de empilhar
            w.WriteString("");                            // icone: o do .desktop, via desktop-entry
            w.WriteString(m.Title); w.WriteString(m.Body);
            w.WriteArray(new[] { "open", "Abrir", "silence", "Silenciar por 1 hora" });
            var d = w.WriteDictionaryStart();
            w.WriteDictionaryEntryStart(); w.WriteString("desktop-entry"); w.WriteVariantString("trayce-monitor");
            w.WriteDictionaryEntryStart(); w.WriteString("urgency"); w.WriteVariantByte(2);
            w.WriteDictionaryEnd(d);
            w.WriteInt32(-1);
            _lastId = await conn.CallMethodAsync(w.CreateMessage(), (Message r, object? _) => r.GetBodyReader().ReadUInt32(), null);
        }
        catch (Exception e) when (e is DBusExceptionBase or IOException or System.Net.Sockets.SocketException or ObjectDisposedException)
        {
            _log($"notificacao nao enviada ({e.GetType().Name})");
            Reset();
        }
    }

    private async Task<DBusConnection> ConnectAsync()
    {
        if (_conn is not null) return _conn;
        var c = new DBusConnection(_address ?? DBusAddress.Session ?? throw new InvalidOperationException("sem barramento de sessao"));
        await c.ConnectAsync();
        _sub = await c.WatchSignalAsync(Dest, Path, Dest, "ActionInvoked",
            (Message m, object? _) => { var r = m.GetBodyReader(); uint id = r.ReadUInt32(); return (id, key: r.ReadString()); },
            (Notification<(uint id, string key)> n) => { if (n.HasValue && n.Value.id == _lastId) Action?.Invoke(n.Value.key); }, ObserverFlags.None, true, null);
        _conn = c;
        return c;
    }

    private void Reset() { _sub?.Dispose(); _sub = null; _conn?.Dispose(); _conn = null; }
    public void Dispose() => Reset();
}

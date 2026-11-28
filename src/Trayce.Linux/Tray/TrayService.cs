using Tmds.DBus.Protocol;
using Trayce.Core;

namespace Trayce.Linux.Tray;

/// <summary>
/// Indicador (StatusNotifierItem + DBusMenu) no barramento de sessao. Robusto para o inicio da sessao: o GNOME pode
/// subir o app antes de o host (extensao AppIndicator) existir; o app espera com recuo (1, 2, 4... ate 30 s, sem
/// laco apertado), registra quando o host aparece e registra de novo se o host reiniciar. Nunca sai por causa disso.
/// Instancia unica: o nome io.github.dvd_castro.TrayceMonitor so pode ter um dono.
/// </summary>
internal sealed class TrayService : IDisposable
{
    public const string AppBusName = "io.github.dvd_castro.TrayceMonitor";
    private readonly TrayState _state = new();
    private readonly Action<string> _log;
    private readonly string? _address;
    private DBusConnection? _conn;
    private string? _itemName;
    private volatile bool _registered;

    public event Action<string>? MenuAction;

    /// <summary>Ponto de teste: chamado logo depois de tomar o nome da instancia unica (pode lancar para simular falha).</summary>
    internal Action? AfterNameAcquired { get; set; }

    /// <summary>true depois que o host SNI aceitou o registro (e enquanto continuar valido).</summary>
    public bool Registered => _registered;

    public TrayService(Action<string> log, string? address = null) { _log = log; _address = address; }

    /// <summary>
    /// Conecta ao barramento (com recuo se ele ainda nao existe), publica os objetos e toma o nome da instancia unica.
    /// false = ja ha outra instancia rodando.
    /// </summary>
    public async Task<bool> ConnectAsync(CancellationToken ct)
    {
        int delay = 1;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            DBusConnection? conn = null;
            try
            {
                conn = new DBusConnection(_address ?? DBusAddress.Session ?? throw new InvalidOperationException("sem DBUS_SESSION_BUS_ADDRESS"));
                await conn.ConnectAsync();
                if (!await conn.TryRequestNameAsync(AppBusName, RequestNameOptions.None)) { conn.Dispose(); return false; }
                // Daqui em diante a conexao SEGURA o nome da instancia unica: qualquer falha precisa solta-la, senao a
                // proxima tentativa veria o nome ocupado por nos mesmos e sairia dizendo "ja esta rodando".
                AfterNameAcquired?.Invoke();
                _itemName = $"org.kde.StatusNotifierItem-{Environment.ProcessId}-1";
                conn.AddMethodHandler(new ItemHandler(_state, "Trayce Monitor"));
                conn.AddMethodHandler(new MenuHandler(_state, k => MenuAction?.Invoke(k)));
                await conn.RequestNameAsync(_itemName, RequestNameOptions.None);
                _conn = conn;
                return true;
            }
            catch (Exception e) when (e is DBusExceptionBase or IOException or InvalidOperationException or System.Net.Sockets.SocketException)
            {
                conn?.Dispose(); // solta o nome da instancia unica e qualquer socket aberto
                _log($"barramento indisponivel ({e.GetType().Name}); nova tentativa em {delay} s");
                await Task.Delay(TimeSpan.FromSeconds(delay), ct);
                delay = Math.Min(delay * 2, 30);
            }
        }
    }

    /// <summary>Supervisiona o registro no host ate cancelar. Se o barramento cair, reconecta.</summary>
    public async Task SuperviseAsync(CancellationToken ct)
    {
        string? registeredOwner = null;
        int delay = 1, absent = 1;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var conn = _conn ?? throw new IOException("sem conexao");
                string? owner = await NameOwnerAsync(conn, Names.WatcherName);
                bool host = owner is not null && await HostRegisteredAsync(conn);
                if (owner is not null && host)
                {
                    if (owner != registeredOwner)
                    {
                        await RegisterAsync(conn);
                        registeredOwner = owner; _registered = true;
                        _log("indicador registrado no host SNI");
                    }
                    delay = 5; absent = 1; // regime: so confere se o host trocou
                }
                else
                {
                    if (registeredOwner is not null || _registered) _log("host SNI sumiu; esperando");
                    registeredOwner = null; _registered = false;
                    delay = absent; absent = Math.Min(absent * 2, 30);
                    _log($"host SNI ausente; nova tentativa em {delay} s");
                }
            }
            catch (Exception e) when (e is DBusExceptionBase or IOException or ObjectDisposedException or System.Net.Sockets.SocketException)
            {
                _registered = false; registeredOwner = null; absent = 1;
                _log($"erro no barramento ({e.GetType().Name}: {e.Message} | {e.InnerException?.GetType().Name}: {e.InnerException?.Message}); reconectando em 2 s");
                _conn?.Dispose(); _conn = null;
                try { await Task.Delay(2000, ct); if (!await ConnectAsync(ct)) return; } catch (OperationCanceledException) { return; }
                continue;
            }
            try { await Task.Delay(TimeSpan.FromSeconds(delay), ct); } catch (OperationCanceledException) { }
        }
    }

    private static async Task<string?> NameOwnerAsync(DBusConnection c, string name)
    {
        var w = c.GetMessageWriter();
        w.WriteMethodCallHeader("org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus", "GetNameOwner", "s");
        w.WriteString(name);
        try { return await c.CallMethodAsync(w.CreateMessage(), (Message m, object? _) => m.GetBodyReader().ReadString(), null); }
        catch (DBusErrorReplyException) { return null; } // NameHasNoOwner
    }

    private static async Task<bool> HostRegisteredAsync(DBusConnection c)
    {
        var w = c.GetMessageWriter();
        w.WriteMethodCallHeader(Names.WatcherName, Names.WatcherPath, Names.PropsIface, "Get", "ss");
        w.WriteString(Names.WatcherName); w.WriteString("IsStatusNotifierHostRegistered");
        try { return await c.CallMethodAsync(w.CreateMessage(), (Message m, object? _) => m.GetBodyReader().ReadVariantValue().GetBool(), null); }
        catch (DBusErrorReplyException) { return false; }
    }

    private async Task RegisterAsync(DBusConnection c)
    {
        var w = c.GetMessageWriter();
        w.WriteMethodCallHeader(Names.WatcherName, Names.WatcherPath, Names.WatcherName, "RegisterStatusNotifierItem", "s");
        w.WriteString(_itemName!);
        await c.CallMethodAsync(w.CreateMessage());
    }

    /// <summary>Publica anel, rotulo e menu; emite so os sinais do que mudou. Pode ser chamado de qualquer thread.</summary>
    public void Update(TrayContent content, IReadOnlyList<Pixmap>? newPixmaps)
    {
        var ch = _state.Apply(newPixmaps, content.Label, content.Title, content.Menu);
        var conn = _conn;
        if (conn is null) return;
        try
        {
            if (ch.Icon) Signal(conn, Names.ItemPath, Names.SniIface, "NewIcon", null, null);
            if (ch.Label) Signal(conn, Names.ItemPath, Names.SniIface, "XAyatanaNewLabel", "ss", (ref MessageWriter w) => { w.WriteString(content.Label); w.WriteString("100%"); });
            if (ch.Title) { Signal(conn, Names.ItemPath, Names.SniIface, "NewToolTip", null, null); Signal(conn, Names.ItemPath, Names.SniIface, "NewTitle", null, null); }
            if (ch.Layout) Signal(conn, Names.MenuPath, Names.MenuIface, "LayoutUpdated", "ui", (ref MessageWriter w) => { w.WriteUInt32(_state.MenuRevision); w.WriteInt32(0); });
            else if (ch.ChangedItems.Count > 0)
                Signal(conn, Names.MenuPath, Names.MenuIface, "ItemsPropertiesUpdated", "a(ia{sv})a(ias)", (ref MessageWriter w) =>
                {
                    var a = w.WriteArrayStart(DBusType.Struct);
                    foreach (var e in ch.ChangedItems) { w.WriteStructureStart(); w.WriteInt32(e.Id); Wire.MenuProps(ref w, e, false); }
                    w.WriteArrayEnd(a);
                    var b = w.WriteArrayStart(DBusType.Struct); w.WriteArrayEnd(b);
                });
        }
        catch (Exception e) when (e is DBusExceptionBase or ObjectDisposedException or IOException) { _log($"sinal nao enviado ({e.GetType().Name})"); }
    }

    private delegate void WriteBody(ref MessageWriter w);

    private static void Signal(DBusConnection c, string path, string iface, string member, string? sig, WriteBody? body)
    {
        var w = c.GetMessageWriter();
        w.WriteSignalHeader(null, path, iface, member, sig);
        if (body is not null) body(ref w);
        c.TrySendMessage(w.CreateMessage());
    }

    public void Dispose() { _registered = false; _conn?.Dispose(); _conn = null; }
}

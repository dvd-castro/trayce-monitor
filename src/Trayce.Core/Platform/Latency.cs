using System.Net;
using System.Net.Sockets;

namespace Trayce.Core;

/// <summary>Um eco ICMP. Devolve o RTT em ms, ou NaN em falha ou timeout.</summary>
public interface IEcho : IDisposable
{
    float Echo(IPAddress dest, int timeoutMs);
}

/// <summary>
/// ICMP sem root: socket SOCK_DGRAM + IPPROTO_ICMP ("ping socket"), liberado pelo kernel a quem esta em
/// net.ipv4.ping_group_range. Payload fixo de 32 B. Sem permissao = o construtor nao lanca; o eco devolve NaN.
/// </summary>
public sealed class IcmpEcho : IEcho
{
    public const int PayloadBytes = 32;
    private Socket? _socket;
    private ushort _seq;
    public string? Error { get; }

    public IcmpEcho()
    {
        try { _socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Icmp); }
        catch (SocketException e) { Error = e.Message; }
    }

    public bool Available => _socket != null;

    public float Echo(IPAddress dest, int timeoutMs)
    {
        if (_socket is null) return float.NaN;
        ushort seq = ++_seq;
        var pkt = new byte[8 + PayloadBytes];
        pkt[0] = 8; pkt[1] = 0;                       // echo request
        pkt[6] = (byte)(seq >> 8); pkt[7] = (byte)seq; // o kernel preenche o identificador
        for (int i = 8; i < pkt.Length; i++) pkt[i] = 0x54;
        ushort ck = Checksum(pkt); pkt[2] = (byte)(ck >> 8); pkt[3] = (byte)ck;
        try
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            _socket.SendTo(pkt, new IPEndPoint(dest, 0));
            var buf = new byte[256];
            while (true)
            {
                double left = timeoutMs - System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
                if (left <= 0 || !_socket.Poll((int)Math.Min(left * 1000, int.MaxValue), SelectMode.SelectRead)) return float.NaN;
                EndPoint from = new IPEndPoint(IPAddress.Any, 0);
                int n = _socket.ReceiveFrom(buf, ref from);
                if (n >= 8 && buf[0] == 0 && buf[1] == 0 && ((buf[6] << 8) | buf[7]) == seq && Equals(((IPEndPoint)from).Address, dest))
                    return (float)System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            }
        }
        catch (SocketException) { return float.NaN; }
        catch (ObjectDisposedException) { return float.NaN; }
    }

    private static ushort Checksum(byte[] d)
    {
        uint sum = 0;
        for (int i = 0; i + 1 < d.Length; i += 2) sum += (uint)((d[i] << 8) | d[i + 1]);
        while ((sum >> 16) != 0) sum = (sum & 0xFFFF) + (sum >> 16);
        return (ushort)~sum;
    }

    public void Dispose() { _socket?.Dispose(); _socket = null; }
}

/// <summary>
/// Latencia: a cada 2 s mede a internet (padrao 1.1.1.1) e o gateway padrao (/proc/net/route), um alvo por vez,
/// timeout de 1 s; em falha cada alvo recua com o <see cref="Backoff"/> (2, 4, 8, 16 s). Pausa com a sessao bloqueada.
/// Desligada por padrao: so roda depois de <see cref="Start"/>.
/// </summary>
public sealed class LatencyProbe : IDisposable
{
    public const int IntervalMs = 2000, TimeoutMs = 1000;
    private readonly IEcho _echo;
    private readonly FsRoot _fs;
    private readonly IPAddress? _internetTarget;
    private readonly Backoff _internet = new(), _gateway = new();
    private volatile float _internetMs = float.NaN, _gatewayMs = float.NaN;
    private volatile bool _stop, _paused;
    private IPAddress? _gw;
    private int _tick;
    private Thread? _thread;
    private readonly AutoResetEvent _wake = new(false);

    public double InternetMs => _internetMs;
    public double GatewayMs => _gatewayMs;
    public bool Running => _thread != null;
    /// <summary>Tipo da ultima excecao inesperada do laco (so diagnostico).</summary>
    public string? LastError { get; private set; }
    public string? GatewayAddress => _gw?.ToString();

    /// <param name="internetTarget">Alvo "internet"; null = so o gateway (testes locais).</param>
    public LatencyProbe(IEcho echo, FsRoot? fs = null, IPAddress? internetTarget = null, bool useDefaultInternet = true)
    {
        _echo = echo; _fs = fs ?? new FsRoot();
        _internetTarget = internetTarget ?? (useDefaultInternet ? IPAddress.Parse("1.1.1.1") : null);
    }

    public bool Paused
    {
        get => _paused;
        set { _paused = value; if (value) _internetMs = _gatewayMs = float.NaN; else _wake.Set(); }
    }

    public void Start()
    {
        if (_thread != null) return;
        _stop = false;
        _thread = new Thread(Loop) { IsBackground = true, Name = "latencia", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    public void Stop()
    {
        if (_thread == null) return;
        _stop = true; _wake.Set(); _thread.Join(3000); _thread = null;
        _internetMs = _gatewayMs = float.NaN;
    }

    /// <summary>Uma rodada da politica (sem espera). Publica para os testes e usada pelo laco.</summary>
    public void RunTick()
    {
        if (_tick % 15 == 0 || _gw is null)
            _gw = _fs.Read("proc/net/route") is { } r && ProcParsers.DefaultGateway(r) is { } g ? IPAddress.Parse(ProcParsers.Ipv4(g)) : null;
        if (_internetTarget is not null && _internet.Due())
        {
            float ms = _echo.Echo(_internetTarget, TimeoutMs); _internetMs = ms; _internet.Result(!float.IsNaN(ms));
        }
        if (_gw is null) _gatewayMs = float.NaN;
        else if (_gateway.Due())
        {
            float ms = _echo.Echo(_gw, TimeoutMs); _gatewayMs = ms; _gateway.Result(!float.IsNaN(ms));
            if (float.IsNaN(ms)) _gw = null; // refaz a leitura da rota no proximo tick
        }
        _tick++;
    }

    private void Loop()
    {
        while (!_stop)
        {
            if (_paused) { _wake.WaitOne(); continue; }
            try { RunTick(); }
            catch (Exception e) when (e is not OutOfMemoryException) { _internetMs = _gatewayMs = float.NaN; LastError = e.GetType().Name; } // laco de fundo nunca derruba o processo
            _wake.WaitOne(IntervalMs);
        }
    }

    public void Dispose() { Stop(); _wake.Dispose(); _echo.Dispose(); }
}

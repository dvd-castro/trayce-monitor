using System.Diagnostics;

namespace Trayce.Linux.Tests;

/// <summary>dbus-daemon de sessao privado (socket curto em /tmp, o limite de caminho do AF_UNIX e ~107 bytes).</summary>
internal sealed class PrivateBus : IDisposable
{
    private readonly Process? _daemon;
    private readonly string _dir;
    public string Address { get; } = "";
    public bool Available => _daemon is not null;

    public PrivateBus()
    {
        _dir = Path.Combine(Path.GetTempPath(), "tb" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(_dir);
        string sock = Path.Combine(_dir, "s");
        string conf = Path.Combine(_dir, "bus.conf");
        File.WriteAllText(conf, $"""
<!DOCTYPE busconfig PUBLIC "-//freedesktop//DTD D-Bus Bus Configuration 1.0//EN" "http://www.freedesktop.org/standards/dbus/1.0/busconfig.dtd">
<busconfig><type>session</type><listen>unix:path={sock}</listen><auth>EXTERNAL</auth>
<policy context="default"><allow send_destination="*" eavesdrop="true"/><allow eavesdrop="true"/><allow own="*"/></policy></busconfig>
""");
        try
        {
            var psi = new ProcessStartInfo("dbus-daemon", $"--config-file={conf} --nofork") { RedirectStandardError = true, RedirectStandardOutput = true };
            _daemon = Process.Start(psi);
            for (int i = 0; i < 100 && !File.Exists(sock); i++) Thread.Sleep(50);
            if (!File.Exists(sock)) { _daemon?.Kill(); _daemon = null; return; }
            Address = $"unix:path={sock}";
        }
        catch (System.ComponentModel.Win32Exception) { _daemon = null; }
    }

    public void Dispose()
    {
        try { _daemon?.Kill(); _daemon?.WaitForExit(2000); } catch (InvalidOperationException) { }
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }
}

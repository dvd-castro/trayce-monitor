using System.Diagnostics;
using System.Runtime.InteropServices;
using Trayce.Core;
using Trayce.Linux.Alerts;
using Trayce.Linux.Tray;
using TrayceMonitor.Core;

namespace Trayce.Linux;

/// <summary>
/// Indicador na bandeja: amostrador, anel, menu, configuracao em JSON e autostart. Processo leve (sem GTK):
/// o painel abre em outro processo (--panel) e conversa com este so pelo settings.json.
/// </summary>
internal sealed class App
{
    private static readonly int[] IconSizes = [16, 24, 32, 48];
    private readonly Action<string> _log;
    private readonly TrayPresenter _presenter = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly string _settingsPath = XdgPaths.SettingsFile();
    private readonly Autostart _autostart;
    private LinuxSettings _s;
    private DateTime _stamp;
    private volatile bool _paused;
    private LatencyProbe? _latency;
    private AntigravityProbe? _antigravity;
    private ExtraAiQuotaProbe? _extraAi;
    private (int Level, Band Band, Mode Mode, bool Light) _drawn = (-99, Band.NoData, Mode.Collecting, false);
    private Process? _panel;
    private readonly AlertTracker _alerts = new();
    private Notifier? _notifier;

    public App(Action<string> log)
    {
        _log = log;
        _autostart = new Autostart(XdgPaths.AutostartDir(), Autostart.ExecLineFor(Environment.ProcessPath, Environment.GetCommandLineArgs().FirstOrDefault()));
        _s = LinuxSettings.Load(_settingsPath);
        _s.StartWithSystem = _autostart.IsEnabled();   // na partida o arquivo .desktop e a verdade
        _stamp = Stamp();
    }

    public void Quit() => _cts.Cancel();

    private PresenterOptions Opts => new(_s.RingMetric, _s.Discreet, _s.StartWithSystem);

    public async Task<int> RunAsync(string? busAddress = null)
    {
        var ct = _cts.Token;
        using var tray = new TrayService(_log, busAddress);
        using var sig1 = PosixSignalRegistration.Create(PosixSignal.SIGTERM, _ => Quit());
        using var sig2 = PosixSignalRegistration.Create(PosixSignal.SIGINT, c => { c.Cancel = true; Quit(); });
        try
        {
            if (!await tray.ConnectAsync(ct)) { _log("o Trayce Monitor ja esta rodando; saindo"); return 0; }
        }
        catch (OperationCanceledException) { return 0; }
        tray.MenuAction += k => OnMenu(k);
        _notifier = new Notifier(_log, busAddress);
        _notifier.Action += k => { if (k == "open") OpenPanel(); else if (k == "silence") { _alerts.Silence(DateTimeOffset.UtcNow); _log("alerta silenciado por 1 hora"); } };

        using var gpu = GpuProbe.Default();
        _antigravity = new AntigravityProbe();
        _antigravity.Start();
        _extraAi = new ExtraAiQuotaProbe();
        _extraAi.Start();
        ApplyLatency();
        var sampler = new LinuxSampler(gpu: gpu, latency: _latency, antigravity: _antigravity, extraAi: _extraAi);
        var supervise = tray.SuperviseAsync(ct);
        Publish(tray, sampler.Sample(), Mode.Collecting);
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(_s.IntervalMs));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                if (ReloadIfChanged()) { timer.Period = TimeSpan.FromMilliseconds(_s.IntervalMs); ApplyLatency(); }
                Publish(tray, sampler.Sample(), _paused ? Mode.Paused : Mode.Live);
            }
        }
        catch (OperationCanceledException) { }
        _latency?.Dispose(); _antigravity?.Dispose(); _extraAi?.Dispose(); _notifier?.Dispose();
        await supervise;
        return 0;
    }

    private DateTime Stamp() => File.Exists(_settingsPath) ? File.GetLastWriteTimeUtc(_settingsPath) : DateTime.MinValue;

    /// <summary>O painel grava o settings.json; aqui a mudanca e aplicada (e o autostart acompanha o pedido).</summary>
    private bool ReloadIfChanged()
    {
        var st = Stamp();
        if (st == _stamp) return false;
        _stamp = st;
        var n = LinuxSettings.Load(_settingsPath);
        if (n.StartWithSystem != _autostart.IsEnabled()) { try { _autostart.Set(n.StartWithSystem); } catch (IOException e) { _log($"autostart: {e.Message}"); } }
        _s = n;
        _log("configuracao recarregada");
        return true;
    }

    private void ApplyLatency()
    {
        if (_s.LatencyEnabled && _latency is null)
        {
            _latency = new LatencyProbe(new IcmpEcho());
            _latency.Paused = _paused;
            _latency.Start();
        }
        else if (!_s.LatencyEnabled && _latency is not null) { _latency.Dispose(); _latency = null; }
    }

    private void Save()
    {
        try { _s.Save(_settingsPath); _stamp = Stamp(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _log($"nao foi possivel gravar a configuracao: {e.Message}"); }
    }

    private void OnMenu(string key)
    {
        switch (key)
        {
            case "quit": Quit(); break;
            case "pause": _paused = !_paused; if (_latency is not null) _latency.Paused = _paused; if (_antigravity is not null) _antigravity.Paused = _paused; if (_extraAi is not null) _extraAi.Paused = _paused; break;
            case "discreet": _s.Discreet = !_s.Discreet; Save(); break;
            case "autostart":
                try { _autostart.Set(!_autostart.IsEnabled()); } catch (IOException e) { _log($"autostart: {e.Message}"); }
                _s.StartWithSystem = _autostart.IsEnabled(); Save();
                break;
            case "open": OpenPanel(); break;
            default: _log($"acao desconhecida: {key}"); break;
        }
    }

    /// <summary>Abre o painel em outro processo. Se ele ja estiver aberto, o GApplication dele so traz a janela para a frente.</summary>
    private void OpenPanel()
    {
        try
        {
            string? exe = Environment.ProcessPath;
            if (exe is null) return;
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
            if (Path.GetFileName(exe) == "dotnet") psi.ArgumentList.Add(Environment.GetCommandLineArgs()[0]);
            psi.ArgumentList.Add("--panel");
            _panel?.Dispose();
            _panel = Process.Start(psi);
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { _log($"nao foi possivel abrir o painel: {e.Message}"); }
    }

    private void Publish(TrayService tray, SystemSnapshot s, Mode mode)
    {
        var c = _presenter.Build(s, mode, Opts);
        if (mode == Mode.Live && _alerts.Update(s.GpuTempC, DateTimeOffset.UtcNow, _s, _s.Discreet) is { } alert) _ = _notifier?.SendAsync(alert);
        bool light = _s.BarTheme == "light";
        IReadOnlyList<Pixmap>? pix = null;
        if ((c.RingLevel, c.Band, c.Mode, light) != _drawn)
        {
            _drawn = (c.RingLevel, c.Band, c.Mode, light);
            var pal = light ? RingPalette.LightBar : RingPalette.DarkBar;
            pix = IconSizes.Select(z => Pixmap.FromRing(z, c.RingLevel, c.Band, pal)).ToArray();
        }
        tray.Update(c, pix);
    }
}

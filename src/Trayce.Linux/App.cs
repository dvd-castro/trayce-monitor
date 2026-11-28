using System.Runtime.InteropServices;
using Trayce.Core;
using Trayce.Linux.Tray;
using TrayceMonitor.Core;

namespace Trayce.Linux;

/// <summary>Amostrador a 1 s, indicador na bandeja e o menu. A janela do painel entra na fatia S4.</summary>
internal sealed class App
{
    private static readonly int[] IconSizes = [16, 24, 32, 48];
    private readonly Action<string> _log;
    private readonly TrayPresenter _presenter = new();
    private readonly CancellationTokenSource _cts = new();
    private volatile bool _paused;
    private PresenterOptions _opts = new();
    private (int Level, Band Band, Mode Mode, bool Dark) _drawn = (-99, Band.NoData, Mode.Collecting, true);

    public App(Action<string> log) => _log = log;

    public void Quit() => _cts.Cancel();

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
        tray.MenuAction += OnMenu;

        using var gpu = GpuProbe.Default();
        var sampler = new LinuxSampler(gpu: gpu);
        var supervise = tray.SuperviseAsync(ct);
        Publish(tray, sampler.Sample(), Mode.Collecting);
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(Settings.DefaultIntervalMs));
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
                Publish(tray, sampler.Sample(), _paused ? Mode.Paused : Mode.Live);
        }
        catch (OperationCanceledException) { }
        await supervise;
        return 0;
    }

    private void OnMenu(string key)
    {
        switch (key)
        {
            case "quit": Quit(); break;
            case "pause": _paused = !_paused; break;
            case "discreet": _opts = _opts with { Discreet = !_opts.Discreet }; break;
            case "open": _log("Abrir painel: o painel entra na fatia S4"); break;
            default: _log($"acao desconhecida: {key}"); break;
        }
    }

    private void Publish(TrayService tray, SystemSnapshot s, Mode mode)
    {
        var c = _presenter.Build(s, mode, _opts);
        bool dark = true;
        IReadOnlyList<Pixmap>? pix = null;
        if ((c.RingLevel, c.Band, c.Mode, dark) != _drawn)
        {
            _drawn = (c.RingLevel, c.Band, c.Mode, dark);
            var pal = dark ? RingPalette.DarkBar : RingPalette.LightBar;
            pix = IconSizes.Select(z => Pixmap.FromRing(z, c.RingLevel, c.Band, pal)).ToArray();
        }
        tray.Update(c, pix);
    }
}

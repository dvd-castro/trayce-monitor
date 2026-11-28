using TrayceMonitor.Core;

namespace Trayce.Core;

/// <summary>O que notificar. Em modo discreto o corpo nao leva numeros.</summary>
public sealed record AlertMessage(string Title, string Body);

/// <summary>
/// Alerta de GPU quente (EXT-L6): dispara UMA vez ao chegar no limite, so rearma depois de cair 5 °C abaixo dele
/// (a mesma histerese das faixas) e pode ser silenciado por 1 hora. Sem leitura de temperatura nao ha alerta.
/// </summary>
public sealed class AlertTracker
{
    public const double Hysteresis = 5;
    public static readonly TimeSpan SnoozeFor = TimeSpan.FromHours(1);
    private bool _armed = true;
    private DateTimeOffset _mutedUntil = DateTimeOffset.MinValue;

    public bool IsMuted(DateTimeOffset now) => now < _mutedUntil;
    public void Silence(DateTimeOffset now) => _mutedUntil = now + SnoozeFor;

    public AlertMessage? Update(double gpuTempC, DateTimeOffset now, LinuxSettings s, bool discreet)
    {
        if (double.IsNaN(gpuTempC)) return null;
        if (gpuTempC <= s.AlertTempC - Hysteresis) _armed = true;
        if (!s.AlertsEnabled || !_armed || gpuTempC < s.AlertTempC) return null;
        _armed = false;                       // uma vez por episodio, mesmo silenciado
        if (IsMuted(now)) return null;
        return new AlertMessage("GPU quente", discreet ? "A temperatura da GPU passou do limite." : $"{Format.Temperature(gpuTempC)} · limite {s.AlertTempC} °C");
    }
}

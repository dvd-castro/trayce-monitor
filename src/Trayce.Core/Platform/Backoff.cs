namespace Trayce.Core;

/// <summary>
/// Recuo por alvo da latencia: depois de k falhas seguidas espera min(2^k, 8) ticks de 2 s (2, 4, 8, 16 s).
/// Mesma regra do Backoff do Pinger do Windows (aquele e privado e preso ao Win32; esta e a copia portatil, e
/// os testes fixam os mesmos numeros).
/// </summary>
public sealed class Backoff
{
    public const int MaxBackoffTicks = 8;
    private int _fails, _skip;

    public bool Due() { if (_skip > 0) { _skip--; return false; } return true; }

    public void Result(bool ok)
    {
        if (ok) { _fails = 0; _skip = 0; return; }
        _fails = Math.Min(_fails + 1, 3);
        _skip = Math.Min(1 << _fails, MaxBackoffTicks) - 1;
    }
}

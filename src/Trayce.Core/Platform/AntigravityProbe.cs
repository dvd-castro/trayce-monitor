using System.Diagnostics;
using System.Text.Json;

namespace Trayce.Core;

/// <summary>Cotas restantes do Antigravity (0..100%). NaN = indisponivel.</summary>
public readonly record struct AntigravityQuota(
    double Gemini5hPct,
    double GeminiWeeklyPct,
    double ThirdParty5hPct,
    double ThirdPartyWeeklyPct)
{
    public static AntigravityQuota None => new(double.NaN, double.NaN, double.NaN, double.NaN);

    public bool HasAny =>
        !double.IsNaN(Gemini5hPct) || !double.IsNaN(GeminiWeeklyPct) ||
        !double.IsNaN(ThirdParty5hPct) || !double.IsNaN(ThirdPartyWeeklyPct);

    /// <summary>Menor percentual entre as cotas conhecidas (util para o modo discreto).</summary>
    public double MinKnownPct()
    {
        double m = double.NaN;
        foreach (var v in new[] { Gemini5hPct, GeminiWeeklyPct, ThirdParty5hPct, ThirdPartyWeeklyPct })
            if (!double.IsNaN(v)) m = double.IsNaN(m) ? v : Math.Min(m, v);
        return m;
    }

    /// <summary>Faz parse da saida de <c>agy usage --json</c> usando JsonDocument (compativel com NativeAOT).</summary>
    public static AntigravityQuota? TryParseJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("command", out var cmd) ||
                !cmd.TryGetProperty("data", out var data) ||
                !data.TryGetProperty("groups", out var groups) ||
                groups.ValueKind != JsonValueKind.Array)
                return null;

            double g5 = double.NaN, gw = double.NaN, t5 = double.NaN, tw = double.NaN;
            foreach (var grp in groups.EnumerateArray())
            {
                string name = grp.TryGetProperty("name", out var nEl) && nEl.ValueKind == JsonValueKind.String
                    ? nEl.GetString() ?? ""
                    : "";
                if (!grp.TryGetProperty("buckets", out var buckets) || buckets.ValueKind != JsonValueKind.Array)
                    continue;

                bool isGemini = name.Contains("gemini", StringComparison.OrdinalIgnoreCase);
                bool isThirdParty = name.Contains("claude", StringComparison.OrdinalIgnoreCase) ||
                                    name.Contains("gpt", StringComparison.OrdinalIgnoreCase);
                if (!isGemini && !isThirdParty) continue;

                foreach (var b in buckets.EnumerateArray())
                {
                    if (!b.TryGetProperty("remaining_fraction", out var rfEl) || rfEl.ValueKind != JsonValueKind.Number)
                        continue;
                    double pct = Math.Clamp(rfEl.GetDouble() * 100.0, 0.0, 100.0);
                    string window = b.TryGetProperty("window", out var wEl) && wEl.ValueKind == JsonValueKind.String
                        ? wEl.GetString() ?? ""
                        : "";
                    string id = b.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String
                        ? idEl.GetString() ?? ""
                        : "";

                    bool is5h = window.Equals("5h", StringComparison.OrdinalIgnoreCase) || id.EndsWith("-5h", StringComparison.OrdinalIgnoreCase);
                    bool isWeekly = window.Equals("weekly", StringComparison.OrdinalIgnoreCase) || id.EndsWith("-weekly", StringComparison.OrdinalIgnoreCase);

                    if (isGemini)
                    {
                        if (is5h) g5 = pct;
                        else if (isWeekly) gw = pct;
                    }
                    else if (isThirdParty)
                    {
                        if (is5h) t5 = pct;
                        else if (isWeekly) tw = pct;
                    }
                }
            }

            var q = new AntigravityQuota(g5, gw, t5, tw);
            return q.HasAny ? q : null;
        }
        catch (JsonException) { return null; }
        catch (InvalidOperationException) { return null; }
    }
}

/// <summary>
/// Consulta periodicamente <c>agy usage --json</c> em thread de fundo (polling lento: 3 min) sem bloquear o tick de 1 s.
/// Falha em silencio se o CLI nao existir ou nao estiver logado.
/// </summary>
public sealed class AntigravityProbe : IDisposable
{
    public const int IntervalMs = 180_000, TimeoutMs = 15_000;
    private readonly string? _agyPath;
    private readonly AutoResetEvent _wake = new(false);
    private readonly object _gate = new();
    private AntigravityQuota _current = AntigravityQuota.None;
    private volatile bool _stop, _paused;
    private Thread? _thread;

    public bool Available => _agyPath is not null;
    public bool Running => _thread is not null;

    public AntigravityQuota Current
    {
        get { lock (_gate) return _current; }
    }

    public bool Paused
    {
        get => _paused;
        set { _paused = value; if (!value) _wake.Set(); }
    }

    public AntigravityProbe(string? agyPath = null)
    {
        _agyPath = agyPath ?? FindAgy();
    }

    public static string? FindAgy()
    {
        string? home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(home))
        {
            string local = Path.Combine(home, ".local", "bin", "agy");
            if (File.Exists(local)) return local;
        }
        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrEmpty(pathEnv))
        {
            foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                string cand = Path.Combine(dir, "agy");
                if (File.Exists(cand)) return cand;
            }
        }
        return null;
    }

    public void Start()
    {
        if (!Available || _thread is not null) return;
        _stop = false;
        _thread = new Thread(Loop) { IsBackground = true, Name = "antigravity-quota", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    public void Stop()
    {
        if (_thread is null) return;
        _stop = true;
        _wake.Set();
        _thread.Join(3000);
        _thread = null;
    }

    private void Loop()
    {
        while (!_stop)
        {
            if (_paused) { _wake.WaitOne(); continue; }
            try
            {
                var q = RunOnce();
                if (q is not null)
                    lock (_gate) _current = q.Value;
            }
            catch (Exception e) when (e is not OutOfMemoryException) { }
            _wake.WaitOne(IntervalMs);
        }
    }

    private AntigravityQuota? RunOnce()
    {
        if (_agyPath is null) return null;
        var psi = new ProcessStartInfo(_agyPath)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("usage");
        psi.ArgumentList.Add("--json");

        using var proc = Process.Start(psi);
        if (proc is null) return null;
        var stdoutTask = proc.StandardOutput.ReadToEndAsync();
        if (!proc.WaitForExit(TimeoutMs))
        {
            try { proc.Kill(entireProcessTree: true); } catch { }
            return null;
        }
        if (proc.ExitCode != 0) return null;
        string output = stdoutTask.GetAwaiter().GetResult();
        return AntigravityQuota.TryParseJson(output);
    }

    public void Dispose()
    {
        Stop();
        _wake.Dispose();
    }
}

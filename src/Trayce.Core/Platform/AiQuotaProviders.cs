using System.Diagnostics;
using System.Text.Json;

namespace Trayce.Core;

/// <summary>Cotas extras (Grok, Claude Code, GPT/Codex). Valores em % restante (0..100); NaN = indisponivel.</summary>
public readonly record struct ExtraAiQuotas(
    double GrokRemainingPct,
    double Claude5hPct,
    double ClaudeWeeklyPct,
    double Codex5hPct,
    double CodexWeeklyPct,
    double ClaudeFable5hPct = double.NaN)
{
    public static ExtraAiQuotas None => new(double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN);
    public bool HasGrok => !double.IsNaN(GrokRemainingPct);
    public bool HasClaude => !double.IsNaN(Claude5hPct) || !double.IsNaN(ClaudeWeeklyPct);
    public bool HasClaudeFable => !double.IsNaN(ClaudeFable5hPct);
    public bool HasCodex => !double.IsNaN(Codex5hPct) || !double.IsNaN(CodexWeeklyPct);
}

public static class GrokQuotaParser
{
    /// <summary>Faz parse da saida de <c>grok usage --json</c> (usedPercent -> % restante).</summary>
    public static double? TryParseJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("usedPercent", out var up) && up.ValueKind == JsonValueKind.Number)
                return Math.Clamp(100.0 - up.GetDouble(), 0.0, 100.0);
            if (doc.RootElement.TryGetProperty("remainingPercent", out var rp) && rp.ValueKind == JsonValueKind.Number)
                return Math.Clamp(rp.GetDouble(), 0.0, 100.0);
            return null;
        }
        catch (JsonException) { return null; }
    }
}

public static class ClaudeQuotaParser
{
    /// <summary>
    /// Faz parse do JSON de statusline do Claude Code (<c>rate_limits.five_hour.used_percentage</c>,
    /// <c>rate_limits.seven_day.used_percentage</c>) sem chamar API nem consumir tokens.
    /// </summary>
    public static (double FiveHourPct, double WeeklyPct, double FableFiveHourPct)? TryParseJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("rate_limits", out var rl) || rl.ValueKind != JsonValueKind.Object)
                return null;
            double h5 = ReadRemainingFromUsed(rl, "five_hour", "used_percentage");
            double wk = ReadRemainingFromUsed(rl, "seven_day", "used_percentage");
            double fable = ReadRemainingFromUsed(rl, "fable_five_hour", "used_percentage");
            if (double.IsNaN(fable)) fable = ReadRemainingFromUsed(rl, "fable", "used_percentage");
            return (!double.IsNaN(h5) || !double.IsNaN(wk) || !double.IsNaN(fable)) ? (h5, wk, fable) : null;
        }
        catch (JsonException) { return null; }
    }

    private static double ReadRemainingFromUsed(JsonElement parent, string child, string field)
    {
        if (parent.TryGetProperty(child, out var c) && c.ValueKind == JsonValueKind.Object &&
            c.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.Number)
            return Math.Clamp(100.0 - v.GetDouble(), 0.0, 100.0);
        return double.NaN;
    }
}

public static class CodexQuotaParser
{
    /// <summary>
    /// Extrai <c>rate_limits.primary.used_percent</c> (5h) e <c>secondary.used_percent</c> (semanal)
    /// de uma linha JSONL dos logs locais de sessao do Codex CLI (<c>~/.codex/sessions</c>).
    /// </summary>
    public static (double FiveHourPct, double WeeklyPct)? TryParseSessionLine(string? jsonLine)
    {
        if (string.IsNullOrWhiteSpace(jsonLine) || !jsonLine.Contains("rate_limits", StringComparison.Ordinal))
            return null;
        try
        {
            using var doc = JsonDocument.Parse(jsonLine);
            var root = doc.RootElement;
            if (root.TryGetProperty("payload", out var payload) && payload.ValueKind == JsonValueKind.Object)
                root = payload;
            if (!root.TryGetProperty("rate_limits", out var rl) || rl.ValueKind != JsonValueKind.Object)
                return null;
            double p = ReadRemaining(rl, "primary");
            double s = ReadRemaining(rl, "secondary");
            return (!double.IsNaN(p) || !double.IsNaN(s)) ? (p, s) : null;
        }
        catch (JsonException) { return null; }
    }

    private static double ReadRemaining(JsonElement rl, string key)
    {
        if (rl.TryGetProperty(key, out var o) && o.ValueKind == JsonValueKind.Object &&
            o.TryGetProperty("used_percent", out var v) && v.ValueKind == JsonValueKind.Number)
            return Math.Clamp(100.0 - v.GetDouble(), 0.0, 100.0);
        return double.NaN;
    }
}

/// <summary>
/// Polling lento (3 min) para Grok CLI (<c>grok usage --json</c>), Claude Code (arquivo local de statusline)
/// e GPT/Codex (logs JSONL locais em <c>~/.codex/sessions</c>). Falha em silencio se ausentes.
/// </summary>
public sealed class ExtraAiQuotaProbe : IDisposable
{
    public const int IntervalMs = 180_000, TimeoutMs = 15_000;
    private readonly string? _grokPath;
    private readonly string? _home;
    private readonly AutoResetEvent _wake = new(false);
    private readonly object _gate = new();
    private ExtraAiQuotas _current = ExtraAiQuotas.None;
    private volatile bool _stop, _paused;
    private Thread? _thread;

    public ExtraAiQuotas Current
    {
        get { lock (_gate) return _current; }
    }

    public bool Paused
    {
        get => _paused;
        set { _paused = value; if (!value) _wake.Set(); }
    }

    public ExtraAiQuotaProbe(string? grokPath = null, string? home = null)
    {
        _home = home ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        _grokPath = grokPath ?? FindInPathOrLocal("grok", _home);
    }

    public void Start()
    {
        if (_thread is not null) return;
        _stop = false;
        _thread = new Thread(Loop) { IsBackground = true, Name = "ai-extra-quota", Priority = ThreadPriority.BelowNormal };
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
                double grok = ReadGrok();
                var claude = ReadClaude();
                var codex = ReadCodex();
                lock (_gate)
                {
                    _current = new ExtraAiQuotas(
                        double.IsNaN(grok) ? _current.GrokRemainingPct : grok,
                        claude?.FiveHourPct ?? _current.Claude5hPct,
                        claude?.WeeklyPct ?? _current.ClaudeWeeklyPct,
                        codex?.FiveHourPct ?? _current.Codex5hPct,
                        codex?.WeeklyPct ?? _current.CodexWeeklyPct,
                        claude?.FableFiveHourPct ?? _current.ClaudeFable5hPct);
                }
            }
            catch (Exception e) when (e is not OutOfMemoryException) { }
            _wake.WaitOne(IntervalMs);
        }
    }

    private double ReadGrok()
    {
        if (_grokPath is null) return double.NaN;
        try
        {
            var psi = new ProcessStartInfo(_grokPath)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("usage");
            psi.ArgumentList.Add("--json");
            using var proc = Process.Start(psi);
            if (proc is null) return double.NaN;
            var stdoutTask = proc.StandardOutput.ReadToEndAsync();
            if (!proc.WaitForExit(TimeoutMs))
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return double.NaN;
            }
            if (proc.ExitCode != 0) return double.NaN;
            return GrokQuotaParser.TryParseJson(stdoutTask.GetAwaiter().GetResult()) ?? double.NaN;
        }
        catch { return double.NaN; }
    }

    private (double FiveHourPct, double WeeklyPct, double FableFiveHourPct)? ReadClaude()
    {
        if (string.IsNullOrEmpty(_home)) return null;
        foreach (var rel in new[] { ".cache/trayce-monitor/claude-quota.json", ".claude/usage.json" })
        {
            string p = Path.Combine(_home, rel);
            if (!File.Exists(p)) continue;
            try
            {
                var q = ClaudeQuotaParser.TryParseJson(File.ReadAllText(p));
                if (q is not null) return q;
            }
            catch { }
        }
        return null;
    }

    private (double FiveHourPct, double WeeklyPct)? ReadCodex()
    {
        if (string.IsNullOrEmpty(_home)) return null;
        string sessions = Path.Combine(_home, ".codex", "sessions");
        if (!Directory.Exists(sessions)) return null;
        try
        {
            var latest = Directory.EnumerateFiles(sessions, "*.jsonl", SearchOption.AllDirectories)
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
            if (latest is null) return null;
            using var fs = new FileStream(latest, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            long len = fs.Length;
            long start = Math.Max(0, len - 65536);
            fs.Seek(start, SeekOrigin.Begin);
            using var sr = new StreamReader(fs);
            string tail = sr.ReadToEnd();
            var lines = tail.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            for (int i = lines.Length - 1; i >= 0; i--)
            {
                var parsed = CodexQuotaParser.TryParseSessionLine(lines[i]);
                if (parsed is not null) return parsed;
            }
        }
        catch { }
        return null;
    }

    private static string? FindInPathOrLocal(string name, string? home)
    {
        if (!string.IsNullOrEmpty(home))
        {
            string local = Path.Combine(home, ".local", "bin", name);
            if (File.Exists(local)) return local;
        }
        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrEmpty(pathEnv))
        {
            foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                string cand = Path.Combine(dir, name);
                if (File.Exists(cand)) return cand;
            }
        }
        return null;
    }

    public void Dispose()
    {
        Stop();
        _wake.Dispose();
    }
}

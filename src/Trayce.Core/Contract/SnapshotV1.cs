using System.Text.Json;
using System.Text.Json.Serialization;

namespace Trayce.Core;

/// <summary>Estado do monitor no contrato (minusculo no JSON).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SnapshotState>))]
public enum SnapshotState
{
    [JsonStringEnumMemberName("ok")] Ok,
    [JsonStringEnumMemberName("collecting")] Collecting,
    [JsonStringEnumMemberName("paused")] Paused,
    [JsonStringEnumMemberName("offline")] Offline,
    [JsonStringEnumMemberName("error")] Error,
}

/// <summary>
/// Uma leitura do sistema (Linux). NaN = sem leitura (vira null no JSON). Mesmo desenho do Snapshot do Windows,
/// mais a latencia, que no Windows fica no Pinger.
/// </summary>
public readonly record struct SystemSnapshot(
    double Cpu, double MemPercent, double MemUsedGb, double MemTotalGb, double Gpu, double GpuTempC,
    double DiskReadBps, double DiskWriteBps, double NetRxBps, double NetTxBps,
    bool LatencyEnabled, double InternetMs, double GatewayMs,
    double CpuTempC = double.NaN, double NvmeTempC = double.NaN,
    double AgyGemini5hPct = double.NaN, double AgyGeminiWeeklyPct = double.NaN,
    double Agy3p5hPct = double.NaN, double Agy3pWeeklyPct = double.NaN,
    double GrokRemainingPct = double.NaN,
    double Claude5hPct = double.NaN, double ClaudeWeeklyPct = double.NaN,
    double Codex5hPct = double.NaN, double CodexWeeklyPct = double.NaN,
    double ClaudeFable5hPct = double.NaN)
{
    public static SystemSnapshot Empty => new(double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN,
        double.NaN, double.NaN, double.NaN, double.NaN, false, double.NaN, double.NaN, double.NaN, double.NaN,
        double.NaN, double.NaN, double.NaN, double.NaN,
        double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN);

    public AntigravityQuota Antigravity => new(AgyGemini5hPct, AgyGeminiWeeklyPct, Agy3p5hPct, Agy3pWeeklyPct);
    public ExtraAiQuotas ExtraAi => new(GrokRemainingPct, Claude5hPct, ClaudeWeeklyPct, Codex5hPct, CodexWeeklyPct, ClaudeFable5hPct);
}

/// <summary>Contrato JSON do Snapshot v1 (Portao tecnico do Artur, 4.2). Sem nomes de interface, IP ou volume.</summary>
public sealed class SnapshotV1
{
    public const int SchemaVersion = 1;
    public int Schema { get; set; } = SchemaVersion;
    public string Ts { get; set; } = "";
    public long Seq { get; set; }
    public int IntervalMs { get; set; } = 1000;
    public SnapshotState State { get; set; } = SnapshotState.Collecting;
    public double? Cpu { get; set; }
    public double? MemPercent { get; set; }
    public double? MemUsedGb { get; set; }
    public double? MemTotalGb { get; set; }
    public double? Gpu { get; set; }
    public double? GpuTempC { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? CpuTempC { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? NvmeTempC { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? AgyGemini5hPct { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? AgyGeminiWeeklyPct { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Agy3p5hPct { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Agy3pWeeklyPct { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? GrokRemainingPct { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Claude5hPct { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? ClaudeWeeklyPct { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Codex5hPct { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? CodexWeeklyPct { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? ClaudeFable5hPct { get; set; }
    public double? DiskReadBps { get; set; }
    public double? DiskWriteBps { get; set; }
    public double? NetRxBps { get; set; }
    public double? NetTxBps { get; set; }
    public LatencyV1 Latency { get; set; } = new();
    public HistoryV1 History { get; set; } = new();

    public static double? N(double v) => double.IsNaN(v) || double.IsInfinity(v) ? null : v;
    public static double D(double? v) => v ?? double.NaN;

    public static SnapshotV1 From(SystemSnapshot s, SnapshotState state, long seq, DateTimeOffset ts, int intervalMs, HistoryV1? history = null) => new()
    {
        Ts = ts.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture),
        Seq = seq, IntervalMs = intervalMs, State = state,
        Cpu = N(s.Cpu), MemPercent = N(s.MemPercent), MemUsedGb = N(s.MemUsedGb), MemTotalGb = N(s.MemTotalGb),
        Gpu = N(s.Gpu), GpuTempC = N(s.GpuTempC), CpuTempC = N(s.CpuTempC), NvmeTempC = N(s.NvmeTempC),
        AgyGemini5hPct = N(s.AgyGemini5hPct), AgyGeminiWeeklyPct = N(s.AgyGeminiWeeklyPct),
        Agy3p5hPct = N(s.Agy3p5hPct), Agy3pWeeklyPct = N(s.Agy3pWeeklyPct),
        GrokRemainingPct = N(s.GrokRemainingPct),
        Claude5hPct = N(s.Claude5hPct), ClaudeWeeklyPct = N(s.ClaudeWeeklyPct),
        Codex5hPct = N(s.Codex5hPct), CodexWeeklyPct = N(s.CodexWeeklyPct),
        ClaudeFable5hPct = N(s.ClaudeFable5hPct),
        DiskReadBps = N(s.DiskReadBps), DiskWriteBps = N(s.DiskWriteBps),
        NetRxBps = N(s.NetRxBps), NetTxBps = N(s.NetTxBps),
        Latency = new LatencyV1 { Enabled = s.LatencyEnabled, InternetMs = N(s.InternetMs), GatewayMs = N(s.GatewayMs) },
        History = history ?? new HistoryV1(),
    };

    public SystemSnapshot ToSystem() => new(D(Cpu), D(MemPercent), D(MemUsedGb), D(MemTotalGb), D(Gpu), D(GpuTempC),
        D(DiskReadBps), D(DiskWriteBps), D(NetRxBps), D(NetTxBps), Latency.Enabled, D(Latency.InternetMs), D(Latency.GatewayMs),
        D(CpuTempC), D(NvmeTempC), D(AgyGemini5hPct), D(AgyGeminiWeeklyPct), D(Agy3p5hPct), D(Agy3pWeeklyPct),
        D(GrokRemainingPct), D(Claude5hPct), D(ClaudeWeeklyPct), D(Codex5hPct), D(CodexWeeklyPct), D(ClaudeFable5hPct));

    public string ToJson(bool indented = false) => JsonSerializer.Serialize(this, indented ? SnapshotJson.Default.SnapshotV1 : SnapshotJson.Compact.SnapshotV1);

    /// <summary>Le o JSON; vazio, invalido ou de schema futuro = null (quem le decide o que mostrar). Nunca lanca.</summary>
    public static SnapshotV1? TryParse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            var s = JsonSerializer.Deserialize(json, SnapshotJson.Default.SnapshotV1);
            return s is { Schema: SchemaVersion } ? s : null;
        }
        catch (JsonException) { return null; }
        catch (NotSupportedException) { return null; }
    }
}

public sealed class LatencyV1
{
    public bool Enabled { get; set; }
    public double? InternetMs { get; set; }
    public double? GatewayMs { get; set; }
}

/// <summary>Historico por serie, ate 60 pontos; null = sem leitura naquele ponto.</summary>
public sealed class HistoryV1
{
    public int StepSec { get; set; } = 1;
    public List<double?> Cpu { get; set; } = new();
    public List<double?> Mem { get; set; } = new();
    public List<double?> Gpu { get; set; } = new();
    public List<double?> Disk { get; set; } = new();
    public List<double?> Net { get; set; } = new();
    public List<double?> Latency { get; set; } = new();
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    NumberHandling = JsonNumberHandling.Strict, DefaultIgnoreCondition = JsonIgnoreCondition.Never)]
[JsonSerializable(typeof(SnapshotV1))]
internal sealed partial class SnapshotJson : JsonSerializerContext
{
    internal static SnapshotJson Compact { get; } = new(new JsonSerializerOptions
    {
        WriteIndented = false, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, NumberHandling = JsonNumberHandling.Strict,
        TypeInfoResolver = Default,
    });
}

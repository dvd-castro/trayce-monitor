using System.Text.Json;
using System.Text.Json.Serialization;

namespace Trayce.Core;

/// <summary>Pastas XDG do app (sem tocar no HOME real nos testes: tudo vem de variaveis injetaveis).</summary>
public static class XdgPaths
{
    public static string ConfigHome(Func<string, string?>? env = null)
    {
        env ??= Environment.GetEnvironmentVariable;
        string? x = env("XDG_CONFIG_HOME");
        if (!string.IsNullOrEmpty(x) && Path.IsPathRooted(x)) return x;
        string home = env("HOME") ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, ".config");
    }
    public static string AppConfigDir(Func<string, string?>? env = null) => Path.Combine(ConfigHome(env), "trayce-monitor");
    public static string SettingsFile(Func<string, string?>? env = null) => Path.Combine(AppConfigDir(env), "settings.json");
    public static string AutostartDir(Func<string, string?>? env = null) => Path.Combine(ConfigHome(env), "autostart");
}

/// <summary>Configuracao do app no Linux, em ~/.config/trayce-monitor/settings.json. Valores invalidos viram padrao.</summary>
public sealed class LinuxSettings
{
    public const int DefaultIntervalMs = 1000, MinIntervalMs = 1000, MaxIntervalMs = 5000, DefaultAlertTempC = 90;

    /// <summary>Intervalo de amostragem do indicador.</summary>
    public int IntervalMs { get; set; } = DefaultIntervalMs;
    /// <summary>Latencia ICMP (roteador e internet): desligada por padrao.</summary>
    public bool LatencyEnabled { get; set; }
    /// <summary>Modo discreto (EXT-M7, opcao A): esconde numeros e nomes, deixa so palavras de faixa.</summary>
    public bool Discreet { get; set; }
    /// <summary>Leitura que move o anel e o rotulo.</summary>
    public RingMetric RingMetric { get; set; } = RingMetric.Cpu;
    /// <summary>Paleta do anel: a barra do GNOME e escura por padrao (suposicao do desenho); "light" e a opcao.</summary>
    public string BarTheme { get; set; } = "dark";
    /// <summary>Espelha o autostart: a fonte da verdade e o arquivo .desktop; este campo e atualizado a partir dele.</summary>
    public bool StartWithSystem { get; set; }
    /// <summary>Alerta de temperatura da GPU como notificacao do sistema (EXT-L6).</summary>
    public bool AlertsEnabled { get; set; } = true;
    public int AlertTempC { get; set; } = DefaultAlertTempC;

    public bool Normalize()
    {
        bool changed = false;
        int i = Math.Clamp(IntervalMs, MinIntervalMs, MaxIntervalMs); if (i != IntervalMs) { IntervalMs = i; changed = true; }
        if (BarTheme is not ("dark" or "light")) { BarTheme = "dark"; changed = true; }
        int t = Math.Clamp(AlertTempC, 60, 110); if (t != AlertTempC) { AlertTempC = t; changed = true; }
        if (!Enum.IsDefined(RingMetric)) { RingMetric = RingMetric.Cpu; changed = true; }
        return changed;
    }

    public LinuxSettings Clone() => (LinuxSettings)MemberwiseClone();

    public static LinuxSettings Parse(string? json)
    {
        LinuxSettings? s = null;
        if (!string.IsNullOrWhiteSpace(json))
        {
            try { s = JsonSerializer.Deserialize(json, LinuxSettingsJson.Default.LinuxSettings); }
            catch (JsonException) { s = null; }
            catch (NotSupportedException) { s = null; }
        }
        s ??= new LinuxSettings();
        s.Normalize();
        return s;
    }

    public string ToJson() => JsonSerializer.Serialize(this, LinuxSettingsJson.Default.LinuxSettings);

    /// <summary>Gravacao atomica (arquivo temporario no mesmo diretorio + troca) com permissao 0600.</summary>
    public void Save(string path)
    {
        string dir = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(dir);
        string tmp = path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            using var w = new StreamWriter(fs);
            w.Write(ToJson()); w.Flush(); fs.Flush(flushToDisk: true);
        }
        File.Move(tmp, path, overwrite: true);
    }

    public static LinuxSettings Load(string path)
    {
        try { return Parse(File.Exists(path) ? File.ReadAllText(path) : null); }
        catch (IOException) { return Parse(null); }
        catch (UnauthorizedAccessException) { return Parse(null); }
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, NumberHandling = JsonNumberHandling.Strict,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(LinuxSettings))]
internal sealed partial class LinuxSettingsJson : JsonSerializerContext;

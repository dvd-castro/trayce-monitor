using System.Globalization;

namespace Trayce.Core;

/// <summary>Leituras de temperatura do sistema (Linux hwmon). NaN = sem sensor.</summary>
public readonly record struct SystemTemps(double CpuTempC, double NvmeTempC)
{
    public static SystemTemps None => new(double.NaN, double.NaN);
}

/// <summary>
/// Le temperaturas de CPU e SSD NVMe via /sys/class/hwmon sem root e sem driver externo.
/// Descobre os caminhos uma vez na construcao para nao varrer diretorios a cada segundo.
/// Prioridade para CPU: coretemp (Intel), k10temp/zenpower (AMD), depois cpu_thermal/soc_thermal/acpitz.
/// </summary>
public sealed class HwmonTempReader
{
    private readonly FsRoot _fs;
    private readonly string? _cpuPath;
    private readonly string[] _nvmePaths;

    public bool HasCpuTemp => _cpuPath is not null;
    public bool HasNvmeTemp => _nvmePaths.Length > 0;

    public HwmonTempReader(FsRoot? fs = null)
    {
        _fs = fs ?? new FsRoot();
        var (cpu, nvme) = Discover(_fs);
        _cpuPath = cpu;
        _nvmePaths = nvme;
    }

    public SystemTemps Read()
    {
        double cpu = _cpuPath is not null ? ReadTempC(_fs, _cpuPath) : double.NaN;
        double nvme = double.NaN;
        foreach (var p in _nvmePaths)
        {
            double t = ReadTempC(_fs, p);
            if (!double.IsNaN(t)) nvme = double.IsNaN(nvme) ? t : Math.Max(nvme, t);
        }
        return new SystemTemps(cpu, nvme);
    }

    private static double ReadTempC(FsRoot fs, string relPath)
    {
        string? raw = fs.Read(relPath)?.Trim();
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double milli)) return double.NaN;
        if (milli <= 0 || milli >= 150000) return double.NaN;
        return milli / 1000.0;
    }

    private static (string? Cpu, string[] Nvme) Discover(FsRoot fs)
    {
        string dir = fs.Path("sys/class/hwmon");
        if (!Directory.Exists(dir)) return (null, []);

        string? cpuPrimary = null;
        string? cpuFallback = null;
        var nvme = new List<string>();

        foreach (var full in Directory.GetDirectories(dir, "hwmon*").OrderBy(x => x, StringComparer.Ordinal))
        {
            string hw = System.IO.Path.GetFileName(full);
            string relDir = $"sys/class/hwmon/{hw}";
            string name = fs.Read($"{relDir}/name")?.Trim().ToLowerInvariant() ?? "";
            if (name.Length == 0) continue;

            if (name is "coretemp" or "k10temp" or "zenpower")
            {
                cpuPrimary ??= PickSensor(fs, full, relDir, ["package id 0", "tctl", "tdie"]);
            }
            else if (name is "cpu_thermal" or "soc_thermal" or "acpitz")
            {
                cpuFallback ??= PickSensor(fs, full, relDir, []);
            }
            else if (name == "nvme")
            {
                string? p = PickSensor(fs, full, relDir, ["composite"]);
                if (p is not null) nvme.Add(p);
            }
        }

        return (cpuPrimary ?? cpuFallback, nvme.ToArray());
    }

    private static string? PickSensor(FsRoot fs, string fullDir, string relDir, string[] preferredLabels)
    {
        string[] inputs;
        try
        {
            inputs = Directory.GetFiles(fullDir, "temp*_input")
                .Select(System.IO.Path.GetFileName)
                .Where(n => n is not null)
                .OrderBy(n => n!.Length)
                .ThenBy(n => n, StringComparer.Ordinal)
                .ToArray()!;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }

        if (inputs.Length == 0) return null;

        if (preferredLabels.Length > 0)
        {
            foreach (var pref in preferredLabels)
            {
                foreach (var file in inputs)
                {
                    string labelFile = file.Replace("_input", "_label", StringComparison.Ordinal);
                    string? lbl = fs.Read($"{relDir}/{labelFile}")?.Trim().ToLowerInvariant();
                    if (lbl == pref && !double.IsNaN(ReadTempC(fs, $"{relDir}/{file}")))
                        return $"{relDir}/{file}";
                }
            }
        }

        foreach (var file in inputs)
        {
            if (file == "temp1_input" && !double.IsNaN(ReadTempC(fs, $"{relDir}/{file}")))
                return $"{relDir}/{file}";
        }

        foreach (var file in inputs)
        {
            if (!double.IsNaN(ReadTempC(fs, $"{relDir}/{file}")))
                return $"{relDir}/{file}";
        }

        return null;
    }
}

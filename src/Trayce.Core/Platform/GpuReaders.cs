using System.Globalization;
using System.Runtime.InteropServices;

namespace Trayce.Core;

/// <summary>Leitura de uma GPU. NaN = sem leitura (driver ausente, sensor inexistente).</summary>
public readonly record struct GpuReading(double Usage, double TempC)
{
    public static GpuReading None => new(double.NaN, double.NaN);
}

public interface IGpuReader : IDisposable
{
    /// <summary>true se este leitor achou hardware que sabe ler (decidido na construcao).</summary>
    bool Available { get; }
    GpuReading Read();
}

/// <summary>
/// NVIDIA por NVML (libnvidia-ml.so.1, carregada em tempo de execucao: sem pacote extra, sem processo filho).
/// Ausente = Available false. Uso % = utilizacao do nucleo grafico; temperatura = sensor da GPU. Varias placas: maximos.
/// </summary>
public sealed unsafe class NvmlGpuReader : IGpuReader
{
    private nint _lib;
    private readonly List<nint> _devices = new();
    private delegate* unmanaged[Cdecl]<nint, uint*, int> _getUtil;     // nvmlDeviceGetUtilizationRates(dev, {gpu, memory})
    private delegate* unmanaged[Cdecl]<nint, int, uint*, int> _getTemp; // nvmlDeviceGetTemperature(dev, NVML_TEMPERATURE_GPU = 0, &t)
    private delegate* unmanaged[Cdecl]<int> _shutdown;

    public bool Available => _devices.Count > 0;

    public NvmlGpuReader(string libraryName = "libnvidia-ml.so.1")
    {
        try
        {
            if (!NativeLibrary.TryLoad(libraryName, out _lib)) return;
            var init = (delegate* unmanaged[Cdecl]<int>)NativeLibrary.GetExport(_lib, "nvmlInit_v2");
            var count = (delegate* unmanaged[Cdecl]<uint*, int>)NativeLibrary.GetExport(_lib, "nvmlDeviceGetCount_v2");
            var handle = (delegate* unmanaged[Cdecl]<uint, nint*, int>)NativeLibrary.GetExport(_lib, "nvmlDeviceGetHandleByIndex_v2");
            _getUtil = (delegate* unmanaged[Cdecl]<nint, uint*, int>)NativeLibrary.GetExport(_lib, "nvmlDeviceGetUtilizationRates");
            _getTemp = (delegate* unmanaged[Cdecl]<nint, int, uint*, int>)NativeLibrary.GetExport(_lib, "nvmlDeviceGetTemperature");
            _shutdown = (delegate* unmanaged[Cdecl]<int>)NativeLibrary.GetExport(_lib, "nvmlShutdown");
            if (init() != 0) return;
            uint n = 0;
            if (count(&n) == 0)
                for (uint i = 0; i < n; i++) { nint h; if (handle(i, &h) == 0) _devices.Add(h); }
        }
        catch (EntryPointNotFoundException) { _devices.Clear(); }
        catch (DllNotFoundException) { _devices.Clear(); }
    }

    public GpuReading Read()
    {
        double usage = double.NaN, temp = double.NaN;
        uint* u = stackalloc uint[2];
        foreach (var d in _devices)
        {
            uint t;
            if (_getUtil(d, u) == 0) usage = double.IsNaN(usage) ? u[0] : Math.Max(usage, u[0]);
            if (_getTemp(d, 0, &t) == 0) temp = double.IsNaN(temp) ? t : Math.Max(temp, t);
        }
        return new GpuReading(usage, temp);
    }

    public void Dispose() { if (_lib != 0) { if (_devices.Count > 0) _shutdown(); NativeLibrary.Free(_lib); _lib = 0; _devices.Clear(); } }
}

/// <summary>
/// AMD pelo sysfs do amdgpu: /sys/class/drm/cardN/device/gpu_busy_percent (vendor 0x1002) e a temperatura em
/// hwmon/hwmonM/temp1_input (milesimos de grau). Cada arquivo ausente vira NaN.
/// </summary>
public sealed class AmdGpuReader : IGpuReader
{
    private readonly FsRoot _fs;
    private readonly List<string> _devices = new(); // "sys/class/drm/cardN/device"

    public bool Available => _devices.Count > 0;

    public AmdGpuReader(FsRoot? fs = null)
    {
        _fs = fs ?? new FsRoot();
        string dir = _fs.Path("sys/class/drm");
        if (!Directory.Exists(dir)) return;
        foreach (var card in Directory.GetDirectories(dir, "card*").OrderBy(x => x, StringComparer.Ordinal))
        {
            string name = System.IO.Path.GetFileName(card);
            if (name.Contains('-')) continue; // card1-DP-1 etc.: conectores, nao placas
            string dev = $"sys/class/drm/{name}/device";
            if (_fs.Read($"{dev}/vendor")?.Trim() == "0x1002" && _fs.Exists($"{dev}/gpu_busy_percent")) _devices.Add(dev);
        }
    }

    public GpuReading Read()
    {
        double usage = double.NaN, temp = double.NaN;
        foreach (var dev in _devices)
        {
            if (double.TryParse(_fs.Read($"{dev}/gpu_busy_percent")?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var u))
                usage = double.IsNaN(usage) ? u : Math.Max(usage, u);
            string hw = _fs.Path($"{dev}/hwmon");
            if (!Directory.Exists(hw)) continue;
            foreach (var h in Directory.GetDirectories(hw, "hwmon*"))
                if (double.TryParse(_fs.Read($"{dev}/hwmon/{System.IO.Path.GetFileName(h)}/temp1_input")?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var mt) && mt > 0)
                    temp = double.IsNaN(temp) ? mt / 1000.0 : Math.Max(temp, mt / 1000.0);
        }
        return new GpuReading(usage, temp);
    }

    public void Dispose() { }
}

/// <summary>Primeiro leitor que achou hardware; nenhum = tudo NaN (a interface mostra "GPU sem medicao").</summary>
public sealed class GpuProbe : IDisposable
{
    private readonly IGpuReader[] _readers;
    public GpuProbe(params IGpuReader[] readers) => _readers = readers;

    public static GpuProbe Default(FsRoot? fs = null) => new(new NvmlGpuReader(), new AmdGpuReader(fs));

    public bool Available => _readers.Any(r => r.Available);

    public GpuReading Read()
    {
        double usage = double.NaN, temp = double.NaN;
        foreach (var r in _readers)
        {
            if (!r.Available) continue;
            var g = r.Read();
            if (!double.IsNaN(g.Usage)) usage = double.IsNaN(usage) ? g.Usage : Math.Max(usage, g.Usage);
            if (!double.IsNaN(g.TempC)) temp = double.IsNaN(temp) ? g.TempC : Math.Max(temp, g.TempC);
        }
        return new GpuReading(Math.Min(100, usage), temp);
    }

    public void Dispose() { foreach (var r in _readers) r.Dispose(); }
}

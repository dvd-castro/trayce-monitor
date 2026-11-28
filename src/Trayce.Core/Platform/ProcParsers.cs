using System.Globalization;

namespace Trayce.Core;

/// <summary>
/// Leitores puros (texto -> numeros) dos arquivos de /proc. Nao tocam o disco: os coletores leem os arquivos
/// por uma raiz injetavel e passam o texto para ca, o que permite testar com amostras gravadas.
/// Entrada invalida nunca lanca: devolve null.
/// </summary>
public static class ProcParsers
{
    /// <summary>Primeira linha "cpu ..." de /proc/stat: ocupado e total em jiffies. Ocioso = idle + iowait.</summary>
    public static (ulong Busy, ulong Total)? CpuStat(string text)
    {
        foreach (var line in Lines(text))
        {
            if (!line.StartsWith("cpu ", StringComparison.Ordinal)) continue;
            var f = Fields(line);
            if (f.Count < 5) return null;
            ulong total = 0;
            for (int i = 1; i <= Math.Min(8, f.Count - 1); i++) { if (!ulong.TryParse(f[i], NumberStyles.None, CultureInfo.InvariantCulture, out var v)) return null; total += v; }
            ulong.TryParse(f[4], NumberStyles.None, CultureInfo.InvariantCulture, out var idle);
            ulong iowait = 0; if (f.Count > 5) ulong.TryParse(f[5], NumberStyles.None, CultureInfo.InvariantCulture, out iowait);
            ulong idleAll = idle + iowait;
            return (total >= idleAll ? total - idleAll : 0, total);
        }
        return null;
    }

    /// <summary>/proc/meminfo: MemTotal e MemAvailable em kB.</summary>
    public static (ulong TotalKb, ulong AvailableKb)? MemInfo(string text)
    {
        ulong? total = null, avail = null;
        foreach (var line in Lines(text))
        {
            if (line.StartsWith("MemTotal:", StringComparison.Ordinal)) total = KbValue(line);
            else if (line.StartsWith("MemAvailable:", StringComparison.Ordinal)) avail = KbValue(line);
        }
        return total is > 0 && avail is not null ? (total.Value, Math.Min(avail.Value, total.Value)) : null;
    }

    /// <summary>/proc/diskstats: soma de setores lidos e escritos (512 B cada) dos dispositivos aceitos.</summary>
    public static (ulong SectorsRead, ulong SectorsWritten)? DiskStats(string text, Func<string, bool> accept)
    {
        ulong r = 0, w = 0; bool any = false;
        foreach (var line in Lines(text))
        {
            var f = Fields(line);
            if (f.Count < 10 || !accept(f[2])) continue;
            if (!ulong.TryParse(f[5], NumberStyles.None, CultureInfo.InvariantCulture, out var sr) ||
                !ulong.TryParse(f[9], NumberStyles.None, CultureInfo.InvariantCulture, out var sw)) continue;
            r += sr; w += sw; any = true;
        }
        return any ? (r, w) : null;
    }

    /// <summary>/proc/net/dev: soma de octetos recebidos e enviados das interfaces aceitas.</summary>
    public static (ulong RxBytes, ulong TxBytes)? NetDev(string text, Func<string, bool> accept)
    {
        ulong rx = 0, tx = 0; bool any = false;
        foreach (var line in Lines(text))
        {
            int colon = line.IndexOf(':');
            if (colon < 0) continue;
            string name = line[..colon].Trim();
            var f = Fields(line[(colon + 1)..]);
            if (f.Count < 9 || !accept(name)) continue;
            if (!ulong.TryParse(f[0], NumberStyles.None, CultureInfo.InvariantCulture, out var r) ||
                !ulong.TryParse(f[8], NumberStyles.None, CultureInfo.InvariantCulture, out var t)) continue;
            rx += r; tx += t; any = true;
        }
        return any ? (rx, tx) : null;
    }

    /// <summary>/proc/net/route: gateway IPv4 da rota padrao (destino e mascara 0) de menor metrica; null se nao houver.</summary>
    public static uint? DefaultGateway(string text)
    {
        uint? best = null; long bestMetric = long.MaxValue;
        foreach (var line in Lines(text))
        {
            var f = Fields(line);
            if (f.Count < 8 || f[1] != "00000000" || f[7] != "00000000") continue;
            if (!uint.TryParse(f[3], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var flags) || (flags & 0x2) == 0) continue; // RTF_GATEWAY
            if (!uint.TryParse(f[2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var gw) || gw == 0) continue;
            if (!long.TryParse(f[6], NumberStyles.None, CultureInfo.InvariantCulture, out var metric)) metric = long.MaxValue - 1;
            if (metric < bestMetric) { bestMetric = metric; best = gw; }
        }
        return best;
    }

    /// <summary>Gateway do /proc/net/route (little endian em hexa) como texto "192.168.1.254".</summary>
    public static string Ipv4(uint le) => $"{le & 0xFF}.{(le >> 8) & 0xFF}.{(le >> 16) & 0xFF}.{(le >> 24) & 0xFF}";

    private static ulong? KbValue(string line)
    {
        var f = Fields(line[(line.IndexOf(':') + 1)..]);
        return f.Count > 0 && ulong.TryParse(f[0], NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    private static IEnumerable<string> Lines(string text)
    {
        foreach (var l in text.Split('\n')) { var t = l.TrimEnd('\r'); if (t.Length > 0) yield return t; }
    }

    private static List<string> Fields(string s) => new(s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}

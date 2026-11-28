using System.Text;

namespace Trayce.Core;

/// <summary>
/// Autostart da sessao (freedesktop): ~/.config/autostart/trayce-monitor.desktop. Esta e a fonte da verdade do
/// "iniciar com o sistema": ligar/desligar pelo app so cria/remove o arquivo. Um arquivo com Hidden=true ou
/// X-GNOME-Autostart-enabled=false (como o GNOME Ajustes desliga) conta como desligado.
/// </summary>
public sealed class Autostart(string autostartDir, string execLine)
{
    public const string FileName = "trayce-monitor.desktop";
    public string FilePath { get; } = Path.Combine(autostartDir, FileName);

    public bool IsEnabled()
    {
        try
        {
            if (!File.Exists(FilePath)) return false;
            foreach (var raw in File.ReadLines(FilePath))
            {
                string l = raw.Trim().Replace(" ", "");
                if (l.Equals("Hidden=true", StringComparison.OrdinalIgnoreCase) || l.Equals("X-GNOME-Autostart-enabled=false", StringComparison.OrdinalIgnoreCase)) return false;
            }
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    public void Set(bool on)
    {
        if (on)
        {
            Directory.CreateDirectory(autostartDir);
            string tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, Content(execLine), new UTF8Encoding(false));
            File.Move(tmp, FilePath, overwrite: true);
        }
        else if (File.Exists(FilePath)) File.Delete(FilePath);
    }

    /// <summary>Texto do .desktop. X-GNOME-Autostart-Delay atrasa a partida alguns segundos; o app tambem espera o host SNI sozinho.</summary>
    public static string Content(string execLine) =>
        "[Desktop Entry]\nType=Application\nName=Trayce Monitor\nComment=Monitor de sistema leve na bandeja\n" +
        $"Exec={execLine}\nIcon=trayce-monitor\nTerminal=false\nCategories=System;Monitor;\nX-GNOME-Autostart-enabled=true\nX-GNOME-Autostart-Delay=3\n";

    /// <summary>Um argumento do Exec: entre aspas se tiver espaco ou caractere reservado; \ " ` $ escapados (spec Desktop Entry).</summary>
    public static string ExecArg(string a)
    {
        if (a.Length > 0 && a.All(c => char.IsLetterOrDigit(c) || "-_./=:+,@^".Contains(c))) return a;
        var sb = new StringBuilder("\"");
        foreach (char c in a) { if (c is '"' or '`' or '$' or '\\') sb.Append('\\'); sb.Append(c); }
        return sb.Append('"').ToString().Replace("%", "%%");
    }

    /// <summary>Linha Exec para o binario atual (ou "dotnet app.dll" se rodando por dotnet).</summary>
    public static string ExecLineFor(string? processPath, string? entryDll)
    {
        if (processPath is null) return "trayce-monitor";
        if (Path.GetFileName(processPath) == "dotnet" && entryDll is not null) return $"{ExecArg(processPath)} {ExecArg(entryDll)}";
        return ExecArg(processPath);
    }
}

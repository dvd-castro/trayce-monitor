using System.Diagnostics;
using Tmds.DBus.Protocol;

namespace Trayce.Linux.Tests;

/// <summary>Partida de sessao simulada com o PROPRIO executavel: sem host SNI, depois com host; e a segunda instancia.</summary>
[TestClass]
public sealed class BinaryStartupTests
{
    private static Process Start(string busAddress, string home)
    {
        string dll = Path.Combine(AppContext.BaseDirectory, "trayce-monitor.dll");
        var psi = new ProcessStartInfo("dotnet", $"\"{dll}\"") { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
        psi.Environment["DBUS_SESSION_BUS_ADDRESS"] = busAddress;
        psi.Environment["HOME"] = home; psi.Environment["XDG_CONFIG_HOME"] = Path.Combine(home, ".config");
        return Process.Start(psi)!;
    }

    [TestMethod]
    public async Task App_started_before_the_host_waits_then_registers_and_a_second_instance_exits_cleanly()
    {
        using var bus = new PrivateBus();
        if (!bus.Available) { Assert.Inconclusive("sem dbus-daemon no PATH"); return; }
        string home = Path.Combine(Path.GetTempPath(), "th" + Guid.NewGuid().ToString("N")[..8]); Directory.CreateDirectory(home);
        Process? app = null;
        try
        {
            app = Start(bus.Address, home);                       // o "GNOME" ainda nao tem host
            var lines = new List<string>();
            app.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (lines) lines.Add(e.Data); };
            app.BeginErrorReadLine();
            await Task.Delay(5000);
            Assert.IsFalse(app.HasExited, "o app nao pode sair sem o host");
            lock (lines) Assert.IsTrue(lines.Any(l => l.Contains("host SNI ausente")), string.Join("\n", lines));

            using var host = new DBusConnection(bus.Address); await host.ConnectAsync();   // o host aparece depois
            var watcher = new FakeWatcher(); host.AddMethodHandler(watcher);
            await host.RequestNameAsync("org.kde.StatusNotifierWatcher", RequestNameOptions.None);
            for (int i = 0; i < 400 && watcher.Registered.Count == 0; i++) await Task.Delay(50);
            Assert.AreEqual(1, watcher.Registered.Count, "o app deve se registrar sozinho quando o host aparecer");
            lock (lines) Assert.IsTrue(lines.Any(l => l.Contains("indicador registrado")));

            using var second = Start(bus.Address, home);
            Assert.IsTrue(second.WaitForExit(15000), "a segunda instancia deve sair sozinha");
            Assert.AreEqual(0, second.ExitCode);
            Assert.IsTrue((await second.StandardError.ReadToEndAsync()).Contains("ja esta rodando"));
            Assert.IsFalse(app.HasExited, "a primeira segue viva");
        }
        finally
        {
            if (app is { HasExited: false }) { app.Kill(); app.WaitForExit(3000); }
            try { Directory.Delete(home, true); } catch (IOException) { }
        }
    }
}

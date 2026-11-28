using Trayce.Core;

namespace Trayce.Core.Tests;

[TestClass]
public sealed class SettingsAutostartTests
{
    private static string Tmp() { string d = Path.Combine(Path.GetTempPath(), "trayce-s-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(d); return d; }

    [TestMethod]
    public void Xdg_paths_follow_xdg_config_home_then_home()
    {
        Assert.AreEqual("/x/y/trayce-monitor/settings.json", XdgPaths.SettingsFile(k => k == "XDG_CONFIG_HOME" ? "/x/y" : null));
        Assert.AreEqual("/h/.config/autostart", XdgPaths.AutostartDir(k => k == "HOME" ? "/h" : null));
        Assert.AreEqual("/h/.config/trayce-monitor", XdgPaths.AppConfigDir(k => k == "HOME" ? "/h" : k == "XDG_CONFIG_HOME" ? "relativo" : null)); // relativo e ignorado
    }

    [TestMethod]
    public void Defaults_are_safe_and_latency_is_off()
    {
        var s = LinuxSettings.Parse(null);
        Assert.IsFalse(s.LatencyEnabled); Assert.IsFalse(s.Discreet); Assert.AreEqual(RingMetric.Cpu, s.RingMetric);
        Assert.AreEqual("dark", s.BarTheme); Assert.AreEqual(1000, s.IntervalMs); Assert.IsTrue(s.AlertsEnabled);
    }

    [TestMethod]
    public void Invalid_values_are_corrected_and_garbage_gives_defaults()
    {
        var s = LinuxSettings.Parse("""{"intervalMs": 50, "barTheme": "neon", "alertTempC": 5, "ringMetric": "gpu", "discreet": true}""");
        Assert.AreEqual(1000, s.IntervalMs); Assert.AreEqual("dark", s.BarTheme); Assert.AreEqual(60, s.AlertTempC);
        Assert.AreEqual(RingMetric.Gpu, s.RingMetric); Assert.IsTrue(s.Discreet);
        foreach (var bad in new[] { "{", "[]", "{\"intervalMs\":\"x\"}", "", "   ", "{\"ringMetric\":\"nada\"}" })
            Assert.AreEqual(1000, LinuxSettings.Parse(bad).IntervalMs, bad);
    }

    [TestMethod]
    public void Save_is_atomic_private_and_roundtrips()
    {
        string dir = Tmp(); string path = Path.Combine(dir, "sub", "settings.json");
        try
        {
            var s = new LinuxSettings { Discreet = true, LatencyEnabled = true, RingMetric = RingMetric.Memory };
            s.Save(path);
            Assert.IsFalse(File.Exists(path + ".tmp"));
            Assert.AreEqual(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
            var back = LinuxSettings.Load(path);
            Assert.IsTrue(back.Discreet && back.LatencyEnabled); Assert.AreEqual(RingMetric.Memory, back.RingMetric);
            StringAssert.Contains(File.ReadAllText(path), "\"ringMetric\": \"Memory\"");
        }
        finally { Directory.Delete(dir, true); }
    }

    [TestMethod]
    public void Autostart_file_is_the_source_of_truth()
    {
        string dir = Tmp();
        try
        {
            var a = new Autostart(Path.Combine(dir, "autostart"), "/home/u/.local/bin/trayce-monitor");
            Assert.IsFalse(a.IsEnabled());
            a.Set(true);
            Assert.IsTrue(a.IsEnabled());
            string text = File.ReadAllText(a.FilePath);
            StringAssert.Contains(text, "Exec=/home/u/.local/bin/trayce-monitor\n");
            StringAssert.Contains(text, "X-GNOME-Autostart-enabled=true");
            StringAssert.Contains(text, "X-GNOME-Autostart-Delay=3");
            // o GNOME Ajustes desliga editando o arquivo
            File.WriteAllText(a.FilePath, text.Replace("X-GNOME-Autostart-enabled=true", "X-GNOME-Autostart-enabled=false"));
            Assert.IsFalse(a.IsEnabled());
            a.Set(true); Assert.IsTrue(a.IsEnabled());
            a.Set(false); Assert.IsFalse(File.Exists(a.FilePath)); Assert.IsFalse(a.IsEnabled());
            a.Set(false); // idempotente
        }
        finally { Directory.Delete(dir, true); }
    }

    [TestMethod]
    [DataRow("/home/u/.local/bin/trayce-monitor", "/home/u/.local/bin/trayce-monitor")]
    [DataRow("/home/jo ao/bin/t", "\"/home/jo ao/bin/t\"")]
    [DataRow("/a/b$c", "\"/a/b\\$c\"")]
    [DataRow("/a/100%", "\"/a/100%%\"")]
    public void Exec_arg_quotes_per_the_desktop_entry_spec(string arg, string expected) => Assert.AreEqual(expected, Autostart.ExecArg(arg));

    [TestMethod]
    public void Exec_line_handles_dotnet_host()
    {
        Assert.AreEqual("/usr/bin/dotnet /x/y/trayce-monitor.dll", Autostart.ExecLineFor("/usr/bin/dotnet", "/x/y/trayce-monitor.dll"));
        Assert.AreEqual("/opt/t/trayce-monitor", Autostart.ExecLineFor("/opt/t/trayce-monitor", "/opt/t/trayce-monitor.dll"));
    }

    [TestMethod]
    public void Generated_desktop_file_passes_desktop_file_validate_when_installed()
    {
        string dir = Tmp();
        try
        {
            string f = Path.Combine(dir, "trayce-monitor.desktop");
            File.WriteAllText(f, Autostart.Content("/home/u/.local/bin/trayce-monitor"));
            System.Diagnostics.Process p;
            try { p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("desktop-file-validate", f) { RedirectStandardError = true, RedirectStandardOutput = true })!; }
            catch (System.ComponentModel.Win32Exception) { Assert.Inconclusive("sem desktop-file-validate"); return; }
            string err = p.StandardError.ReadToEnd() + p.StandardOutput.ReadToEnd(); p.WaitForExit();
            Assert.AreEqual(0, p.ExitCode, err);
        }
        finally { Directory.Delete(dir, true); }
    }
}

[TestClass]
public sealed class AlertTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
    private static LinuxSettings S(bool on = true) => new() { AlertsEnabled = on, AlertTempC = 90 };

    [TestMethod]
    public void Fires_once_at_the_limit_and_rearms_only_five_degrees_below()
    {
        var a = new AlertTracker(); var s = S();
        Assert.IsNull(a.Update(89.9, T0, s, false));
        var m = a.Update(90, T0, s, false);
        Assert.IsNotNull(m); Assert.AreEqual("GPU quente", m.Title); StringAssert.Contains(m.Body, "90 °C"); StringAssert.Contains(m.Body, "limite 90 °C");
        Assert.IsNull(a.Update(95, T0, s, false));      // sem repeticao
        Assert.IsNull(a.Update(87, T0, s, false));      // ainda nao rearmou (precisa <= 85)
        Assert.IsNull(a.Update(86, T0, s, false));
        Assert.IsNull(a.Update(85, T0, s, false));      // rearmou aqui
        Assert.IsNotNull(a.Update(91, T0, s, false));
    }

    [TestMethod]
    public void Snooze_silences_for_one_hour_and_disabled_or_missing_never_fires()
    {
        var a = new AlertTracker(); var s = S();
        a.Silence(T0);
        Assert.IsTrue(a.IsMuted(T0.AddMinutes(59))); Assert.IsFalse(a.IsMuted(T0.AddMinutes(61)));
        Assert.IsNull(a.Update(95, T0.AddMinutes(10), s, false));   // silenciado
        a.Update(70, T0.AddMinutes(20), s, false);                  // esfria: rearma
        Assert.IsNotNull(a.Update(95, T0.AddMinutes(70), s, false)); // depois da hora, avisa de novo
        Assert.IsNull(new AlertTracker().Update(95, T0, S(false), false));
        Assert.IsNull(new AlertTracker().Update(double.NaN, T0, s, false));
    }

    [TestMethod]
    public void Discreet_alert_has_no_numbers()
    {
        var m = new AlertTracker().Update(95, T0, S(), discreet: true)!;
        Assert.IsFalse((m.Title + m.Body).Any(char.IsDigit));
    }
}

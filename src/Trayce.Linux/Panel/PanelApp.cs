using Trayce.Core;
using TrayceMonitor.Core;

namespace Trayce.Linux.Panel;

/// <summary>
/// Painel: janela GTK4/libadwaita aberta SOB DEMANDA, em processo proprio (trayce-monitor --panel). O processo do
/// indicador nao carrega GTK; ao fechar a janela este processo termina e devolve toda a memoria. Sem ancoragem ao
/// icone (o Wayland nao deixa o app escolher a posicao). Ajustes: gravados em settings.json; o indicador os relê.
/// Um segundo "Abrir painel" so traz a janela existente para a frente (GApplication de instancia unica).
/// </summary>
internal sealed class PanelApp
{
    public const string AppId = "io.github.dvd_castro.TrayceMonitor.Panel";
    private readonly string _settingsPath = XdgPaths.SettingsFile();
    private readonly Autostart _autostart;
    private LinuxSettings _s;
    private bool _building;
    private Adw.ApplicationWindow? _win;
    private Gtk.Picture? _ring;
    private Gtk.Label? _head, _sub;
    private readonly Dictionary<int, Adw.ActionRow> _rows = new();
    private readonly Dictionary<int, Gtk.LevelBar> _bars = new();
    private readonly Dictionary<string, (Adw.ActionRow Row, Gtk.LevelBar Bar)> _aiRows = new();
    private Adw.PreferencesGroup? _aiGroup;
    private string? _agyIconPath;
    private LinuxSampler? _sampler;
    private GpuProbe? _gpu;
    private AntigravityProbe? _antigravity;
    private ExtraAiQuotaProbe? _extraAi;
    private readonly TrayPresenter _presenter = new();
    private uint _timer;

    public PanelApp()
    {
        _autostart = new Autostart(XdgPaths.AutostartDir(), Autostart.ExecLineFor(Environment.ProcessPath, Environment.GetCommandLineArgs().FirstOrDefault()));
        _s = LinuxSettings.Load(_settingsPath);
        _s.StartWithSystem = _autostart.IsEnabled();
    }

    public int Run()
    {
        var app = Adw.Application.New(AppId, Gio.ApplicationFlags.DefaultFlags);
        app.OnActivate += (_, _) => { if (_win is null) Build(app); _win!.Present(); };
        return app.RunWithSynchronizationContext(null);
    }

    private void Build(Adw.Application app)
    {
        _building = true;
        InstallCss();
        _agyIconPath = FindAntigravityIcon();
        _gpu = GpuProbe.Default();
        _antigravity = new AntigravityProbe();
        _antigravity.Start();
        _extraAi = new ExtraAiQuotaProbe();
        _extraAi.Start();
        _sampler = new LinuxSampler(gpu: _gpu, antigravity: _antigravity, extraAi: _extraAi);
        _sampler.Sample();

        var win = Adw.ApplicationWindow.New(app);
        _win = win;
        win.SetTitle("Trayce Monitor");
        win.SetDefaultSize(400, 700);

        var page = Adw.PreferencesPage.New();

        var top = Adw.PreferencesGroup.New();
        var box = Gtk.Box.New(Gtk.Orientation.Vertical, 6);
        box.SetHalign(Gtk.Align.Center);
        _ring = Gtk.Picture.New();
        _ring.SetSizeRequest(64, 64);
        _ring.SetCanShrink(false);
        _head = Gtk.Label.New("Coletando…");
        _head.AddCssClass("title-2");
        _sub = Gtk.Label.New("");
        _sub.AddCssClass("dim-label");
        box.Append(_ring); box.Append(_head); box.Append(_sub);
        top.Add(box);
        page.Add(top);

        var reads = Adw.PreferencesGroup.New();
        reads.SetTitle("Leituras");
        reads.SetDescription("Ao vivo, a cada 1 s, enquanto esta janela estiver aberta.");
        foreach (var (id, name) in new[] { (TrayPresenter.IdCpu, "CPU"), (TrayPresenter.IdMem, "Memória"), (TrayPresenter.IdGpu, "GPU"), (TrayPresenter.IdDisk, "Disco"), (TrayPresenter.IdNet, "Rede"), (TrayPresenter.IdLat, "Latência") })
        {
            var row = Adw.ActionRow.New();
            row.SetTitle(name);
            row.SetSubtitle("—");
            row.SetVisible(id != TrayPresenter.IdLat || _s.LatencyEnabled);
            if (id is TrayPresenter.IdCpu or TrayPresenter.IdMem or TrayPresenter.IdGpu)
            {
                var bar = Gtk.LevelBar.NewForInterval(0, 100);
                bar.SetValue(0);
                bar.SetValign(Gtk.Align.Center);
                bar.SetSizeRequest(90, -1);
                row.AddSuffix(bar);
                _bars[id] = bar;
            }
            reads.Add(row);
            _rows[id] = row;
        }
        page.Add(reads);

        var aiGroup = Adw.PreferencesGroup.New();
        aiGroup.SetTitle("Limites de IA");
        aiGroup.SetDescription("Cotas restantes via CLI · atualiza a cada 3 min.");
        aiGroup.SetVisible(false);
        AddAiRow(aiGroup, "agy_g5", "Gemini · 5 horas", _agyIconPath);
        AddAiRow(aiGroup, "agy_gw", "Gemini · Semanal", _agyIconPath);
        AddAiRow(aiGroup, "agy_t5", "Claude e GPT · 5 horas", _agyIconPath);
        AddAiRow(aiGroup, "agy_tw", "Claude e GPT · Semanal", _agyIconPath);
        AddAiRow(aiGroup, "claude_5h", "Claude Code · 5 horas", null);
        AddAiRow(aiGroup, "claude_wk", "Claude Code · Semanal", null);
        AddAiRow(aiGroup, "claude_fable_5h", "Claude Fable · 5 horas", null);
        AddAiRow(aiGroup, "codex_5h", "Codex · 5 horas", null);
        AddAiRow(aiGroup, "codex_wk", "Codex · Semanal", null);
        AddAiRow(aiGroup, "grok", "Grok", null);
        _aiGroup = aiGroup;
        page.Add(aiGroup);

        var set = Adw.PreferencesGroup.New();
        set.SetTitle("Ajustes");
        set.Add(Switch("Modo discreto", "Esconde números e nomes; só palavras como Normal e Alta.", _s.Discreet, v => _s.Discreet = v));
        set.Add(Switch("Iniciar com o sistema", "Abre o Trayce Monitor ao entrar na sessão.", _s.StartWithSystem, v => { _s.StartWithSystem = v; _autostart.Set(v); }));
        set.Add(Switch("Medir latência", "Roteador e internet, a cada 2 s. Desligado por padrão.", _s.LatencyEnabled, v => { _s.LatencyEnabled = v; if (_rows.TryGetValue(TrayPresenter.IdLat, out var r)) r.SetVisible(v); }));
        set.Add(Switch("Alerta de GPU quente", "Notificação do sistema quando a temperatura passa do limite.", _s.AlertsEnabled, v => _s.AlertsEnabled = v));
        var combo = Adw.ComboRow.New();
        combo.SetTitle("O anel mostra");
        combo.SetModel(Gtk.StringList.New([
            "CPU",
            "Memória",
            "GPU",
            "Antigravity · Gemini (5h)",
            "Antigravity · Claude e GPT (5h)",
            "Claude · 5h",
            "Claude · Fable (5h)",
            "Grok",
            "Codex · 5h",
        ]));
        combo.SetSelected((uint)_s.RingMetric);
        combo.OnNotify += (_, e) => { if (!_building && e.Pspec.GetName() == "selected") { _s.RingMetric = (RingMetric)combo.GetSelected(); Save(); } };
        set.Add(combo);
        var theme = Adw.ComboRow.New();
        theme.SetTitle("Barra do sistema");
        theme.SetSubtitle("Cor do anel: escolha clara se a barra do seu tema for clara.");
        theme.SetModel(Gtk.StringList.New(["Escura", "Clara"]));
        theme.SetSelected(_s.BarTheme == "light" ? 1u : 0u);
        theme.OnNotify += (_, e) => { if (!_building && e.Pspec.GetName() == "selected") { _s.BarTheme = theme.GetSelected() == 1 ? "light" : "dark"; Save(); } };
        set.Add(theme);
        page.Add(set);

        var view = Adw.ToolbarView.New();
        view.AddTopBar(Adw.HeaderBar.New());
        view.SetContent(page);
        win.SetContent(view);

        var keys = Gtk.EventControllerKey.New();
        keys.OnKeyPressed += (_, a) => { if (a.Keyval == 65307 /* GDK_KEY_Escape */) { win.Close(); return true; } return false; };
        win.AddController(keys);
        win.OnCloseRequest += (_, _) => { if (_timer != 0) GLib.Functions.SourceRemove(_timer); _extraAi?.Dispose(); _antigravity?.Dispose(); _gpu?.Dispose(); _win = null; return false; };

        _timer = GLib.Functions.TimeoutAdd(0, 1000, () => { Refresh(); return true; });
        Refresh();
        _building = false;
    }

    private Adw.SwitchRow Switch(string title, string subtitle, bool on, Action<bool> set)
    {
        var row = Adw.SwitchRow.New();
        row.SetTitle(title); row.SetSubtitle(subtitle); row.SetActive(on);
        row.OnNotify += (_, e) => { if (!_building && e.Pspec.GetName() == "active") { set(row.GetActive()); Save(); } };
        return row;
    }

    private void Save() { try { _s.Save(_settingsPath); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    private void Refresh()
    {
        if (_sampler is null || _ring is null) return;
        var snap = _sampler.Sample();
        var c = _presenter.Build(snap, Mode.Live, new(_s.RingMetric, _s.Discreet, _s.StartWithSystem));
        var px = RingTexture.Make(64, c, _s.BarTheme == "light");
        _ring.SetPaintable(px);
        _head!.SetLabel(c.Menu[0].Label);
        _sub!.SetLabel(c.Menu[1].Label);
        var present = new HashSet<int>();
        foreach (var e in c.Menu)
        {
            present.Add(e.Id);
            if (!_rows.TryGetValue(e.Id, out var row)) continue;
            int i = e.Label.IndexOf(": ", StringComparison.Ordinal);
            row.SetSubtitle(i >= 0 ? e.Label[(i + 2)..] : e.Label);
        }
        SetBar(TrayPresenter.IdCpu, snap.Cpu); SetBar(TrayPresenter.IdMem, snap.MemPercent); SetBar(TrayPresenter.IdGpu, snap.Gpu);

        var agy = snap.Antigravity;
        var ex = snap.ExtraAi;
        bool anyAi = false;
        anyAi |= UpdateAiRow("agy_g5", agy.Gemini5hPct);
        anyAi |= UpdateAiRow("agy_gw", agy.GeminiWeeklyPct);
        anyAi |= UpdateAiRow("agy_t5", agy.ThirdParty5hPct);
        anyAi |= UpdateAiRow("agy_tw", agy.ThirdPartyWeeklyPct);
        anyAi |= UpdateAiRow("claude_5h", ex.Claude5hPct);
        anyAi |= UpdateAiRow("claude_wk", ex.ClaudeWeeklyPct);
        anyAi |= UpdateAiRow("claude_fable_5h", ex.ClaudeFable5hPct);
        anyAi |= UpdateAiRow("codex_5h", ex.Codex5hPct);
        anyAi |= UpdateAiRow("codex_wk", ex.CodexWeeklyPct);
        anyAi |= UpdateAiRow("grok", ex.GrokRemainingPct);
        _aiGroup?.SetVisible(anyAi);
    }

    private void AddAiRow(Adw.PreferencesGroup group, string key, string title, string? iconPath)
    {
        var row = Adw.ActionRow.New();
        row.SetTitle(title);
        row.SetSubtitle("—");
        row.SetVisible(false);
        if (iconPath is not null)
        {
            var img = Gtk.Image.NewFromFile(iconPath);
            img.SetPixelSize(24);
            img.SetValign(Gtk.Align.Center);
            row.AddPrefix(img);
        }
        var bar = Gtk.LevelBar.NewForInterval(0, 100);
        bar.SetValue(0);
        bar.SetValign(Gtk.Align.Center);
        bar.SetSizeRequest(110, -1);
        bar.AddCssClass("quota-bar");
        row.AddSuffix(bar);
        group.Add(row);
        _aiRows[key] = (row, bar);
    }

    private bool UpdateAiRow(string key, double remainingPct)
    {
        if (!_aiRows.TryGetValue(key, out var item)) return false;
        if (double.IsNaN(remainingPct))
        {
            item.Row.SetVisible(false);
            return false;
        }
        double clamped = Math.Clamp(remainingPct, 0, 100);
        item.Row.SetVisible(true);
        if (_s.Discreet)
        {
            item.Row.SetSubtitle(clamped <= 5 ? "Esgotada" : clamped <= 25 ? "Baixa" : "Normal");
            item.Bar.SetVisible(false);
        }
        else
        {
            item.Row.SetSubtitle($"{Format.Percent(clamped)} restante");
            item.Bar.SetVisible(true);
            item.Bar.SetValue(clamped);
            item.Bar.RemoveCssClass("quota-good");
            item.Bar.RemoveCssClass("quota-warn");
            item.Bar.RemoveCssClass("quota-low");
            item.Bar.AddCssClass(clamped >= 50 ? "quota-good" : clamped >= 25 ? "quota-warn" : "quota-low");
        }
        return true;
    }

    private static string? FindAntigravityIcon()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrEmpty(home)) return null;
        foreach (var rel in new[]
        {
            ".local/share/icons/hicolor/512x512/apps/antigravity-app.png",
            ".local/share/icons/hicolor/256x256/apps/antigravity-app.png",
            ".local/share/icons/hicolor/128x128/apps/antigravity-app.png",
        })
        {
            string p = Path.Combine(home, rel);
            if (File.Exists(p)) return p;
        }
        return null;
    }

    private static void InstallCss()
    {
        var display = Gdk.Display.GetDefault();
        if (display is null) return;
        var css = Gtk.CssProvider.New();
        css.LoadFromString("""
            levelbar.quota-bar trough {
                min-height: 8px;
                border-radius: 99px;
            }
            levelbar.quota-bar block.filled {
                border-radius: 99px;
            }
            levelbar.quota-good block.filled {
                background-color: #26a269;
            }
            levelbar.quota-warn block.filled {
                background-color: #e5a50a;
            }
            levelbar.quota-low block.filled {
                background-color: #c01c28;
            }
            """);
        Gtk.StyleContext.AddProviderForDisplay(display, css, 600 /* GTK_STYLE_PROVIDER_PRIORITY_APPLICATION */);
    }

    private void SetBar(int id, double pct)
    {
        if (!_bars.TryGetValue(id, out var bar)) return;
        bar.SetVisible(!_s.Discreet && !double.IsNaN(pct));
        if (!double.IsNaN(pct)) bar.SetValue(Math.Clamp(pct, 0, 100));
    }
}

internal static class RingTexture
{
    /// <summary>O mesmo anel do indicador (RingIcon.Render), como textura do GTK. Pixels BGRA, alfa direto.</summary>
    public static Gdk.MemoryTexture Make(int size, TrayContent c, bool lightBar)
    {
        uint[] px = TrayceMonitor.RingIcon.Render(size, c.RingLevel, c.Band, lightBar ? RingPalette.LightBar : RingPalette.DarkBar);
        var bytes = new byte[px.Length * 4];
        System.Buffer.BlockCopy(px, 0, bytes, 0, bytes.Length); // uint little-endian = B, G, R, A na memoria
        return Gdk.MemoryTexture.New(size, size, Gdk.MemoryFormat.B8g8r8a8, GLib.Bytes.New(bytes), (nuint)(size * 4));
    }
}

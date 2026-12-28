#[cfg(not(feature = "panel"))]
pub fn run() -> i32 {
    eprintln!(
        "O painel GTK4/libadwaita nao foi habilitado neste binario (recompile com --features panel)."
    );
    1
}

#[cfg(feature = "panel")]
pub fn run() -> i32 {
    use std::cell::RefCell;
    use std::rc::Rc;
    use std::time::Duration;

    use gtk4::glib;
    use gtk4::prelude::*;
    use libadwaita as adw;
    use adw::prelude::*;
    use trayce_core::ai_quota::AiQuotaProbe;
    use trayce_core::autostart::Autostart;
    use trayce_core::collectors::{FsRoot, LinuxSampler};
    use trayce_core::format;
    use trayce_core::gpu::GpuProbe;
    use trayce_core::palette::RingPalette;
    use trayce_core::presenter::{
        ID_CPU, ID_DISK, ID_GPU, ID_LAT, ID_MEM, ID_NET, Mode, PresenterOptions, RingMetric,
        TrayPresenter,
    };
    use trayce_core::ring_icon;
    use trayce_core::settings::{LinuxSettings, XdgPaths};

    const APP_ID: &str = "io.github.dvd_castro.TrayceMonitor.Panel";

    let app = adw::Application::builder().application_id(APP_ID).build();

    app.connect_activate(|app| {
        let settings_path = XdgPaths::settings_file();
        let exe_str = std::env::current_exe()
            .ok()
            .map(|p| Autostart::exec_arg(&p.to_string_lossy()))
            .unwrap_or_else(|| "trayce-monitor-rs".to_string());
        let autostart = Rc::new(Autostart::new(XdgPaths::autostart_dir(), exe_str));
        let mut initial = LinuxSettings::load(&settings_path);
        initial.start_with_system = autostart.is_enabled();
        let settings = Rc::new(RefCell::new(initial));
        let building = Rc::new(RefCell::new(true));

        let ai_quota = Rc::new(AiQuotaProbe::new());
        let sampler = Rc::new(RefCell::new(LinuxSampler::new(
            FsRoot::default(),
            GpuProbe::discover(),
        )));
        let _ = sampler.borrow_mut().sample_with_ai(None, Some(&ai_quota));
        let presenter = Rc::new(RefCell::new(TrayPresenter::new()));

        let win = adw::ApplicationWindow::builder()
            .application(app)
            .title("Trayce Monitor")
            .default_width(400)
            .default_height(700)
            .build();

        let page = adw::PreferencesPage::new();

        // Topo: anel + cabecalho
        let top = adw::PreferencesGroup::new();
        let top_box = gtk4::Box::new(gtk4::Orientation::Vertical, 6);
        top_box.set_halign(gtk4::Align::Center);
        let ring = gtk4::Picture::new();
        ring.set_size_request(64, 64);
        ring.set_can_shrink(false);
        let head = gtk4::Label::new(Some("Coletando…"));
        head.add_css_class("title-2");
        let sub = gtk4::Label::new(Some(""));
        sub.add_css_class("dim-label");
        top_box.append(&ring);
        top_box.append(&head);
        top_box.append(&sub);
        top.add(&top_box);
        page.add(&top);

        // Leituras
        let reads = adw::PreferencesGroup::builder()
            .title("Leituras")
            .description("Ao vivo, a cada 1 s, enquanto esta janela estiver aberta.")
            .build();
        let mut rows: Vec<(i32, adw::ActionRow)> = Vec::new();
        let mut bars: Vec<(i32, gtk4::LevelBar)> = Vec::new();
        for (id, name) in [
            (ID_CPU, "CPU"),
            (ID_MEM, "Memória"),
            (ID_GPU, "GPU"),
            (ID_DISK, "Disco"),
            (ID_NET, "Rede"),
            (ID_LAT, "Latência"),
        ] {
            let row = adw::ActionRow::builder().title(name).subtitle("—").build();
            if id == ID_LAT {
                row.set_visible(settings.borrow().latency_enabled);
            }
            if matches!(id, ID_CPU | ID_MEM | ID_GPU) {
                let bar = gtk4::LevelBar::for_interval(0.0, 100.0);
                bar.set_valign(gtk4::Align::Center);
                bar.set_size_request(90, -1);
                row.add_suffix(&bar);
                bars.push((id, bar));
            }
            reads.add(&row);
            rows.push((id, row));
        }
        page.add(&reads);

        if let Some(display) = gtk4::gdk::Display::default() {
            let css = gtk4::CssProvider::new();
            css.load_from_string(
                "@keyframes trayce-shimmer { \
                    0% { background-position: -220px 0; } \
                    100% { background-position: 220px 0; } \
                 } \
                 .shimmer-pill { \
                    border-radius: 99px; \
                    min-height: 10px; \
                    background-color: alpha(currentColor, 0.08); \
                    background-image: linear-gradient(90deg, transparent 0%, alpha(currentColor, 0.14) 50%, transparent 100%); \
                    background-size: 220px 100%; \
                    background-repeat: no-repeat; \
                    animation: trayce-shimmer 1.25s linear infinite; \
                 } \
                 levelbar.quota-bar trough { min-height: 8px; border-radius: 99px; } \
                 levelbar.quota-bar block.filled { border-radius: 99px; } \
                 levelbar.quota-good block.filled { background-color: #26a269; } \
                 levelbar.quota-warn block.filled { background-color: #e5a50a; } \
                 levelbar.quota-low block.filled { background-color: #c01c28; }",
            );
            gtk4::style_context_add_provider_for_display(
                &display,
                &css,
                gtk4::STYLE_PROVIDER_PRIORITY_APPLICATION,
            );
        }

        let agy_icon = find_antigravity_icon();
        let ai_group = adw::PreferencesGroup::builder()
            .title("Limites de IA")
            .description("Cotas restantes via CLI · atualiza a cada 3 min.")
            .visible(true)
            .build();
        let mut skeleton_rows: Vec<adw::ActionRow> = Vec::new();
        for width in [120, 96] {
            let skel = adw::ActionRow::builder().title("").visible(true).build();
            let title_skel = gtk4::Box::new(gtk4::Orientation::Horizontal, 0);
            title_skel.set_size_request(width, 12);
            title_skel.set_valign(gtk4::Align::Center);
            title_skel.add_css_class("shimmer-pill");
            skel.add_prefix(&title_skel);
            let bar_skel = gtk4::Box::new(gtk4::Orientation::Horizontal, 0);
            bar_skel.set_size_request(110, 8);
            bar_skel.set_valign(gtk4::Align::Center);
            bar_skel.add_css_class("shimmer-pill");
            skel.add_suffix(&bar_skel);
            ai_group.add(&skel);
            skeleton_rows.push(skel);
        }
        let mut ai_rows: Vec<(&'static str, adw::ActionRow, gtk4::LevelBar)> = Vec::new();
        for (key, title, use_agy_icon) in [
            ("agy_g5", "Gemini · 5 horas", true),
            ("agy_gw", "Gemini · Semanal", true),
            ("agy_t5", "Claude e GPT · 5 horas", true),
            ("agy_tw", "Claude e GPT · Semanal", true),
            ("claude_5h", "Claude Code · 5 horas", false),
            ("claude_wk", "Claude Code · Semanal", false),
            ("claude_fable_5h", "Claude Fable · 5 horas", false),
            ("codex_5h", "Codex · 5 horas", false),
            ("codex_wk", "Codex · Semanal", false),
            ("grok", "Grok", false),
        ] {
            let row = adw::ActionRow::builder()
                .title(title)
                .subtitle("—")
                .visible(false)
                .build();
            if use_agy_icon {
                if let Some(ref icon_path) = agy_icon {
                    let img = gtk4::Image::from_file(icon_path);
                    img.set_pixel_size(24);
                    img.set_valign(gtk4::Align::Center);
                    row.add_prefix(&img);
                }
            }
            let bar = gtk4::LevelBar::for_interval(0.0, 100.0);
            bar.set_valign(gtk4::Align::Center);
            bar.set_size_request(110, -1);
            bar.add_css_class("quota-bar");
            row.add_suffix(&bar);
            ai_group.add(&row);
            ai_rows.push((key, row, bar));
        }
        page.add(&ai_group);

        // Ajustes
        let set_group = adw::PreferencesGroup::builder().title("Ajustes").build();
        let save = {
            let path = settings_path.clone();
            let settings = Rc::clone(&settings);
            Rc::new(move || {
                let _ = settings.borrow().save(&path);
            })
        };

        let discreet_row = adw::SwitchRow::builder()
            .title("Modo discreto")
            .subtitle("Esconde números e nomes; só palavras como Normal e Alta.")
            .active(settings.borrow().discreet)
            .build();
        {
            let building = Rc::clone(&building);
            let settings = Rc::clone(&settings);
            let save = Rc::clone(&save);
            discreet_row.connect_active_notify(move |r| {
                if !*building.borrow() {
                    settings.borrow_mut().discreet = r.is_active();
                    save();
                }
            });
        }
        set_group.add(&discreet_row);

        let autostart_row = adw::SwitchRow::builder()
            .title("Iniciar com o sistema")
            .subtitle("Abre o Trayce Monitor ao entrar na sessão.")
            .active(settings.borrow().start_with_system)
            .build();
        {
            let building = Rc::clone(&building);
            let settings = Rc::clone(&settings);
            let autostart = Rc::clone(&autostart);
            let save = Rc::clone(&save);
            autostart_row.connect_active_notify(move |r| {
                if !*building.borrow() {
                    let on = r.is_active();
                    settings.borrow_mut().start_with_system = on;
                    let _ = autostart.set(on);
                    save();
                }
            });
        }
        set_group.add(&autostart_row);

        let lat_row = adw::SwitchRow::builder()
            .title("Medir latência")
            .subtitle("Roteador e internet, a cada 2 s. Desligado por padrão.")
            .active(settings.borrow().latency_enabled)
            .build();
        {
            let building = Rc::clone(&building);
            let settings = Rc::clone(&settings);
            let save = Rc::clone(&save);
            let lat_action_row = rows
                .iter()
                .find(|(id, _)| *id == ID_LAT)
                .map(|(_, r)| r.clone());
            lat_row.connect_active_notify(move |r| {
                if !*building.borrow() {
                    let on = r.is_active();
                    settings.borrow_mut().latency_enabled = on;
                    if let Some(row) = &lat_action_row {
                        row.set_visible(on);
                    }
                    save();
                }
            });
        }
        set_group.add(&lat_row);

        let alert_row = adw::SwitchRow::builder()
            .title("Alerta de GPU quente")
            .subtitle("Notificação do sistema quando a temperatura passa do limite.")
            .active(settings.borrow().alerts_enabled)
            .build();
        {
            let building = Rc::clone(&building);
            let settings = Rc::clone(&settings);
            let save = Rc::clone(&save);
            alert_row.connect_active_notify(move |r| {
                if !*building.borrow() {
                    settings.borrow_mut().alerts_enabled = r.is_active();
                    save();
                }
            });
        }
        set_group.add(&alert_row);

        let metric_model = gtk4::StringList::new(&[
            "CPU",
            "Memória",
            "GPU",
            "Antigravity · Gemini (5h)",
            "Antigravity · Claude e GPT (5h)",
            "Claude · 5h",
            "Claude · Fable (5h)",
            "Grok",
            "Codex · 5h",
        ]);
        let metric_row = adw::ComboRow::builder()
            .title("O anel mostra")
            .model(&metric_model)
            .selected(match settings.borrow().ring_metric {
                RingMetric::Cpu => 0,
                RingMetric::Memory => 1,
                RingMetric::Gpu => 2,
                RingMetric::AgyGemini5h => 3,
                RingMetric::Agy3p5h => 4,
                RingMetric::Claude5h => 5,
                RingMetric::ClaudeFable5h => 6,
                RingMetric::Grok => 7,
                RingMetric::Codex5h => 8,
            })
            .build();
        {
            let building = Rc::clone(&building);
            let settings = Rc::clone(&settings);
            let save = Rc::clone(&save);
            metric_row.connect_selected_notify(move |r| {
                if !*building.borrow() {
                    settings.borrow_mut().ring_metric = match r.selected() {
                        1 => RingMetric::Memory,
                        2 => RingMetric::Gpu,
                        3 => RingMetric::AgyGemini5h,
                        4 => RingMetric::Agy3p5h,
                        5 => RingMetric::Claude5h,
                        6 => RingMetric::ClaudeFable5h,
                        7 => RingMetric::Grok,
                        8 => RingMetric::Codex5h,
                        _ => RingMetric::Cpu,
                    };
                    save();
                }
            });
        }
        set_group.add(&metric_row);

        let theme_model = gtk4::StringList::new(&["Escura", "Clara"]);
        let theme_row = adw::ComboRow::builder()
            .title("Barra do sistema")
            .subtitle("Cor do anel: escolha clara se a barra do seu tema for clara.")
            .model(&theme_model)
            .selected(if settings.borrow().bar_theme == "light" {
                1
            } else {
                0
            })
            .build();
        {
            let building = Rc::clone(&building);
            let settings = Rc::clone(&settings);
            let save = Rc::clone(&save);
            theme_row.connect_selected_notify(move |r| {
                if !*building.borrow() {
                    settings.borrow_mut().bar_theme = if r.selected() == 1 {
                        "light".to_string()
                    } else {
                        "dark".to_string()
                    };
                    save();
                }
            });
        }
        set_group.add(&theme_row);
        page.add(&set_group);

        let view = adw::ToolbarView::new();
        view.add_top_bar(&adw::HeaderBar::new());
        view.set_content(Some(&page));
        win.set_content(Some(&view));

        let key_ctrl = gtk4::EventControllerKey::new();
        let win_weak = win.downgrade();
        key_ctrl.connect_key_pressed(move |_, key, _, _| {
            if key == gtk4::gdk::Key::Escape {
                if let Some(w) = win_weak.upgrade() {
                    w.close();
                }
                return glib::Propagation::Stop;
            }
            glib::Propagation::Proceed
        });
        win.add_controller(key_ctrl);

        let refresh = {
            let sampler = Rc::clone(&sampler);
            let ai_quota = Rc::clone(&ai_quota);
            let presenter = Rc::clone(&presenter);
            let settings = Rc::clone(&settings);
            let ring = ring.clone();
            let head = head.clone();
            let sub = sub.clone();
            let rows = rows.clone();
            let bars = bars.clone();
            let ai_group = ai_group.clone();
            let ai_rows = ai_rows.clone();
            let skeleton_rows = skeleton_rows.clone();
            move || {
                let snap = sampler.borrow_mut().sample_with_ai(None, Some(&ai_quota));
                let s = settings.borrow();
                let c = presenter.borrow_mut().build(
                    &snap,
                    Mode::Live,
                    PresenterOptions {
                        metric: s.ring_metric,
                        discreet: s.discreet,
                        autostart_on: s.start_with_system,
                    },
                );
                let pal = if s.bar_theme == "light" {
                    RingPalette::LIGHT_BAR
                } else {
                    RingPalette::DARK_BAR
                };
                let bgra = ring_icon::render_bgra(64, c.ring_level, c.band, pal);
                let bytes = glib::Bytes::from_owned(bgra);
                let tex = gtk4::gdk::MemoryTexture::new(
                    64,
                    64,
                    gtk4::gdk::MemoryFormat::B8g8r8a8,
                    &bytes,
                    64 * 4,
                );
                ring.set_paintable(Some(&tex));
                head.set_label(&c.menu[0].label);
                sub.set_label(&c.menu[1].label);
                for (id, row) in &rows {
                    if let Some(entry) = c.menu.iter().find(|e| e.id == *id) {
                        let sub_text = entry
                            .label
                            .split_once(": ")
                            .map(|(_, rest)| rest)
                            .unwrap_or(&entry.label);
                        row.set_subtitle(sub_text);
                    }
                }
                for (id, bar) in &bars {
                    let pct = match *id {
                        ID_CPU => snap.cpu,
                        ID_MEM => snap.mem_percent,
                        ID_GPU => snap.gpu,
                        _ => f64::NAN,
                    };
                    bar.set_visible(!s.discreet && !pct.is_nan());
                    if !pct.is_nan() {
                        bar.set_value(pct.clamp(0.0, 100.0));
                    }
                }
                let mut any_ai = false;
                for (key, row, bar) in &ai_rows {
                    let val = match *key {
                        "agy_g5" => snap.agy_gemini_5h_pct,
                        "agy_gw" => snap.agy_gemini_weekly_pct,
                        "agy_t5" => snap.agy_3p_5h_pct,
                        "agy_tw" => snap.agy_3p_weekly_pct,
                        "claude_5h" => snap.claude_5h_pct,
                        "claude_wk" => snap.claude_weekly_pct,
                        "claude_fable_5h" => snap.claude_fable_5h_pct,
                        "codex_5h" => snap.codex_5h_pct,
                        "codex_wk" => snap.codex_weekly_pct,
                        "grok" => snap.grok_remaining_pct,
                        _ => f64::NAN,
                    };
                    if val.is_nan() {
                        row.set_visible(false);
                        continue;
                    }
                    any_ai = true;
                    let clamped = val.clamp(0.0, 100.0);
                    row.set_visible(true);
                    if s.discreet {
                        row.set_subtitle(if clamped <= 5.0 {
                            "Esgotada"
                        } else if clamped <= 25.0 {
                            "Baixa"
                        } else {
                            "Normal"
                        });
                        bar.set_visible(false);
                    } else {
                        row.set_subtitle(&format!("{} restante", format::percent(clamped)));
                        bar.set_visible(true);
                        bar.set_value(clamped);
                        bar.remove_css_class("quota-good");
                        bar.remove_css_class("quota-warn");
                        bar.remove_css_class("quota-low");
                        bar.add_css_class(if clamped >= 50.0 {
                            "quota-good"
                        } else if clamped >= 25.0 {
                            "quota-warn"
                        } else {
                            "quota-low"
                        });
                    }
                }
                let loading = ai_quota.is_loading();
                for skel in &skeleton_rows {
                    skel.set_visible(loading && !any_ai);
                }
                ai_group.set_visible(any_ai || loading);
            }
        };

        refresh();
        *building.borrow_mut() = false;

        let refresh_cb = refresh;
        glib::timeout_add_local(Duration::from_secs(1), move || {
            refresh_cb();
            glib::ControlFlow::Continue
        });

        win.present();
    });

    app.run().value()
}

#[cfg(feature = "panel")]
fn find_antigravity_icon() -> Option<std::path::PathBuf> {
    let home = std::env::var_os("HOME").map(std::path::PathBuf::from)?;
    for rel in [
        ".local/share/icons/hicolor/512x512/apps/antigravity-app.png",
        ".local/share/icons/hicolor/256x256/apps/antigravity-app.png",
        ".local/share/icons/hicolor/128x128/apps/antigravity-app.png",
    ] {
        let p = home.join(rel);
        if p.is_file() {
            return Some(p);
        }
    }
    None
}

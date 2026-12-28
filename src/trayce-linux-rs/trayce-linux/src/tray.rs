use std::process::Command;
use std::sync::{Arc, Mutex};
use std::thread;
use std::time::{Duration, Instant};

use ksni::menu::{CheckmarkItem, MenuItem, StandardItem};
use ksni::{Icon, ToolTip, Tray, TrayService};
use trayce_core::ai_quota::AiQuotaProbe;
use trayce_core::alert_tracker::AlertTracker;
use trayce_core::autostart::Autostart;
use trayce_core::collectors::{FsRoot, LinuxSampler};
use trayce_core::contract::SystemSnapshot;
use trayce_core::gpu::GpuProbe;
use trayce_core::latency::LatencyProbe;
use trayce_core::palette::RingPalette;
use trayce_core::presenter::{
    MenuKind, Mode, PresenterOptions, TrayContent, TrayPresenter,
};
use trayce_core::ring_icon;
use trayce_core::settings::{LinuxSettings, XdgPaths};

use crate::notify;

struct SharedState {
    settings: LinuxSettings,
    mode: Mode,
    content: TrayContent,
    icon_pixmap: Vec<Icon>,
    autostart: Autostart,
}

struct TrayceTray {
    state: Arc<Mutex<SharedState>>,
    settings_path: std::path::PathBuf,
}

pub fn panel_command() -> Command {
    if let Ok(exe) = std::env::current_exe() {
        let sibling = exe.with_file_name("trayce-panel-rs");
        if sibling.exists() {
            return Command::new(sibling);
        }
    }
    Command::new("trayce-panel-rs")
}

impl TrayceTray {
    fn save_settings(&self, s: &LinuxSettings) {
        let _ = s.save(&self.settings_path);
    }

    fn spawn_panel(&self) {
        let _ = panel_command().spawn();
    }
}

impl Tray for TrayceTray {
    fn id(&self) -> String {
        "trayce-monitor".to_string()
    }

    fn title(&self) -> String {
        let st = self.state.lock().unwrap();
        st.content.title.clone()
    }

    fn icon_name(&self) -> String {
        String::new()
    }

    fn icon_pixmap(&self) -> Vec<Icon> {
        let st = self.state.lock().unwrap();
        st.icon_pixmap.clone()
    }

    fn tool_tip(&self) -> ToolTip {
        let st = self.state.lock().unwrap();
        ToolTip {
            icon_name: String::new(),
            icon_pixmap: Vec::new(),
            title: st.content.title.clone(),
            description: st.content.label.clone(),
        }
    }

    fn activate(&mut self, _x: i32, _y: i32) {
        self.spawn_panel();
    }

    fn menu(&self) -> Vec<MenuItem<Self>> {
        let st = self.state.lock().unwrap();
        let mut items = Vec::with_capacity(st.content.menu.len());
        for entry in &st.content.menu {
            match entry.kind {
                MenuKind::Separator => items.push(MenuItem::Separator),
                MenuKind::Info => {
                    items.push(
                        StandardItem {
                            label: entry.label.clone(),
                            enabled: true,
                            ..Default::default()
                        }
                        .into(),
                    );
                }
                MenuKind::Action => {
                    let key = entry.action_key.unwrap_or("");
                    items.push(
                        StandardItem {
                            label: entry.label.clone(),
                            activate: Box::new(move |this: &mut Self| match key {
                                "open" => this.spawn_panel(),
                                "pause" => {
                                    let mut s = this.state.lock().unwrap();
                                    s.mode = if s.mode == Mode::Paused {
                                        Mode::Live
                                    } else {
                                        Mode::Paused
                                    };
                                }
                                "quit" => std::process::exit(0),
                                _ => {}
                            }),
                            ..Default::default()
                        }
                        .into(),
                    );
                }
                MenuKind::Toggle => {
                    let key = entry.action_key.unwrap_or("");
                    items.push(
                        CheckmarkItem {
                            label: entry.label.clone(),
                            checked: entry.checked,
                            activate: Box::new(move |this: &mut Self| {
                                let mut s = this.state.lock().unwrap();
                                match key {
                                    "discreet" => {
                                        s.settings.discreet = !s.settings.discreet;
                                        this.save_settings(&s.settings);
                                    }
                                    "autostart" => {
                                        let next = !s.autostart.is_enabled();
                                        let _ = s.autostart.set(next);
                                        s.settings.start_with_system = next;
                                        this.save_settings(&s.settings);
                                    }
                                    _ => {}
                                }
                            }),
                            ..Default::default()
                        }
                        .into(),
                    );
                }
            }
        }
        items
    }
}

fn make_icons(content: &TrayContent, light_bar: bool) -> Vec<Icon> {
    let pal = if light_bar {
        RingPalette::LIGHT_BAR
    } else {
        RingPalette::DARK_BAR
    };
    let size = 24usize;
    vec![Icon {
        width: size as i32,
        height: size as i32,
        data: ring_icon::render_argb_be(size, content.ring_level, content.band, pal),
    }]
}

pub fn run() {
    let settings_path = XdgPaths::settings_file();
    let exe_str = std::env::current_exe()
        .ok()
        .map(|p| Autostart::exec_arg(&p.to_string_lossy()))
        .unwrap_or_else(|| "trayce-monitor-rs".to_string());
    let autostart = Autostart::new(XdgPaths::autostart_dir(), exe_str);
    let mut settings = LinuxSettings::load(&settings_path);
    settings.start_with_system = autostart.is_enabled();

    let mut presenter = TrayPresenter::new();
    let initial = presenter.build(
        &SystemSnapshot::empty(),
        Mode::Collecting,
        PresenterOptions {
            metric: settings.ring_metric,
            discreet: settings.discreet,
            autostart_on: settings.start_with_system,
        },
    );
    let initial_icons = make_icons(&initial, settings.bar_theme == "light");

    let shared = Arc::new(Mutex::new(SharedState {
        settings: settings.clone(),
        mode: Mode::Collecting,
        content: initial,
        icon_pixmap: initial_icons,
        autostart,
    }));

    let tray = TrayceTray {
        state: Arc::clone(&shared),
        settings_path: settings_path.clone(),
    };
    let service = TrayService::new(tray);
    let handle = service.handle();
    service.spawn();

    eprintln!("trayce-monitor-rs iniciado (SNI)");

    let mut sampler = LinuxSampler::new(FsRoot::default(), GpuProbe::discover());
    let mut latency = LatencyProbe::new();
    let ai_quota = AiQuotaProbe::new();
    latency.set_enabled(settings.latency_enabled);
    let mut alerts = AlertTracker::new();
    let mut last_snap = sampler.sample_with_ai(Some(&latency), Some(&ai_quota));
    let mut settings_mtime = std::fs::metadata(&settings_path)
        .and_then(|m| m.modified())
        .ok();

    loop {
        let interval = {
            let st = shared.lock().unwrap();
            Duration::from_millis(st.settings.interval_ms.clamp(1000, 5000) as u64)
        };
        thread::sleep(interval);

        // Relê settings.json se o painel tiver salvado alteracoes.
        if let Ok(mtime) = std::fs::metadata(&settings_path).and_then(|m| m.modified()) {
            if Some(mtime) != settings_mtime {
                settings_mtime = Some(mtime);
                let reloaded = LinuxSettings::load(&settings_path);
                let mut st = shared.lock().unwrap();
                let autostart_on = st.autostart.is_enabled();
                st.settings = reloaded;
                st.settings.start_with_system = autostart_on;
                latency.set_enabled(st.settings.latency_enabled);
                presenter.reset();
            }
        }

        let paused = {
            let st = shared.lock().unwrap();
            st.mode == Mode::Paused
        };
        ai_quota.set_paused(paused);
        if !paused {
            last_snap = sampler.sample_with_ai(Some(&latency), Some(&ai_quota));
        }

        let alert_msg = {
            let st = shared.lock().unwrap();
            alerts.update(
                last_snap.gpu_temp_c,
                Instant::now(),
                &st.settings,
                st.settings.discreet,
            )
        };
        if let Some(msg) = alert_msg {
            notify::send_alert(&msg);
        }

        {
            let mut st = shared.lock().unwrap();
            if st.mode == Mode::Collecting && !last_snap.cpu.is_nan() {
                st.mode = Mode::Live;
            }
            let opts = PresenterOptions {
                metric: st.settings.ring_metric,
                discreet: st.settings.discreet,
                autostart_on: st.autostart.is_enabled(),
            };
            let content = presenter.build(&last_snap, st.mode, opts);
            let light = st.settings.bar_theme == "light";
            st.icon_pixmap = make_icons(&content, light);
            st.content = content;
        }
        handle.update(|_| {});
    }
}

use serde::{Deserialize, Serialize};

use crate::ai_quota::AntigravityQuota;
use crate::bands::{Band, BandTracker, Bands};
use crate::contract::SystemSnapshot;
use crate::format;

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
pub enum RingMetric {
    Cpu,
    Memory,
    Gpu,
    AgyGemini5h,
    Agy3p5h,
    Claude5h,
    ClaudeFable5h,
    Grok,
    Codex5h,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum MenuKind {
    Info,
    Action,
    Toggle,
    Separator,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct MenuEntry {
    pub id: i32,
    pub kind: MenuKind,
    pub label: String,
    pub action_key: Option<&'static str>,
    pub checked: bool,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Mode {
    Collecting,
    Live,
    Paused,
}

#[derive(Debug, Clone)]
pub struct TrayContent {
    pub ring_level: i32,
    pub band: Band,
    pub mode: Mode,
    pub label: String,
    pub title: String,
    pub menu: Vec<MenuEntry>,
}

#[derive(Debug, Clone, Copy)]
pub struct PresenterOptions {
    pub metric: RingMetric,
    pub discreet: bool,
    pub autostart_on: bool,
}

impl Default for PresenterOptions {
    fn default() -> Self {
        Self {
            metric: RingMetric::Cpu,
            discreet: false,
            autostart_on: false,
        }
    }
}

pub const HOT_CPU_TEMP_C: f64 = 80.0;
pub const HOT_GPU_TEMP_C: f64 = 80.0;
pub const HOT_NVME_TEMP_C: f64 = 70.0;
pub const ID_HEADER: i32 = 1;
pub const ID_SUB: i32 = 2;
pub const ID_CPU: i32 = 3;
pub const ID_MEM: i32 = 4;
pub const ID_GPU: i32 = 5;
pub const ID_DISK: i32 = 6;
pub const ID_NET: i32 = 7;
pub const ID_LAT: i32 = 8;
pub const ID_SEP1: i32 = 9;
pub const ID_OPEN: i32 = 10;
pub const ID_PAUSE: i32 = 11;
pub const ID_DISCREET: i32 = 12;
pub const ID_AUTOSTART: i32 = 13;
pub const ID_SEP2: i32 = 14;
pub const ID_QUIT: i32 = 15;
pub const ID_AI_QUOTA: i32 = 16;
pub const ID_GROK_QUOTA: i32 = 17;
pub const ID_CLAUDE_QUOTA: i32 = 18;
pub const ID_CODEX_QUOTA: i32 = 19;
pub const ID_SEP_AI: i32 = 20;
pub const ID_CLAUDE_FABLE_QUOTA: i32 = 21;

pub struct TrayPresenter {
    ring: BandTracker,
}

impl Default for TrayPresenter {
    fn default() -> Self {
        Self::new()
    }
}

impl TrayPresenter {
    pub fn new() -> Self {
        Self {
            ring: BandTracker::new(),
        }
    }

    pub fn reset(&mut self) {
        self.ring.update(f64::NAN);
    }

    pub fn build(&mut self, s: &SystemSnapshot, mode: Mode, o: PresenterOptions) -> TrayContent {
        let is_quota = is_quota_metric(o.metric);
        let raw = pick(s, o.metric);
        let ring_value = if is_quota && !raw.is_nan() {
            (100.0 - raw).clamp(0.0, 100.0)
        } else {
            raw
        };
        let no_ring = mode != Mode::Live || ring_value.is_nan();
        let band = if no_ring {
            self.ring.update(f64::NAN);
            Band::NoData
        } else {
            self.ring.update(ring_value)
        };
        let level = if no_ring {
            -1
        } else {
            Bands::ring_level(ring_value)
        };
        let name = metric_name(o.metric);
        let label = match mode {
            Mode::Paused => "Pausado".to_string(),
            Mode::Collecting => "…".to_string(),
            Mode::Live => {
                if o.discreet {
                    if is_quota {
                        quota_word(raw).to_string()
                    } else {
                        word(band).to_string()
                    }
                } else if any_hot(s) {
                    format!("{} 🔥", format::percent(raw))
                } else {
                    format::percent(raw)
                }
            }
        };
        let menu = build_menu(s, mode, o, band, name);
        let title = title_text(s, mode, o, band, name);
        TrayContent {
            ring_level: level,
            band,
            mode,
            label,
            title,
            menu,
        }
    }
}

pub fn word(b: Band) -> &'static str {
    match b {
        Band::Critical => "Crítica",
        Band::High => "Alta",
        Band::NoData => "—",
        Band::Normal => "Normal",
    }
}

fn is_hot(temp_c: f64, limit_c: f64) -> bool {
    !temp_c.is_nan() && temp_c > limit_c
}

fn any_hot(s: &SystemSnapshot) -> bool {
    is_hot(s.cpu_temp_c, HOT_CPU_TEMP_C)
        || is_hot(s.gpu_temp_c, HOT_GPU_TEMP_C)
        || is_hot(s.nvme_temp_c, HOT_NVME_TEMP_C)
}

fn temp_text(temp_c: f64, limit_c: f64) -> String {
    if is_hot(temp_c, limit_c) {
        format!("{} 🔥", format::temperature(temp_c))
    } else {
        format::temperature(temp_c)
    }
}

pub fn is_quota_metric(m: RingMetric) -> bool {
    !matches!(m, RingMetric::Cpu | RingMetric::Memory | RingMetric::Gpu)
}

pub fn metric_name(m: RingMetric) -> &'static str {
    match m {
        RingMetric::Memory => "Memória",
        RingMetric::Gpu => "GPU",
        RingMetric::AgyGemini5h => "Gemini (5h)",
        RingMetric::Agy3p5h => "AGY Claude/GPT (5h)",
        RingMetric::Claude5h => "Claude (5h)",
        RingMetric::ClaudeFable5h => "Claude Fable (5h)",
        RingMetric::Grok => "Grok",
        RingMetric::Codex5h => "Codex (5h)",
        RingMetric::Cpu => "CPU",
    }
}

fn quota_word(remaining_pct: f64) -> &'static str {
    if remaining_pct.is_nan() {
        "—"
    } else if remaining_pct <= 5.0 {
        "Esgotada"
    } else if remaining_pct <= 25.0 {
        "Baixa"
    } else {
        "Normal"
    }
}

fn format_pair(name: &str, h5: f64, wk: f64, discreet: bool) -> String {
    if discreet {
        let min = if h5.is_nan() {
            wk
        } else if wk.is_nan() {
            h5
        } else {
            h5.min(wk)
        };
        return format!("{name}: {}", quota_word(min));
    }
    let mut parts = Vec::new();
    if !h5.is_nan() {
        parts.push(format!("{} (5h)", format::percent(h5)));
    }
    if !wk.is_nan() {
        parts.push(format!("{} (sem)", format::percent(wk)));
    }
    if parts.is_empty() {
        format!("{name}: —")
    } else {
        format!("{name}: {}", parts.join(" · "))
    }
}

fn format_antigravity(q: AntigravityQuota, discreet: bool) -> String {
    if discreet {
        return format!("Antigravity: {}", quota_word(q.min_known_pct()));
    }
    let mut parts = Vec::new();
    if !q.gemini_5h_pct.is_nan() || !q.gemini_weekly_pct.is_nan() {
        let mut g = Vec::new();
        if !q.gemini_5h_pct.is_nan() {
            g.push(format!("{} (5h)", format::percent(q.gemini_5h_pct)));
        }
        if !q.gemini_weekly_pct.is_nan() {
            g.push(format!("{} (sem)", format::percent(q.gemini_weekly_pct)));
        }
        parts.push(format!("Gemini {}", g.join(" · ")));
    }
    if !q.third_party_5h_pct.is_nan() || !q.third_party_weekly_pct.is_nan() {
        let tp = if q.third_party_5h_pct.is_nan() {
            q.third_party_weekly_pct
        } else {
            q.third_party_5h_pct
        };
        parts.push(format!("3P {}", format::percent(tp)));
    }
    if parts.is_empty() {
        "Antigravity: —".to_string()
    } else {
        format!("Antigravity: {}", parts.join(" | "))
    }
}

fn pick(s: &SystemSnapshot, m: RingMetric) -> f64 {
    match m {
        RingMetric::Memory => s.mem_percent,
        RingMetric::Gpu => s.gpu,
        RingMetric::AgyGemini5h => s.agy_gemini_5h_pct,
        RingMetric::Agy3p5h => s.agy_3p_5h_pct,
        RingMetric::Claude5h => s.claude_5h_pct,
        RingMetric::ClaudeFable5h => s.claude_fable_5h_pct,
        RingMetric::Grok => s.grok_remaining_pct,
        RingMetric::Codex5h => s.codex_5h_pct,
        RingMetric::Cpu => s.cpu,
    }
}

fn active(a: f64, b: f64) -> bool {
    (!a.is_nan() && a >= 1024.0) || (!b.is_nan() && b >= 1024.0)
}

fn lat_word(ms: f64) -> &'static str {
    if ms.is_nan() {
        "—"
    } else if ms < 50.0 {
        "Boa"
    } else if ms < 150.0 {
        "Alta"
    } else {
        "Muito alta"
    }
}

fn line(name: &str, live: bool, discreet: bool, value: String, b: Band) -> String {
    if !live {
        return format!("{name}: —");
    }
    if discreet {
        return format!("{name}: {}", word(b));
    }
    match b {
        Band::Critical => format!("{name}: {value} · Crítica"),
        Band::High => format!("{name}: {value} · Alta"),
        _ => format!("{name}: {value}"),
    }
}

fn title_text(s: &SystemSnapshot, mode: Mode, o: PresenterOptions, band: Band, name: &str) -> String {
    match mode {
        Mode::Paused => return "Trayce Monitor, pausado".to_string(),
        Mode::Collecting => return "Trayce Monitor, coletando".to_string(),
        Mode::Live => {}
    }
    let head = match band {
        Band::Critical => format!("{name} crítica"),
        Band::High => format!("{name} alta"),
        _ => "Tudo normal".to_string(),
    };
    if o.discreet {
        return format!("Trayce Monitor, {head}");
    }
    format::clip(
        &format!(
            "Trayce Monitor, CPU {}, memória {}, GPU {}",
            format::percent(s.cpu),
            format::percent(s.mem_percent),
            format::percent(s.gpu)
        ),
        125,
    )
}

fn build_menu(
    s: &SystemSnapshot,
    mode: Mode,
    o: PresenterOptions,
    band: Band,
    name: &str,
) -> Vec<MenuEntry> {
    let live = mode == Mode::Live;
    let d = o.discreet;
    let mut m = Vec::with_capacity(15);
    let head = if !live {
        if mode == Mode::Paused {
            "Pausado".to_string()
        } else {
            "Coletando…".to_string()
        }
    } else {
        match band {
            Band::Critical => format!("{name} crítica"),
            Band::High => format!("{name} alta"),
            _ => "Tudo normal".to_string(),
        }
    };
    let sub = if !live {
        if mode == Mode::Paused {
            "Mostrando o último valor".to_string()
        } else {
            "Aguarde um instante".to_string()
        }
    } else if d {
        "Modo discreto".to_string()
    } else if matches!(band, Band::High | Band::Critical) {
        format!("{} de uso · ao vivo", format::percent(pick(s, o.metric)))
    } else {
        "Nada perto do limite · ao vivo".to_string()
    };

    m.push(MenuEntry {
        id: ID_HEADER,
        kind: MenuKind::Info,
        label: head,
        action_key: None,
        checked: false,
    });
    m.push(MenuEntry {
        id: ID_SUB,
        kind: MenuKind::Info,
        label: sub,
        action_key: None,
        checked: false,
    });
    let cv = if s.cpu_temp_c.is_nan() {
        format::percent(s.cpu)
    } else {
        format!(
            "{} · {}",
            format::percent(s.cpu),
            temp_text(s.cpu_temp_c, HOT_CPU_TEMP_C)
        )
    };
    m.push(MenuEntry {
        id: ID_CPU,
        kind: MenuKind::Info,
        label: line("CPU", live, d, cv, Bands::of(s.cpu)),
        action_key: None,
        checked: false,
    });
    m.push(MenuEntry {
        id: ID_MEM,
        kind: MenuKind::Info,
        label: line(
            "Memória",
            live,
            d,
            format!(
                "{} ({})",
                format::percent(s.mem_percent),
                format::memory(s.mem_used_gb, s.mem_total_gb)
            ),
            Bands::of(s.mem_percent),
        ),
        action_key: None,
        checked: false,
    });
    let gpu_label = if s.gpu.is_nan() && live {
        "GPU: sem medição".to_string()
    } else {
        let gv = if s.gpu_temp_c.is_nan() {
            format::percent(s.gpu)
        } else {
            format!(
                "{} · {}",
                format::percent(s.gpu),
                temp_text(s.gpu_temp_c, HOT_GPU_TEMP_C)
            )
        };
        line("GPU", live, d, gv, Bands::of(s.gpu))
    };
    m.push(MenuEntry {
        id: ID_GPU,
        kind: MenuKind::Info,
        label: gpu_label,
        action_key: None,
        checked: false,
    });
    let disk_label = if !live {
        "Disco: —".to_string()
    } else if d {
        format!(
            "Disco: {}",
            if active(s.disk_read_bps, s.disk_write_bps) {
                "Ativo"
            } else {
                "Normal"
            }
        )
    } else if s.nvme_temp_c.is_nan() {
        format!(
            "Disco: ↓ {} · ↑ {}",
            format::rate(s.disk_read_bps),
            format::rate(s.disk_write_bps)
        )
    } else {
        format!(
            "Disco: ↓ {} · ↑ {} · {}",
            format::rate(s.disk_read_bps),
            format::rate(s.disk_write_bps),
            temp_text(s.nvme_temp_c, HOT_NVME_TEMP_C)
        )
    };
    m.push(MenuEntry {
        id: ID_DISK,
        kind: MenuKind::Info,
        label: disk_label,
        action_key: None,
        checked: false,
    });
    let net_label = if !live {
        "Rede: —".to_string()
    } else if d {
        format!(
            "Rede: {}",
            if active(s.net_rx_bps, s.net_tx_bps) {
                "Ativa"
            } else {
                "Parada"
            }
        )
    } else {
        format!(
            "Rede: ↓ {} · ↑ {}",
            format::rate(s.net_rx_bps),
            format::rate(s.net_tx_bps)
        )
    };
    m.push(MenuEntry {
        id: ID_NET,
        kind: MenuKind::Info,
        label: net_label,
        action_key: None,
        checked: false,
    });
    if s.latency_enabled {
        let lat_label = if !live {
            "Latência: —".to_string()
        } else if d {
            format!("Latência: {}", lat_word(s.gateway_ms))
        } else {
            format!(
                "Latência: roteador {} · internet {}",
                format::latency(s.gateway_ms),
                format::latency(s.internet_ms)
            )
        };
        m.push(MenuEntry {
            id: ID_LAT,
            kind: MenuKind::Info,
            label: lat_label,
            action_key: None,
            checked: false,
        });
    }
    let agy = s.antigravity();
    let ex = s.extra_ai();
    if agy.has_any() || ex.has_claude() || ex.has_claude_fable() || ex.has_codex() || ex.has_grok() {
        m.push(MenuEntry {
            id: ID_SEP_AI,
            kind: MenuKind::Separator,
            label: String::new(),
            action_key: None,
            checked: false,
        });
    }
    if agy.has_any() {
        m.push(MenuEntry {
            id: ID_AI_QUOTA,
            kind: MenuKind::Info,
            label: if live {
                format_antigravity(agy, d)
            } else {
                "Antigravity: —".to_string()
            },
            action_key: None,
            checked: false,
        });
    }
    if ex.has_claude() {
        m.push(MenuEntry {
            id: ID_CLAUDE_QUOTA,
            kind: MenuKind::Info,
            label: if live {
                format_pair("Claude", ex.claude_5h_pct, ex.claude_weekly_pct, d)
            } else {
                "Claude: —".to_string()
            },
            action_key: None,
            checked: false,
        });
    }
    if ex.has_claude_fable() {
        m.push(MenuEntry {
            id: ID_CLAUDE_FABLE_QUOTA,
            kind: MenuKind::Info,
            label: if !live {
                "Claude Fable: —".to_string()
            } else if d {
                format!("Claude Fable: {}", quota_word(ex.claude_fable_5h_pct))
            } else {
                format!("Claude Fable: {} (5h)", format::percent(ex.claude_fable_5h_pct))
            },
            action_key: None,
            checked: false,
        });
    }
    if ex.has_codex() {
        m.push(MenuEntry {
            id: ID_CODEX_QUOTA,
            kind: MenuKind::Info,
            label: if live {
                format_pair("Codex", ex.codex_5h_pct, ex.codex_weekly_pct, d)
            } else {
                "Codex: —".to_string()
            },
            action_key: None,
            checked: false,
        });
    }
    if ex.has_grok() {
        m.push(MenuEntry {
            id: ID_GROK_QUOTA,
            kind: MenuKind::Info,
            label: if !live {
                "Grok: —".to_string()
            } else if d {
                format!("Grok: {}", quota_word(ex.grok_remaining_pct))
            } else {
                format!("Grok: {} restante", format::percent(ex.grok_remaining_pct))
            },
            action_key: None,
            checked: false,
        });
    }
    m.push(MenuEntry {
        id: ID_SEP1,
        kind: MenuKind::Separator,
        label: String::new(),
        action_key: None,
        checked: false,
    });
    m.push(MenuEntry {
        id: ID_OPEN,
        kind: MenuKind::Action,
        label: "Abrir painel".to_string(),
        action_key: Some("open"),
        checked: false,
    });
    m.push(MenuEntry {
        id: ID_PAUSE,
        kind: MenuKind::Action,
        label: if mode == Mode::Paused {
            "Retomar atualização".to_string()
        } else {
            "Pausar atualização".to_string()
        },
        action_key: Some("pause"),
        checked: false,
    });
    m.push(MenuEntry {
        id: ID_DISCREET,
        kind: MenuKind::Toggle,
        label: "Modo discreto".to_string(),
        action_key: Some("discreet"),
        checked: o.discreet,
    });
    m.push(MenuEntry {
        id: ID_AUTOSTART,
        kind: MenuKind::Toggle,
        label: "Iniciar com o sistema".to_string(),
        action_key: Some("autostart"),
        checked: o.autostart_on,
    });
    m.push(MenuEntry {
        id: ID_SEP2,
        kind: MenuKind::Separator,
        label: String::new(),
        action_key: None,
        checked: false,
    });
    m.push(MenuEntry {
        id: ID_QUIT,
        kind: MenuKind::Action,
        label: "Sair do Trayce Monitor".to_string(),
        action_key: Some("quit"),
        checked: false,
    });
    m
}

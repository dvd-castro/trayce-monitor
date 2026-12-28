use chrono::{DateTime, Utc};
use serde::{Deserialize, Serialize};

use crate::ai_quota::{AntigravityQuota, ExtraAiQuotas};

pub const SCHEMA_VERSION: i32 = 1;

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "lowercase")]
pub enum SnapshotState {
    Ok,
    Collecting,
    Paused,
    Offline,
    Error,
}

#[derive(Debug, Clone, Copy)]
pub struct SystemSnapshot {
    pub cpu: f64,
    pub mem_percent: f64,
    pub mem_used_gb: f64,
    pub mem_total_gb: f64,
    pub gpu: f64,
    pub gpu_temp_c: f64,
    pub cpu_temp_c: f64,
    pub nvme_temp_c: f64,
    pub disk_read_bps: f64,
    pub disk_write_bps: f64,
    pub net_rx_bps: f64,
    pub net_tx_bps: f64,
    pub latency_enabled: bool,
    pub internet_ms: f64,
    pub gateway_ms: f64,
    pub agy_gemini_5h_pct: f64,
    pub agy_gemini_weekly_pct: f64,
    pub agy_3p_5h_pct: f64,
    pub agy_3p_weekly_pct: f64,
    pub grok_remaining_pct: f64,
    pub claude_5h_pct: f64,
    pub claude_weekly_pct: f64,
    pub claude_fable_5h_pct: f64,
    pub codex_5h_pct: f64,
    pub codex_weekly_pct: f64,
}

impl Default for SystemSnapshot {
    fn default() -> Self {
        Self::empty()
    }
}

impl SystemSnapshot {
    pub fn empty() -> Self {
        Self {
            cpu: f64::NAN,
            mem_percent: f64::NAN,
            mem_used_gb: f64::NAN,
            mem_total_gb: f64::NAN,
            gpu: f64::NAN,
            gpu_temp_c: f64::NAN,
            cpu_temp_c: f64::NAN,
            nvme_temp_c: f64::NAN,
            disk_read_bps: f64::NAN,
            disk_write_bps: f64::NAN,
            net_rx_bps: f64::NAN,
            net_tx_bps: f64::NAN,
            latency_enabled: false,
            internet_ms: f64::NAN,
            gateway_ms: f64::NAN,
            agy_gemini_5h_pct: f64::NAN,
            agy_gemini_weekly_pct: f64::NAN,
            agy_3p_5h_pct: f64::NAN,
            agy_3p_weekly_pct: f64::NAN,
            grok_remaining_pct: f64::NAN,
            claude_5h_pct: f64::NAN,
            claude_weekly_pct: f64::NAN,
            claude_fable_5h_pct: f64::NAN,
            codex_5h_pct: f64::NAN,
            codex_weekly_pct: f64::NAN,
        }
    }

    pub fn antigravity(&self) -> AntigravityQuota {
        AntigravityQuota {
            gemini_5h_pct: self.agy_gemini_5h_pct,
            gemini_weekly_pct: self.agy_gemini_weekly_pct,
            third_party_5h_pct: self.agy_3p_5h_pct,
            third_party_weekly_pct: self.agy_3p_weekly_pct,
        }
    }

    pub fn extra_ai(&self) -> ExtraAiQuotas {
        ExtraAiQuotas {
            grok_remaining_pct: self.grok_remaining_pct,
            claude_5h_pct: self.claude_5h_pct,
            claude_weekly_pct: self.claude_weekly_pct,
            claude_fable_5h_pct: self.claude_fable_5h_pct,
            codex_5h_pct: self.codex_5h_pct,
            codex_weekly_pct: self.codex_weekly_pct,
        }
    }
}

#[derive(Debug, Clone, Default, Serialize, Deserialize, PartialEq)]
#[serde(rename_all = "camelCase")]
pub struct LatencyV1 {
    pub enabled: bool,
    pub internet_ms: Option<f64>,
    pub gateway_ms: Option<f64>,
}

#[derive(Debug, Clone, Serialize, Deserialize, PartialEq)]
#[serde(rename_all = "camelCase")]
pub struct HistoryV1 {
    pub step_sec: i32,
    pub cpu: Vec<Option<f64>>,
    pub mem: Vec<Option<f64>>,
    pub gpu: Vec<Option<f64>>,
    pub disk: Vec<Option<f64>>,
    pub net: Vec<Option<f64>>,
    pub latency: Vec<Option<f64>>,
}

impl Default for HistoryV1 {
    fn default() -> Self {
        Self {
            step_sec: 1,
            cpu: Vec::new(),
            mem: Vec::new(),
            gpu: Vec::new(),
            disk: Vec::new(),
            net: Vec::new(),
            latency: Vec::new(),
        }
    }
}

#[derive(Debug, Clone, Serialize, Deserialize, PartialEq)]
#[serde(rename_all = "camelCase")]
pub struct SnapshotV1 {
    pub schema: i32,
    pub ts: String,
    pub seq: i64,
    pub interval_ms: i32,
    pub state: SnapshotState,
    pub cpu: Option<f64>,
    pub mem_percent: Option<f64>,
    pub mem_used_gb: Option<f64>,
    pub mem_total_gb: Option<f64>,
    pub gpu: Option<f64>,
    pub gpu_temp_c: Option<f64>,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub cpu_temp_c: Option<f64>,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub nvme_temp_c: Option<f64>,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub agy_gemini_5h_pct: Option<f64>,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub agy_gemini_weekly_pct: Option<f64>,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub agy_3p_5h_pct: Option<f64>,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub agy_3p_weekly_pct: Option<f64>,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub grok_remaining_pct: Option<f64>,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub claude_5h_pct: Option<f64>,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub claude_weekly_pct: Option<f64>,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub claude_fable_5h_pct: Option<f64>,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub codex_5h_pct: Option<f64>,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub codex_weekly_pct: Option<f64>,
    pub disk_read_bps: Option<f64>,
    pub disk_write_bps: Option<f64>,
    pub net_rx_bps: Option<f64>,
    pub net_tx_bps: Option<f64>,
    pub latency: LatencyV1,
    pub history: HistoryV1,
}

fn finite_opt(v: f64) -> Option<f64> {
    if v.is_finite() {
        Some(v)
    } else {
        None
    }
}

fn opt_f64(v: Option<f64>) -> f64 {
    v.unwrap_or(f64::NAN)
}

impl SnapshotV1 {
    pub fn from_snapshot(
        s: &SystemSnapshot,
        state: SnapshotState,
        seq: i64,
        ts: DateTime<Utc>,
        interval_ms: i32,
        history: Option<HistoryV1>,
    ) -> Self {
        Self {
            schema: SCHEMA_VERSION,
            ts: ts.format("%Y-%m-%dT%H:%M:%SZ").to_string(),
            seq,
            interval_ms,
            state,
            cpu: finite_opt(s.cpu),
            mem_percent: finite_opt(s.mem_percent),
            mem_used_gb: finite_opt(s.mem_used_gb),
            mem_total_gb: finite_opt(s.mem_total_gb),
            gpu: finite_opt(s.gpu),
            gpu_temp_c: finite_opt(s.gpu_temp_c),
            cpu_temp_c: finite_opt(s.cpu_temp_c),
            nvme_temp_c: finite_opt(s.nvme_temp_c),
            agy_gemini_5h_pct: finite_opt(s.agy_gemini_5h_pct),
            agy_gemini_weekly_pct: finite_opt(s.agy_gemini_weekly_pct),
            agy_3p_5h_pct: finite_opt(s.agy_3p_5h_pct),
            agy_3p_weekly_pct: finite_opt(s.agy_3p_weekly_pct),
            grok_remaining_pct: finite_opt(s.grok_remaining_pct),
            claude_5h_pct: finite_opt(s.claude_5h_pct),
            claude_weekly_pct: finite_opt(s.claude_weekly_pct),
            claude_fable_5h_pct: finite_opt(s.claude_fable_5h_pct),
            codex_5h_pct: finite_opt(s.codex_5h_pct),
            codex_weekly_pct: finite_opt(s.codex_weekly_pct),
            disk_read_bps: finite_opt(s.disk_read_bps),
            disk_write_bps: finite_opt(s.disk_write_bps),
            net_rx_bps: finite_opt(s.net_rx_bps),
            net_tx_bps: finite_opt(s.net_tx_bps),
            latency: LatencyV1 {
                enabled: s.latency_enabled,
                internet_ms: finite_opt(s.internet_ms),
                gateway_ms: finite_opt(s.gateway_ms),
            },
            history: history.unwrap_or_default(),
        }
    }

    pub fn to_system(&self) -> SystemSnapshot {
        SystemSnapshot {
            cpu: opt_f64(self.cpu),
            mem_percent: opt_f64(self.mem_percent),
            mem_used_gb: opt_f64(self.mem_used_gb),
            mem_total_gb: opt_f64(self.mem_total_gb),
            gpu: opt_f64(self.gpu),
            gpu_temp_c: opt_f64(self.gpu_temp_c),
            cpu_temp_c: opt_f64(self.cpu_temp_c),
            nvme_temp_c: opt_f64(self.nvme_temp_c),
            disk_read_bps: opt_f64(self.disk_read_bps),
            disk_write_bps: opt_f64(self.disk_write_bps),
            net_rx_bps: opt_f64(self.net_rx_bps),
            net_tx_bps: opt_f64(self.net_tx_bps),
            latency_enabled: self.latency.enabled,
            internet_ms: opt_f64(self.latency.internet_ms),
            gateway_ms: opt_f64(self.latency.gateway_ms),
            agy_gemini_5h_pct: opt_f64(self.agy_gemini_5h_pct),
            agy_gemini_weekly_pct: opt_f64(self.agy_gemini_weekly_pct),
            agy_3p_5h_pct: opt_f64(self.agy_3p_5h_pct),
            agy_3p_weekly_pct: opt_f64(self.agy_3p_weekly_pct),
            grok_remaining_pct: opt_f64(self.grok_remaining_pct),
            claude_5h_pct: opt_f64(self.claude_5h_pct),
            claude_weekly_pct: opt_f64(self.claude_weekly_pct),
            claude_fable_5h_pct: opt_f64(self.claude_fable_5h_pct),
            codex_5h_pct: opt_f64(self.codex_5h_pct),
            codex_weekly_pct: opt_f64(self.codex_weekly_pct),
        }
    }

    pub fn to_json(&self, indented: bool) -> String {
        if indented {
            serde_json::to_string_pretty(self).unwrap_or_default()
        } else {
            serde_json::to_string(self).unwrap_or_default()
        }
    }

    pub fn try_parse(json: &str) -> Option<Self> {
        if json.trim().is_empty() {
            return None;
        }
        let s: Self = serde_json::from_str(json).ok()?;
        if s.schema == SCHEMA_VERSION {
            Some(s)
        } else {
            None
        }
    }
}

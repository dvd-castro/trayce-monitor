use std::time::{Duration, Instant};

use crate::format;
use crate::settings::LinuxSettings;

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct AlertMessage {
    pub title: String,
    pub body: String,
}

pub struct AlertTracker {
    armed: bool,
    muted_until: Option<Instant>,
}

impl Default for AlertTracker {
    fn default() -> Self {
        Self::new()
    }
}

impl AlertTracker {
    pub const HYSTERESIS: f64 = 5.0;
    pub const SNOOZE_FOR: Duration = Duration::from_secs(3600);

    pub fn new() -> Self {
        Self {
            armed: true,
            muted_until: None,
        }
    }

    pub fn is_muted(&self, now: Instant) -> bool {
        self.muted_until.is_some_and(|u| now < u)
    }

    pub fn silence(&mut self, now: Instant) {
        self.muted_until = Some(now + Self::SNOOZE_FOR);
    }

    pub fn update(
        &mut self,
        gpu_temp_c: f64,
        now: Instant,
        s: &LinuxSettings,
        discreet: bool,
    ) -> Option<AlertMessage> {
        if gpu_temp_c.is_nan() {
            return None;
        }
        if gpu_temp_c <= s.alert_temp_c as f64 - Self::HYSTERESIS {
            self.armed = true;
        }
        if !s.alerts_enabled || !self.armed || gpu_temp_c < s.alert_temp_c as f64 {
            return None;
        }
        self.armed = false;
        if self.is_muted(now) {
            return None;
        }
        let body = if discreet {
            "A temperatura da GPU passou do limite.".to_string()
        } else {
            format!(
                "{} · limite {} °C",
                format::temperature(gpu_temp_c),
                s.alert_temp_c
            )
        };
        Some(AlertMessage {
            title: "GPU quente".to_string(),
            body,
        })
    }
}

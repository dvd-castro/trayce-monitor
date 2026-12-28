use std::fs::{self, File};
use std::io::Write;
use std::os::unix::fs::PermissionsExt;
use std::path::{Path, PathBuf};

use serde::{Deserialize, Serialize};

use crate::presenter::RingMetric;

pub struct XdgPaths;

impl XdgPaths {
    pub fn config_home() -> PathBuf {
        if let Ok(x) = std::env::var("XDG_CONFIG_HOME") {
            if !x.is_empty() && Path::new(&x).is_absolute() {
                return PathBuf::from(x);
            }
        }
        let home = std::env::var("HOME").unwrap_or_else(|_| "/tmp".to_string());
        PathBuf::from(home).join(".config")
    }

    pub fn app_config_dir() -> PathBuf {
        Self::config_home().join("trayce-monitor")
    }

    pub fn settings_file() -> PathBuf {
        Self::app_config_dir().join("settings.json")
    }

    pub fn autostart_dir() -> PathBuf {
        Self::config_home().join("autostart")
    }
}

#[derive(Debug, Clone, Serialize, Deserialize, PartialEq, Eq)]
#[serde(rename_all = "camelCase", default)]
pub struct LinuxSettings {
    pub interval_ms: i32,
    pub latency_enabled: bool,
    pub discreet: bool,
    pub ring_metric: RingMetric,
    pub bar_theme: String,
    pub start_with_system: bool,
    pub alerts_enabled: bool,
    pub alert_temp_c: i32,
}

impl Default for LinuxSettings {
    fn default() -> Self {
        Self {
            interval_ms: 1000,
            latency_enabled: false,
            discreet: false,
            ring_metric: RingMetric::Cpu,
            bar_theme: "dark".to_string(),
            start_with_system: false,
            alerts_enabled: true,
            alert_temp_c: 90,
        }
    }
}

impl LinuxSettings {
    pub fn normalize(&mut self) -> bool {
        let mut changed = false;
        let i = self.interval_ms.clamp(1000, 5000);
        if i != self.interval_ms {
            self.interval_ms = i;
            changed = true;
        }
        if self.bar_theme != "dark" && self.bar_theme != "light" {
            self.bar_theme = "dark".to_string();
            changed = true;
        }
        let t = self.alert_temp_c.clamp(60, 110);
        if t != self.alert_temp_c {
            self.alert_temp_c = t;
            changed = true;
        }
        changed
    }

    pub fn parse(json: Option<&str>) -> Self {
        let mut s = json
            .filter(|t| !t.trim().is_empty())
            .and_then(|t| serde_json::from_str::<Self>(t).ok())
            .unwrap_or_default();
        s.normalize();
        s
    }

    pub fn to_json(&self) -> String {
        serde_json::to_string_pretty(self).unwrap_or_default()
    }

    pub fn load(path: &Path) -> Self {
        let text = fs::read_to_string(path).ok();
        Self::parse(text.as_deref())
    }

    pub fn save(&self, path: &Path) -> std::io::Result<()> {
        if let Some(dir) = path.parent() {
            fs::create_dir_all(dir)?;
        }
        let tmp = path.with_extension("json.tmp");
        let mut f = File::create(&tmp)?;
        let _ = fs::set_permissions(&tmp, fs::Permissions::from_mode(0o600));
        f.write_all(self.to_json().as_bytes())?;
        f.sync_all()?;
        fs::rename(tmp, path)?;
        Ok(())
    }
}

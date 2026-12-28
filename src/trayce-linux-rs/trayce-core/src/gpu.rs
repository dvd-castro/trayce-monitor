use std::fs;
use std::path::PathBuf;

/// Leitor leve de GPU via sysfs (AMD `gpu_busy_percent` + `hwmon/temp1_input`).
/// Sem driver adicional e sem abrir bibliotecas pesadas quando não há GPU suportada.
pub struct GpuProbe {
    busy_path: Option<PathBuf>,
    temp_path: Option<PathBuf>,
}

impl GpuProbe {
    pub fn discover() -> Option<Self> {
        let drm = fs::read_dir("/sys/class/drm").ok()?;
        for entry in drm.flatten() {
            let name = entry.file_name();
            let name = name.to_string_lossy();
            if !name.starts_with("card") || name.contains('-') {
                continue;
            }
            let dev = entry.path().join("device");
            let busy = dev.join("gpu_busy_percent");
            let busy_path = busy.exists().then_some(busy);
            let mut temp_path = None;
            if let Ok(hwmon_dir) = fs::read_dir(dev.join("hwmon")) {
                for h in hwmon_dir.flatten() {
                    let t = h.path().join("temp1_input");
                    if t.exists() {
                        temp_path = Some(t);
                        break;
                    }
                }
            }
            if busy_path.is_some() || temp_path.is_some() {
                return Some(Self {
                    busy_path,
                    temp_path,
                });
            }
        }
        None
    }

    pub fn read(&self) -> (f64, f64) {
        let usage = self
            .busy_path
            .as_ref()
            .and_then(|p| fs::read_to_string(p).ok())
            .and_then(|s| s.trim().parse::<f64>().ok())
            .map(|v| v.clamp(0.0, 100.0))
            .unwrap_or(f64::NAN);
        let temp_c = self
            .temp_path
            .as_ref()
            .and_then(|p| fs::read_to_string(p).ok())
            .and_then(|s| s.trim().parse::<f64>().ok())
            .map(|milli| milli / 1000.0)
            .unwrap_or(f64::NAN);
        (usage, temp_c)
    }
}

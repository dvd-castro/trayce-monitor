use std::fs;
use std::path::Path;

use crate::collectors::FsRoot;

#[derive(Debug, Clone, Copy)]
pub struct SystemTemps {
    pub cpu_temp_c: f64,
    pub nvme_temp_c: f64,
}

impl SystemTemps {
    pub fn none() -> Self {
        Self {
            cpu_temp_c: f64::NAN,
            nvme_temp_c: f64::NAN,
        }
    }
}

/// Reads CPU and NVMe temperatures from `/sys/class/hwmon` without root or extra drivers.
/// Discovers sensor paths once at construction so each tick only reads the cached files.
pub struct HwmonTempReader {
    cpu_path: Option<String>,
    nvme_paths: Vec<String>,
}

impl HwmonTempReader {
    pub fn discover(fs: &FsRoot) -> Self {
        let dir = fs.path("sys/class/hwmon");
        let Ok(entries) = fs::read_dir(&dir) else {
            return Self {
                cpu_path: None,
                nvme_paths: Vec::new(),
            };
        };

        let mut dirs: Vec<String> = entries
            .flatten()
            .filter_map(|e| {
                let name = e.file_name().to_string_lossy().into_owned();
                if name.starts_with("hwmon") && e.path().is_dir() {
                    Some(name)
                } else {
                    None
                }
            })
            .collect();
        dirs.sort();

        let mut cpu_primary: Option<String> = None;
        let mut cpu_fallback: Option<String> = None;
        let mut nvme_paths: Vec<String> = Vec::new();

        for hw in dirs {
            let rel_dir = format!("sys/class/hwmon/{hw}");
            let name = fs
                .read(&format!("{rel_dir}/name"))
                .map(|s| s.trim().to_ascii_lowercase())
                .unwrap_or_default();
            if name.is_empty() {
                continue;
            }
            let full_dir = fs.path(&rel_dir);
            match name.as_str() {
                "coretemp" | "k10temp" | "zenpower" => {
                    if cpu_primary.is_none() {
                        cpu_primary =
                            pick_sensor(fs, &full_dir, &rel_dir, &["package id 0", "tctl", "tdie"]);
                    }
                }
                "cpu_thermal" | "soc_thermal" | "acpitz" => {
                    if cpu_fallback.is_none() {
                        cpu_fallback = pick_sensor(fs, &full_dir, &rel_dir, &[]);
                    }
                }
                "nvme" => {
                    if let Some(p) = pick_sensor(fs, &full_dir, &rel_dir, &["composite"]) {
                        nvme_paths.push(p);
                    }
                }
                _ => {}
            }
        }

        Self {
            cpu_path: cpu_primary.or(cpu_fallback),
            nvme_paths,
        }
    }

    pub fn has_cpu_temp(&self) -> bool {
        self.cpu_path.is_some()
    }

    pub fn has_nvme_temp(&self) -> bool {
        !self.nvme_paths.is_empty()
    }

    pub fn read(&self, fs: &FsRoot) -> SystemTemps {
        let cpu_temp_c = self
            .cpu_path
            .as_deref()
            .map(|p| read_temp_c(fs, p))
            .unwrap_or(f64::NAN);
        let mut nvme_temp_c = f64::NAN;
        for p in &self.nvme_paths {
            let t = read_temp_c(fs, p);
            if !t.is_nan() {
                nvme_temp_c = if nvme_temp_c.is_nan() {
                    t
                } else {
                    nvme_temp_c.max(t)
                };
            }
        }
        SystemTemps {
            cpu_temp_c,
            nvme_temp_c,
        }
    }
}

fn read_temp_c(fs: &FsRoot, rel_path: &str) -> f64 {
    let Some(raw) = fs.read(rel_path) else {
        return f64::NAN;
    };
    let Ok(milli) = raw.trim().parse::<f64>() else {
        return f64::NAN;
    };
    if !(milli > 0.0 && milli < 150_000.0) {
        return f64::NAN;
    }
    milli / 1000.0
}

fn pick_sensor(
    fs: &FsRoot,
    full_dir: &Path,
    rel_dir: &str,
    preferred_labels: &[&str],
) -> Option<String> {
    let Ok(entries) = fs::read_dir(full_dir) else {
        return None;
    };
    let mut inputs: Vec<String> = entries
        .flatten()
        .filter_map(|e| {
            let name = e.file_name().to_string_lossy().into_owned();
            if name.starts_with("temp") && name.ends_with("_input") {
                Some(name)
            } else {
                None
            }
        })
        .collect();
    if inputs.is_empty() {
        return None;
    }
    inputs.sort_by(|a, b| a.len().cmp(&b.len()).then_with(|| a.cmp(b)));

    for &pref in preferred_labels {
        for file in &inputs {
            let label_file = file.replace("_input", "_label");
            let lbl = fs
                .read(&format!("{rel_dir}/{label_file}"))
                .map(|s| s.trim().to_ascii_lowercase());
            if lbl.as_deref() == Some(pref) && !read_temp_c(fs, &format!("{rel_dir}/{file}")).is_nan()
            {
                return Some(format!("{rel_dir}/{file}"));
            }
        }
    }

    for file in &inputs {
        if file == "temp1_input" && !read_temp_c(fs, &format!("{rel_dir}/{file}")).is_nan() {
            return Some(format!("{rel_dir}/{file}"));
        }
    }

    for file in &inputs {
        if !read_temp_c(fs, &format!("{rel_dir}/{file}")).is_nan() {
            return Some(format!("{rel_dir}/{file}"));
        }
    }

    None
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::path::PathBuf;
    use std::sync::atomic::{AtomicUsize, Ordering};

    static COUNTER: AtomicUsize = AtomicUsize::new(0);

    fn temp_root() -> PathBuf {
        let id = COUNTER.fetch_add(1, Ordering::Relaxed);
        let dir = std::env::temp_dir().join(format!("trayce-rs-temp-test-{}-{id}", std::process::id()));
        let _ = fs::remove_dir_all(&dir);
        fs::create_dir_all(&dir).unwrap();
        dir
    }

    fn write_rel(root: &Path, rel: &str, content: &str) {
        let full = root.join(rel);
        fs::create_dir_all(full.parent().unwrap()).unwrap();
        fs::write(full, content).unwrap();
    }

    #[test]
    fn prefers_coretemp_package_over_acpitz_and_reads_nvme_composite() {
        let root = temp_root();
        write_rel(&root, "sys/class/hwmon/hwmon0/name", "acpitz\n");
        write_rel(&root, "sys/class/hwmon/hwmon0/temp1_input", "56000\n");

        write_rel(&root, "sys/class/hwmon/hwmon1/name", "coretemp\n");
        write_rel(&root, "sys/class/hwmon/hwmon1/temp1_input", "62000\n");
        write_rel(&root, "sys/class/hwmon/hwmon1/temp1_label", "Package id 0\n");
        write_rel(&root, "sys/class/hwmon/hwmon1/temp2_input", "58000\n");
        write_rel(&root, "sys/class/hwmon/hwmon1/temp2_label", "Core 0\n");

        write_rel(&root, "sys/class/hwmon/hwmon2/name", "nvme\n");
        write_rel(&root, "sys/class/hwmon/hwmon2/temp1_input", "39850\n");
        write_rel(&root, "sys/class/hwmon/hwmon2/temp1_label", "Composite\n");

        let fs_root = FsRoot::new(&root);
        let reader = HwmonTempReader::discover(&fs_root);
        let t = reader.read(&fs_root);
        assert!(reader.has_cpu_temp());
        assert!(reader.has_nvme_temp());
        assert!((t.cpu_temp_c - 62.0).abs() < 0.001);
        assert!((t.nvme_temp_c - 39.85).abs() < 0.001);
        let _ = fs::remove_dir_all(&root);
    }

    #[test]
    fn falls_back_to_acpitz_and_ignores_zero() {
        let root = temp_root();
        write_rel(&root, "sys/class/hwmon/hwmon0/name", "acpitz\n");
        write_rel(&root, "sys/class/hwmon/hwmon0/temp1_input", "0\n");
        write_rel(&root, "sys/class/hwmon/hwmon0/temp2_input", "47000\n");

        let fs_root = FsRoot::new(&root);
        let reader = HwmonTempReader::discover(&fs_root);
        let t = reader.read(&fs_root);
        assert!((t.cpu_temp_c - 47.0).abs() < 0.001);
        assert!(t.nvme_temp_c.is_nan());
        let _ = fs::remove_dir_all(&root);
    }
}

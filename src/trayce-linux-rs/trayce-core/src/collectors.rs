use std::collections::HashMap;
use std::fs;
use std::path::{Path, PathBuf};
use std::time::Instant;

use crate::ai_quota::AiQuotaProbe;
use crate::contract::SystemSnapshot;
use crate::gpu::GpuProbe;
use crate::latency::LatencyProbe;
use crate::proc_parsers;
use crate::temps::HwmonTempReader;

const SECTOR_BYTES: u64 = 512;

#[derive(Debug, Clone)]
pub struct FsRoot {
    root: PathBuf,
}

impl Default for FsRoot {
    fn default() -> Self {
        Self::new("/")
    }
}

impl FsRoot {
    pub fn new(root: impl Into<PathBuf>) -> Self {
        Self { root: root.into() }
    }

    pub fn path(&self, rel: &str) -> PathBuf {
        self.root.join(rel)
    }

    pub fn read(&self, rel: &str) -> Option<String> {
        fs::read_to_string(self.path(rel)).ok()
    }

    pub fn exists(&self, rel: &str) -> bool {
        Path::new(&self.path(rel)).exists()
    }
}

struct CounterRate {
    last: Option<(u64, i64)>,
}

impl CounterRate {
    fn new() -> Self {
        Self { last: None }
    }

    fn update(&mut self, value: u64, now_ms: i64) -> f64 {
        let out = match self.last {
            Some((prev_v, prev_t)) if now_ms > prev_t && value >= prev_v => {
                (value - prev_v) as f64 / ((now_ms - prev_t) as f64 / 1000.0)
            }
            _ => f64::NAN,
        };
        self.last = Some((value, now_ms));
        out
    }
}

pub struct CpuCollector {
    last: Option<(u64, u64)>,
}

impl Default for CpuCollector {
    fn default() -> Self {
        Self::new()
    }
}

impl CpuCollector {
    pub fn new() -> Self {
        Self { last: None }
    }

    pub fn sample(&mut self, fs: &FsRoot) -> f64 {
        let cur = fs.read("proc/stat").and_then(|t| proc_parsers::cpu_stat(&t));
        let mut pct = f64::NAN;
        if let (Some((cb, ct)), Some((lb, lt))) = (cur, self.last) {
            if ct > lt && cb >= lb {
                pct = (100.0 * (cb - lb) as f64 / (ct - lt) as f64).clamp(0.0, 100.0);
            }
        }
        self.last = cur;
        pct
    }
}

pub fn sample_memory(fs: &FsRoot) -> (f64, f64, f64) {
    let Some((total_kb, avail_kb)) = fs.read("proc/meminfo").and_then(|t| proc_parsers::mem_info(&t))
    else {
        return (f64::NAN, f64::NAN, f64::NAN);
    };
    let total = total_kb as f64 * 1024.0;
    let used = (total_kb - avail_kb) as f64 * 1024.0;
    (100.0 * used / total, used / 1_073_741_824.0, total / 1_073_741_824.0)
}

pub struct DiskCollector {
    read: CounterRate,
    write: CounterRate,
    physical: HashMap<String, bool>,
}

impl Default for DiskCollector {
    fn default() -> Self {
        Self::new()
    }
}

impl DiskCollector {
    pub fn new() -> Self {
        Self {
            read: CounterRate::new(),
            write: CounterRate::new(),
            physical: HashMap::new(),
        }
    }

    fn is_physical(&mut self, fs: &FsRoot, name: &str) -> bool {
        if let Some(&known) = self.physical.get(name) {
            return known;
        }
        let ok = !name.starts_with("loop")
            && !name.starts_with("zram")
            && !name.starts_with("ram")
            && !name.starts_with("dm-")
            && !name.starts_with("md")
            && fs.exists(&format!("sys/block/{name}/device"));
        self.physical.insert(name.to_string(), ok);
        ok
    }

    pub fn sample(&mut self, fs: &FsRoot, now_ms: i64) -> (f64, f64) {
        let Some(text) = fs.read("proc/diskstats") else {
            return (f64::NAN, f64::NAN);
        };
        let Some((sr, sw)) = proc_parsers::disk_stats(&text, |name| self.is_physical(fs, name))
        else {
            return (f64::NAN, f64::NAN);
        };
        (
            self.read.update(sr.saturating_mul(SECTOR_BYTES), now_ms),
            self.write.update(sw.saturating_mul(SECTOR_BYTES), now_ms),
        )
    }
}

const VIRTUAL_PREFIXES: &[&str] = &[
    "lo", "docker", "br-", "br0", "virbr", "veth", "tun", "tap", "wg", "tailscale", "zt", "ppp",
    "vboxnet", "vmnet", "lxc", "lxd", "cni", "flannel", "cali", "dummy", "ifb", "bond", "sit",
    "ip6tnl", "gre", "nordlynx", "proton", "utun",
];

pub fn is_counted_net_iface(name: &str, has_device: Option<bool>) -> bool {
    if VIRTUAL_PREFIXES.iter().any(|p| name.starts_with(p)) {
        return false;
    }
    has_device.unwrap_or(true)
}

pub struct NetCollector {
    rx: CounterRate,
    tx: CounterRate,
    counted: HashMap<String, bool>,
}

impl Default for NetCollector {
    fn default() -> Self {
        Self::new()
    }
}

impl NetCollector {
    pub fn new() -> Self {
        Self {
            rx: CounterRate::new(),
            tx: CounterRate::new(),
            counted: HashMap::new(),
        }
    }

    fn is_counted(&mut self, fs: &FsRoot, name: &str) -> bool {
        if let Some(&known) = self.counted.get(name) {
            return known;
        }
        let has_dev = if fs.exists(&format!("sys/class/net/{name}")) {
            Some(fs.exists(&format!("sys/class/net/{name}/device")))
        } else {
            None
        };
        let ok = is_counted_net_iface(name, has_dev);
        self.counted.insert(name.to_string(), ok);
        ok
    }

    pub fn sample(&mut self, fs: &FsRoot, now_ms: i64) -> (f64, f64) {
        let Some(text) = fs.read("proc/net/dev") else {
            return (f64::NAN, f64::NAN);
        };
        let Some((rx, tx)) = proc_parsers::net_dev(&text, |name| self.is_counted(fs, name)) else {
            return (f64::NAN, f64::NAN);
        };
        (self.rx.update(rx, now_ms), self.tx.update(tx, now_ms))
    }
}

pub struct LinuxSampler {
    fs: FsRoot,
    epoch: Instant,
    cpu: CpuCollector,
    disk: DiskCollector,
    net: NetCollector,
    temps: HwmonTempReader,
    gpu: Option<GpuProbe>,
}

impl LinuxSampler {
    pub fn new(fs: FsRoot, gpu: Option<GpuProbe>) -> Self {
        let temps = HwmonTempReader::discover(&fs);
        Self {
            fs,
            epoch: Instant::now(),
            cpu: CpuCollector::new(),
            disk: DiskCollector::new(),
            net: NetCollector::new(),
            temps,
            gpu,
        }
    }

    pub fn sample(&mut self, latency: Option<&LatencyProbe>) -> SystemSnapshot {
        self.sample_with_ai(latency, None)
    }

    pub fn sample_with_ai(
        &mut self,
        latency: Option<&LatencyProbe>,
        ai_quota: Option<&AiQuotaProbe>,
    ) -> SystemSnapshot {
        let now_ms = self.epoch.elapsed().as_millis() as i64;
        let cpu = self.cpu.sample(&self.fs);
        let (mem_percent, mem_used_gb, mem_total_gb) = sample_memory(&self.fs);
        let (disk_read_bps, disk_write_bps) = self.disk.sample(&self.fs, now_ms);
        let (net_rx_bps, net_tx_bps) = self.net.sample(&self.fs, now_ms);
        let (gpu, gpu_temp_c) = self
            .gpu
            .as_ref()
            .map(|g| g.read())
            .unwrap_or((f64::NAN, f64::NAN));
        let temps = self.temps.read(&self.fs);
        let (latency_enabled, internet_ms, gateway_ms) = match latency {
            Some(l) if l.is_running() => (true, l.internet_ms(), l.gateway_ms()),
            _ => (false, f64::NAN, f64::NAN),
        };
        let ai = ai_quota.map(|p| p.current()).unwrap_or_default();
        SystemSnapshot {
            cpu,
            mem_percent,
            mem_used_gb,
            mem_total_gb,
            gpu,
            gpu_temp_c,
            cpu_temp_c: temps.cpu_temp_c,
            nvme_temp_c: temps.nvme_temp_c,
            disk_read_bps,
            disk_write_bps,
            net_rx_bps,
            net_tx_bps,
            latency_enabled,
            internet_ms,
            gateway_ms,
            agy_gemini_5h_pct: ai.antigravity.gemini_5h_pct,
            agy_gemini_weekly_pct: ai.antigravity.gemini_weekly_pct,
            agy_3p_5h_pct: ai.antigravity.third_party_5h_pct,
            agy_3p_weekly_pct: ai.antigravity.third_party_weekly_pct,
            grok_remaining_pct: ai.extra.grok_remaining_pct,
            claude_5h_pct: ai.extra.claude_5h_pct,
            claude_weekly_pct: ai.extra.claude_weekly_pct,
            claude_fable_5h_pct: ai.extra.claude_fable_5h_pct,
            codex_5h_pct: ai.extra.codex_5h_pct,
            codex_weekly_pct: ai.extra.codex_weekly_pct,
        }
    }
}

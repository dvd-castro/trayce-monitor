mod notify;
mod tray;

use std::thread;
use std::time::Duration;

use chrono::Utc;
use trayce_core::collectors::{FsRoot, LinuxSampler};
use trayce_core::contract::{SnapshotState, SnapshotV1};
use trayce_core::gpu::GpuProbe;

fn main() {
    let args: Vec<String> = std::env::args().skip(1).collect();
    if args.iter().any(|a| a == "--help" || a == "-h") {
        println!("Uso: trayce-monitor-rs [--print | --panel | --version]");
        return;
    }
    if args.iter().any(|a| a == "--version" || a == "-v") {
        println!("trayce-monitor-rs {}", env!("CARGO_PKG_VERSION"));
        return;
    }
    if args.iter().any(|a| a == "--print") {
        let mut sampler = LinuxSampler::new(FsRoot::default(), GpuProbe::discover());
        let _ = sampler.sample(None);
        thread::sleep(Duration::from_millis(200));
        let snap = sampler.sample(None);
        let state = if snap.cpu.is_nan() {
            SnapshotState::Collecting
        } else {
            SnapshotState::Ok
        };
        let v1 = SnapshotV1::from_snapshot(&snap, state, 1, Utc::now(), 1000, None);
        println!("{}", v1.to_json(true));
        return;
    }
    if args.iter().any(|a| a == "--panel") {
        let status = tray::panel_command().status();
        std::process::exit(status.ok().and_then(|s| s.code()).unwrap_or(1));
    }

    tray::run();
}

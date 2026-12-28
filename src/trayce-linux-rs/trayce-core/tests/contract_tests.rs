use std::fs;
use std::path::PathBuf;

use chrono::{TimeZone, Utc};
use serde::Deserialize;
use trayce_core::bands::{Band, Bands};
use trayce_core::contract::{SnapshotState, SnapshotV1};
use trayce_core::presenter::{Mode, PresenterOptions, RingMetric, TrayPresenter};
use trayce_core::proc_parsers;
use trayce_core::settings::LinuxSettings;

fn vectors_dir() -> PathBuf {
    PathBuf::from(env!("CARGO_MANIFEST_DIR"))
        .join("../../../contract/vectors")
}

#[test]
fn snapshot_ok_vector_round_trips() {
    let raw = fs::read_to_string(vectors_dir().join("snapshot-ok.json")).unwrap();
    let parsed = SnapshotV1::try_parse(&raw).expect("valid snapshot-ok.json");
    assert_eq!(parsed.schema, 1);
    assert_eq!(parsed.seq, 1042);
    assert_eq!(parsed.state, SnapshotState::Ok);
    assert_eq!(parsed.cpu, Some(34.2));
    assert_eq!(parsed.mem_percent, Some(61.0));
    assert_eq!(parsed.gpu, None);
    assert_eq!(parsed.history.cpu.len(), 3);

    let re = parsed.to_json(false);
    let reparsed = SnapshotV1::try_parse(&re).expect("reparsed snapshot");
    assert_eq!(parsed, reparsed);
}

#[test]
fn snapshot_collecting_vector_parses() {
    let raw = fs::read_to_string(vectors_dir().join("snapshot-collecting.json")).unwrap();
    let parsed = SnapshotV1::try_parse(&raw).expect("valid snapshot-collecting.json");
    assert_eq!(parsed.state, SnapshotState::Collecting);
    assert_eq!(parsed.cpu, None);
}

#[test]
fn snapshot_rejects_future_schema() {
    assert!(SnapshotV1::try_parse(r#"{"schema":99,"ts":"","seq":1,"intervalMs":1000,"state":"ok","latency":{"enabled":false},"history":{"stepSec":1,"cpu":[],"mem":[],"gpu":[],"disk":[],"net":[],"latency":[]}}"#).is_none());
    assert!(SnapshotV1::try_parse("").is_none());
    assert!(SnapshotV1::try_parse("{bad").is_none());
}

#[derive(Deserialize)]
struct BandVectorFile {
    cases: Vec<BandCase>,
}

#[derive(Deserialize)]
struct BandCase {
    percent: Option<f64>,
    band: Band,
    level: i32,
}

#[test]
fn bands_vector_matches_spec() {
    let raw = fs::read_to_string(vectors_dir().join("bands.json")).unwrap();
    let file: BandVectorFile = serde_json::from_str(&raw).unwrap();
    for c in file.cases {
        let p = c.percent.unwrap_or(f64::NAN);
        assert_eq!(Bands::of(p), c.band, "band mismatch for {:?}", c.percent);
        assert_eq!(
            Bands::ring_level(p),
            c.level,
            "level mismatch for {:?}",
            c.percent
        );
    }
}

#[test]
fn proc_parsers_basic() {
    let stat = "cpu  100 0 50 850 0 0 0 0 0 0\ncpu0 50 0 25 425 0 0 0 0 0 0\n";
    assert_eq!(proc_parsers::cpu_stat(stat), Some((150, 1000)));

    let mem = "MemTotal:       16000000 kB\nMemAvailable:    8000000 kB\n";
    assert_eq!(proc_parsers::mem_info(mem), Some((16_000_000, 8_000_000)));

    let route = "Iface\tDestination\tGateway\tFlags\tRefCnt\tUse\tMetric\tMask\n\
                 eth0\t00000000\t0101A8C0\t0003\t0\t0\t100\t00000000\n";
    let gw = proc_parsers::default_gateway(route).unwrap();
    assert_eq!(proc_parsers::ipv4(gw), "192.168.1.1");
}

#[test]
fn presenter_discreet_hides_numbers() {
    let raw = fs::read_to_string(vectors_dir().join("snapshot-ok.json")).unwrap();
    let snap = SnapshotV1::try_parse(&raw).unwrap().to_system();
    let mut p = TrayPresenter::new();
    let c = p.build(
        &snap,
        Mode::Live,
        PresenterOptions {
            metric: RingMetric::Cpu,
            discreet: true,
            autostart_on: false,
        },
    );
    assert_eq!(c.label, "Normal");
    assert!(!c.title.chars().any(|ch| ch.is_ascii_digit()));
}

#[test]
fn settings_normalize_clamps_invalid_values() {
    let s = LinuxSettings::parse(Some(
        r#"{"intervalMs":100,"barTheme":"purple","alertTempC":500}"#,
    ));
    assert_eq!(s.interval_ms, 1000);
    assert_eq!(s.bar_theme, "dark");
    assert_eq!(s.alert_temp_c, 110);

    let ts = Utc.with_ymd_and_hms(2026, 12, 27, 12, 0, 0).unwrap();
    let snap = SnapshotV1::from_snapshot(
        &trayce_core::contract::SystemSnapshot::empty(),
        SnapshotState::Collecting,
        1,
        ts,
        1000,
        None,
    );
    assert_eq!(snap.ts, "2026-12-27T12:00:00Z");
}

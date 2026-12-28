use std::fs;
use std::net::{Ipv4Addr, SocketAddrV4};
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};
use std::sync::Arc;
use std::thread::{self, JoinHandle};
use std::time::{Duration, Instant};

use socket2::{Domain, Protocol, Socket, Type};

use crate::proc_parsers;

const INTERNET_TARGET: Ipv4Addr = Ipv4Addr::new(1, 1, 1, 1);

struct Shared {
    running: AtomicBool,
    internet_bits: AtomicU64,
    gateway_bits: AtomicU64,
}

impl Shared {
    fn set_f64(slot: &AtomicU64, v: f64) {
        slot.store(v.to_bits(), Ordering::Relaxed);
    }

    fn get_f64(slot: &AtomicU64) -> f64 {
        f64::from_bits(slot.load(Ordering::Relaxed))
    }
}

/// Sonda ICMP sem privilegio (`SOCK_DGRAM` + `IPPROTO_ICMP`) para roteador e `1.1.1.1`.
/// Desligada por padrao; dispara em thread propria a cada 2 s quando ativada.
pub struct LatencyProbe {
    shared: Arc<Shared>,
    handle: Option<JoinHandle<()>>,
}

impl Default for LatencyProbe {
    fn default() -> Self {
        Self::new()
    }
}

impl LatencyProbe {
    pub fn new() -> Self {
        Self {
            shared: Arc::new(Shared {
                running: AtomicBool::new(false),
                internet_bits: AtomicU64::new(f64::NAN.to_bits()),
                gateway_bits: AtomicU64::new(f64::NAN.to_bits()),
            }),
            handle: None,
        }
    }

    pub fn is_running(&self) -> bool {
        self.shared.running.load(Ordering::Relaxed)
    }

    pub fn internet_ms(&self) -> f64 {
        Shared::get_f64(&self.shared.internet_bits)
    }

    pub fn gateway_ms(&self) -> f64 {
        Shared::get_f64(&self.shared.gateway_bits)
    }

    pub fn set_enabled(&mut self, on: bool) {
        if on && !self.is_running() {
            self.start();
        } else if !on && self.is_running() {
            self.stop();
        }
    }

    pub fn start(&mut self) {
        if self.is_running() {
            return;
        }
        self.shared.running.store(true, Ordering::Relaxed);
        let shared = Arc::clone(&self.shared);
        self.handle = Some(thread::spawn(move || {
            let mut seq: u16 = 0;
            while shared.running.load(Ordering::Relaxed) {
                seq = seq.wrapping_add(1);
                let gw = fs::read_to_string("/proc/net/route")
                    .ok()
                    .and_then(|t| proc_parsers::default_gateway(&t))
                    .map(|le| {
                        Ipv4Addr::new(
                            (le & 0xFF) as u8,
                            ((le >> 8) & 0xFF) as u8,
                            ((le >> 16) & 0xFF) as u8,
                            ((le >> 24) & 0xFF) as u8,
                        )
                    });
                let gw_ms = gw.and_then(|ip| ping_once(ip, seq)).unwrap_or(f64::NAN);
                let net_ms = ping_once(INTERNET_TARGET, seq).unwrap_or(f64::NAN);
                Shared::set_f64(&shared.gateway_bits, gw_ms);
                Shared::set_f64(&shared.internet_bits, net_ms);
                for _ in 0..20 {
                    if !shared.running.load(Ordering::Relaxed) {
                        break;
                    }
                    thread::sleep(Duration::from_millis(100));
                }
            }
        }));
    }

    pub fn stop(&mut self) {
        self.shared.running.store(false, Ordering::Relaxed);
        if let Some(h) = self.handle.take() {
            let _ = h.join();
        }
        Shared::set_f64(&self.shared.internet_bits, f64::NAN);
        Shared::set_f64(&self.shared.gateway_bits, f64::NAN);
    }
}

impl Drop for LatencyProbe {
    fn drop(&mut self) {
        self.stop();
    }
}

fn icmp_checksum(data: &[u8]) -> u16 {
    let mut sum: u32 = 0;
    let mut chunks = data.chunks_exact(2);
    for c in &mut chunks {
        sum += u16::from_be_bytes([c[0], c[1]]) as u32;
    }
    if let Some(&rem) = chunks.remainder().first() {
        sum += (rem as u32) << 8;
    }
    while (sum >> 16) != 0 {
        sum = (sum & 0xFFFF) + (sum >> 16);
    }
    !(sum as u16)
}

fn ping_once(addr: Ipv4Addr, seq: u16) -> Option<f64> {
    let sock = Socket::new(Domain::IPV4, Type::DGRAM, Some(Protocol::ICMPV4)).ok()?;
    sock.set_read_timeout(Some(Duration::from_millis(800))).ok()?;
    let mut pkt = [0u8; 16];
    pkt[0] = 8; // Echo Request
    pkt[6..8].copy_from_slice(&seq.to_be_bytes());
    let csum = icmp_checksum(&pkt);
    pkt[2..4].copy_from_slice(&csum.to_be_bytes());
    let target = SocketAddrV4::new(addr, 0);
    let start = Instant::now();
    sock.send_to(&pkt, &target.into()).ok()?;
    let mut buf = [std::mem::MaybeUninit::<u8>::uninit(); 128];
    let (n, _) = sock.recv_from(&mut buf).ok()?;
    if n < 8 {
        return None;
    }
    Some(start.elapsed().as_secs_f64() * 1000.0)
}

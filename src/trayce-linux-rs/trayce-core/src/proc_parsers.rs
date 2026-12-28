/// Primeira linha "cpu ..." de /proc/stat: (busy, total) em jiffies. Ocioso = idle + iowait.
pub fn cpu_stat(text: &str) -> Option<(u64, u64)> {
    for raw in text.lines() {
        let line = raw.trim_end_matches('\r');
        if !line.starts_with("cpu ") {
            continue;
        }
        let f: Vec<&str> = line.split_whitespace().collect();
        if f.len() < 5 {
            return None;
        }
        let max_i = 8.min(f.len() - 1);
        let mut total = 0u64;
        for item in &f[1..=max_i] {
            total = total.checked_add(item.parse::<u64>().ok()?)?;
        }
        let idle = f[4].parse::<u64>().unwrap_or(0);
        let iowait = f.get(5).and_then(|s| s.parse::<u64>().ok()).unwrap_or(0);
        let idle_all = idle.saturating_add(iowait);
        return Some((total.saturating_sub(idle_all), total));
    }
    None
}

/// /proc/meminfo: (MemTotal, MemAvailable) em kB.
pub fn mem_info(text: &str) -> Option<(u64, u64)> {
    let mut total: Option<u64> = None;
    let mut avail: Option<u64> = None;
    for raw in text.lines() {
        let line = raw.trim_end_matches('\r');
        if let Some(rest) = line.strip_prefix("MemTotal:") {
            total = rest.split_whitespace().next().and_then(|v| v.parse().ok());
        } else if let Some(rest) = line.strip_prefix("MemAvailable:") {
            avail = rest.split_whitespace().next().and_then(|v| v.parse().ok());
        }
    }
    match (total, avail) {
        (Some(t), Some(a)) if t > 0 => Some((t, a.min(t))),
        _ => None,
    }
}

/// /proc/diskstats: soma de setores lidos e escritos (512 B cada) dos dispositivos aceitos.
pub fn disk_stats<F: FnMut(&str) -> bool>(text: &str, mut accept: F) -> Option<(u64, u64)> {
    let mut r = 0u64;
    let mut w = 0u64;
    let mut any = false;
    for raw in text.lines() {
        let f: Vec<&str> = raw.split_whitespace().collect();
        if f.len() < 10 || !accept(f[2]) {
            continue;
        }
        let (Ok(sr), Ok(sw)) = (f[5].parse::<u64>(), f[9].parse::<u64>()) else {
            continue;
        };
        r = r.saturating_add(sr);
        w = w.saturating_add(sw);
        any = true;
    }
    any.then_some((r, w))
}

/// /proc/net/dev: soma de octetos recebidos e enviados das interfaces aceitas.
pub fn net_dev<F: FnMut(&str) -> bool>(text: &str, mut accept: F) -> Option<(u64, u64)> {
    let mut rx = 0u64;
    let mut tx = 0u64;
    let mut any = false;
    for raw in text.lines() {
        let Some((name, rest)) = raw.split_once(':') else {
            continue;
        };
        let name = name.trim();
        let f: Vec<&str> = rest.split_whitespace().collect();
        if f.len() < 9 || !accept(name) {
            continue;
        }
        let (Ok(r), Ok(t)) = (f[0].parse::<u64>(), f[8].parse::<u64>()) else {
            continue;
        };
        rx = rx.saturating_add(r);
        tx = tx.saturating_add(t);
        any = true;
    }
    any.then_some((rx, tx))
}

/// /proc/net/route: gateway IPv4 da rota padrao de menor metrica (little-endian u32).
pub fn default_gateway(text: &str) -> Option<u32> {
    let mut best: Option<u32> = None;
    let mut best_metric = i64::MAX;
    for raw in text.lines() {
        let f: Vec<&str> = raw.split_whitespace().collect();
        if f.len() < 8 || f[1] != "00000000" || f[7] != "00000000" {
            continue;
        }
        let Ok(flags) = u32::from_str_radix(f[3], 16) else {
            continue;
        };
        if flags & 0x2 == 0 {
            continue;
        }
        let Ok(gw) = u32::from_str_radix(f[2], 16) else {
            continue;
        };
        if gw == 0 {
            continue;
        }
        let metric = f[6].parse::<i64>().unwrap_or(i64::MAX - 1);
        if metric < best_metric {
            best_metric = metric;
            best = Some(gw);
        }
    }
    best
}

pub fn ipv4(le: u32) -> String {
    format!(
        "{}.{}.{}.{}",
        le & 0xFF,
        (le >> 8) & 0xFF,
        (le >> 16) & 0xFF,
        (le >> 24) & 0xFF
    )
}

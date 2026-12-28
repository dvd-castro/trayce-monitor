pub const NONE: &str = "—";
pub const TIP_MAX: usize = 127;

fn format_comma(v: f64, decimals: usize) -> String {
    format!("{:.prec$}", v, prec = decimals).replace('.', ",")
}

pub fn percent(v: f64) -> String {
    if v.is_nan() {
        return NONE.to_string();
    }
    let rounded = v.round().clamp(0.0, 100.0);
    format!("{:.0}%", rounded)
}

/// Taxa em bytes por segundo: B/s, KB/s (inteiro), MB/s e GB/s (1 casa). Base 1024.
pub fn rate(bytes_per_sec: f64) -> String {
    if bytes_per_sec.is_nan() || bytes_per_sec < 0.0 {
        return NONE.to_string();
    }
    if bytes_per_sec < 1024.0 {
        format!("{:.0} B/s", bytes_per_sec)
    } else if bytes_per_sec < 1024.0 * 1024.0 {
        format!("{:.0} KB/s", bytes_per_sec / 1024.0)
    } else if bytes_per_sec < 1024.0 * 1024.0 * 1024.0 {
        format!("{} MB/s", format_comma(bytes_per_sec / 1_048_576.0, 1))
    } else {
        format!("{} GB/s", format_comma(bytes_per_sec / 1_073_741_824.0, 1))
    }
}

/// "7,9 / 15,9 GB".
pub fn memory(used_gb: f64, total_gb: f64) -> String {
    if used_gb.is_nan() || total_gb.is_nan() || total_gb <= 0.0 {
        return NONE.to_string();
    }
    format!(
        "{} / {} GB",
        format_comma(used_gb, 1),
        format_comma(total_gb, 1)
    )
}

pub fn temperature(celsius: f64) -> String {
    if celsius.is_nan() || celsius <= 0.0 {
        return NONE.to_string();
    }
    format!("{:.0} °C", celsius.round())
}

pub fn latency(ms: f64) -> String {
    if ms.is_nan() || ms < 0.0 {
        return NONE.to_string();
    }
    if ms < 1.0 {
        "<1 ms".to_string()
    } else {
        format!("{:.0} ms", ms.round())
    }
}

pub fn clip(s: &str, max_chars: usize) -> String {
    if s.chars().count() <= max_chars {
        return s.to_string();
    }
    let mut out: String = s.chars().take(max_chars.saturating_sub(1)).collect();
    out.push('…');
    out
}

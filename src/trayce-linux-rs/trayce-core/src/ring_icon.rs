use crate::bands::{Band, Bands};
use crate::palette::RingPalette;

const C: f32 = 16.0;
const R_TRACK: f32 = 11.5;
const HALF: f32 = 2.5;

/// Renderiza o anel vetorial (grade 32x32) com supersampling 8x8.
/// Retorna bytes em ordem ARGB big-endian (formato exigido por StatusNotifierItem IconPixmap).
pub fn render_argb_be(size: usize, level: i32, band: Band, pal: RingPalette) -> Vec<u8> {
    let px = render_argb_u32(size, level, band, pal);
    let mut out = Vec::with_capacity(px.len() * 4);
    for c in px {
        out.extend_from_slice(&c.to_be_bytes());
    }
    out
}

/// Retorna bytes em ordem BGRA little-endian (formato Gdk.MemoryFormat.B8g8r8a8).
pub fn render_bgra(size: usize, level: i32, band: Band, pal: RingPalette) -> Vec<u8> {
    let px = render_argb_u32(size, level, band, pal);
    let mut out = Vec::with_capacity(px.len() * 4);
    for c in px {
        out.extend_from_slice(&c.to_le_bytes());
    }
    out
}

pub fn render_argb_u32(size: usize, level: i32, band: Band, pal: RingPalette) -> Vec<u32> {
    let mut px = vec![0u32; size * size];
    const SS: usize = 8;
    let scale = 32.0 / size as f32;
    for y in 0..size {
        for x in 0..size {
            let mut a = 0.0f32;
            let mut r = 0.0f32;
            let mut g = 0.0f32;
            let mut b = 0.0f32;
            for sy in 0..SS {
                for sx in 0..SS {
                    let u = (x as f32 + (sx as f32 + 0.5) / SS as f32) * scale;
                    let v = (y as f32 + (sy as f32 + 0.5) / SS as f32) * scale;
                    let c = sample(u, v, size, level, band, pal);
                    let ca = (c >> 24) as f32 / 255.0;
                    if ca <= 0.0 {
                        continue;
                    }
                    a += ca;
                    r += ((c >> 16) & 0xFF) as f32 * ca;
                    g += ((c >> 8) & 0xFF) as f32 * ca;
                    b += (c & 0xFF) as f32 * ca;
                }
            }
            if a <= 0.0 {
                continue;
            }
            let aa = ((a / (SS * SS) as f32) * 255.0).round() as u32;
            let rr = (r / a).round() as u32;
            let gg = (g / a).round() as u32;
            let bb = (b / a).round() as u32;
            px[y * size + x] = (aa << 24) | (rr << 16) | (gg << 8) | bb;
        }
    }
    px
}

fn sample(u: f32, v: f32, size: usize, level: i32, band: Band, pal: RingPalette) -> u32 {
    let dx = u - C;
    let dy = v - C;
    let d = (dx * dx + dy * dy).sqrt();
    if band == Band::Critical {
        if d > 14.0 {
            return 0;
        }
        if size >= 24 && (capsule(u, v, C, 11.0, C, 16.0, 1.4) || dist(u, v, C, 19.6) <= 1.4) {
            return 0;
        }
        return pal.crit;
    }
    let in_track = (d - R_TRACK).abs() <= HALF;
    let mut ang = dx.atan2(-dy) * (180.0 / std::f32::consts::PI);
    if ang < 0.0 {
        ang += 360.0;
    }
    if band == Band::NoData {
        return if in_track && (ang % 30.0) < 20.0 {
            pal.mute
        } else {
            0
        };
    }
    let arc = if band == Band::High {
        pal.warn
    } else {
        pal.ok
    };
    if band == Band::High && d <= 3.6 {
        return pal.warn;
    }
    if level >= 0 {
        let sweep = level as f32 * (360.0 / Bands::RING_STEPS as f32);
        if level >= Bands::RING_STEPS {
            if in_track {
                return arc;
            }
        } else {
            if in_track && ang <= sweep {
                return arc;
            }
            if dist(u, v, C, C - R_TRACK) <= HALF {
                return arc;
            }
            let er = sweep * std::f32::consts::PI / 180.0;
            if dist(u, v, C + R_TRACK * er.sin(), C - R_TRACK * er.cos()) <= HALF {
                return arc;
            }
        }
    }
    if in_track {
        pal.track
    } else {
        0
    }
}

fn dist(u: f32, v: f32, x: f32, y: f32) -> f32 {
    ((u - x) * (u - x) + (v - y) * (v - y)).sqrt()
}

fn capsule(u: f32, v: f32, x0: f32, y0: f32, x1: f32, y1: f32, r: f32) -> bool {
    let vx = x1 - x0;
    let vy = y1 - y0;
    let t = (((u - x0) * vx + (v - y0) * vy) / (vx * vx + vy * vy)).clamp(0.0, 1.0);
    dist(u, v, x0 + t * vx, y0 + t * vy) <= r
}

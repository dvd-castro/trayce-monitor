use serde::{Deserialize, Serialize};

/// Faixa de uso que define a forma e a cor do anel: anel liso, anel com ponto, disco cheio.
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Serialize, Deserialize)]
pub enum Band {
    Normal = 0,
    High = 1,
    Critical = 2,
    NoData = 3,
}

pub struct Bands;

impl Bands {
    pub const HIGH_AT: f64 = 70.0;
    pub const CRITICAL_AT: f64 = 90.0;
    pub const HYSTERESIS: f64 = 5.0;
    pub const RING_STEPS: i32 = 24;

    /// Faixa sem memoria.
    pub fn of(percent: f64) -> Band {
        if percent.is_nan() {
            return Band::NoData;
        }
        if percent >= Self::CRITICAL_AT {
            Band::Critical
        } else if percent >= Self::HIGH_AT {
            Band::High
        } else {
            Band::Normal
        }
    }

    /// Proxima faixa a partir da atual: entra no limiar, sai so abaixo de limiar - histerese.
    pub fn next(current: Band, percent: f64) -> Band {
        if percent.is_nan() {
            return Band::NoData;
        }
        let up = Self::of(percent);
        let down = if percent >= Self::CRITICAL_AT - Self::HYSTERESIS {
            Band::Critical
        } else if percent >= Self::HIGH_AT - Self::HYSTERESIS {
            Band::High
        } else {
            Band::Normal
        };
        let cur = if current == Band::NoData {
            Band::Normal
        } else {
            current
        };
        let held = cur.min(down);
        up.max(held)
    }

    /// Quantiza 0..100 em 24 passos de 15 graus; abaixo de 7% vira ponto (0), 98%+ fecha o anel (24). NaN = -1.
    pub fn ring_level(percent: f64) -> i32 {
        if percent.is_nan() {
            return -1;
        }
        if percent >= 98.0 {
            return Self::RING_STEPS;
        }
        if percent < 7.0 {
            return 0;
        }
        ((percent / 100.0 * Self::RING_STEPS as f64).round() as i32).clamp(1, Self::RING_STEPS - 1)
    }
}

/// Faixa com memoria (histerese) para o icone da bandeja.
#[derive(Debug, Clone)]
pub struct BandTracker {
    current: Band,
}

impl Default for BandTracker {
    fn default() -> Self {
        Self::new()
    }
}

impl BandTracker {
    pub fn new() -> Self {
        Self {
            current: Band::NoData,
        }
    }

    pub fn current(&self) -> Band {
        self.current
    }

    pub fn update(&mut self, percent: f64) -> Band {
        self.current = Bands::next(self.current, percent);
        self.current
    }
}

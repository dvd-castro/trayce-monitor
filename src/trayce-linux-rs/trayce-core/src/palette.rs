#[derive(Debug, Clone, Copy)]
pub struct RingPalette {
    pub ok: u32,
    pub warn: u32,
    pub crit: u32,
    pub track: u32,
    pub mute: u32,
}

impl RingPalette {
    pub const LIGHT_BAR: Self = Self {
        ok: 0xFF13803F,
        warn: 0xFF9A5B00,
        crit: 0xFFC42B31,
        track: 0xFFCFCFCF,
        mute: 0xFF767676,
    };

    pub const DARK_BAR: Self = Self {
        ok: 0xFF4CD27A,
        warn: 0xFFFFC53D,
        crit: 0xFFFF6B63,
        track: 0xFF444444,
        mute: 0xFF8E8E8E,
    };
}

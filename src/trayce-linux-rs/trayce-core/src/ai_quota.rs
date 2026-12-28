use serde_json::Value;

/// Remaining Antigravity quotas (0..100%). `NaN` = unavailable.
#[derive(Debug, Clone, Copy)]
pub struct AntigravityQuota {
    pub gemini_5h_pct: f64,
    pub gemini_weekly_pct: f64,
    pub third_party_5h_pct: f64,
    pub third_party_weekly_pct: f64,
}

impl Default for AntigravityQuota {
    fn default() -> Self {
        Self::none()
    }
}

impl AntigravityQuota {
    pub fn none() -> Self {
        Self {
            gemini_5h_pct: f64::NAN,
            gemini_weekly_pct: f64::NAN,
            third_party_5h_pct: f64::NAN,
            third_party_weekly_pct: f64::NAN,
        }
    }

    pub fn has_any(&self) -> bool {
        !self.gemini_5h_pct.is_nan()
            || !self.gemini_weekly_pct.is_nan()
            || !self.third_party_5h_pct.is_nan()
            || !self.third_party_weekly_pct.is_nan()
    }

    pub fn min_known_pct(&self) -> f64 {
        let mut m = f64::NAN;
        for v in [
            self.gemini_5h_pct,
            self.gemini_weekly_pct,
            self.third_party_5h_pct,
            self.third_party_weekly_pct,
        ] {
            if !v.is_nan() {
                m = if m.is_nan() { v } else { m.min(v) };
            }
        }
        m
    }

    /// Parses the JSON output of `agy usage --json`.
    pub fn try_parse_json(json: &str) -> Option<Self> {
        if json.trim().is_empty() {
            return None;
        }
        let doc: Value = serde_json::from_str(json).ok()?;
        let groups = doc
            .get("command")?
            .get("data")?
            .get("groups")?
            .as_array()?;

        let mut q = Self::none();
        for grp in groups {
            let name = grp
                .get("name")
                .and_then(|v| v.as_str())
                .unwrap_or("")
                .to_ascii_lowercase();
            let is_gemini = name.contains("gemini");
            let is_3p = name.contains("claude") || name.contains("gpt");
            if !is_gemini && !is_3p {
                continue;
            }
            let Some(buckets) = grp.get("buckets").and_then(|v| v.as_array()) else {
                continue;
            };
            for b in buckets {
                let Some(rf) = b.get("remaining_fraction").and_then(|v| v.as_f64()) else {
                    continue;
                };
                let pct = (rf * 100.0).clamp(0.0, 100.0);
                let window = b
                    .get("window")
                    .and_then(|v| v.as_str())
                    .unwrap_or("")
                    .to_ascii_lowercase();
                let id = b
                    .get("id")
                    .and_then(|v| v.as_str())
                    .unwrap_or("")
                    .to_ascii_lowercase();
                let is_5h = window == "5h" || id.ends_with("-5h");
                let is_weekly = window == "weekly" || id.ends_with("-weekly");
                if is_gemini {
                    if is_5h {
                        q.gemini_5h_pct = pct;
                    } else if is_weekly {
                        q.gemini_weekly_pct = pct;
                    }
                } else if is_3p {
                    if is_5h {
                        q.third_party_5h_pct = pct;
                    } else if is_weekly {
                        q.third_party_weekly_pct = pct;
                    }
                }
            }
        }
        q.has_any().then_some(q)
    }
}

/// Extra AI CLI quotas (Grok, Claude Code, Claude Fable, GPT/Codex). Values are remaining % (0..100).
#[derive(Debug, Clone, Copy)]
pub struct ExtraAiQuotas {
    pub grok_remaining_pct: f64,
    pub claude_5h_pct: f64,
    pub claude_weekly_pct: f64,
    pub claude_fable_5h_pct: f64,
    pub codex_5h_pct: f64,
    pub codex_weekly_pct: f64,
}

impl Default for ExtraAiQuotas {
    fn default() -> Self {
        Self::none()
    }
}

impl ExtraAiQuotas {
    pub fn none() -> Self {
        Self {
            grok_remaining_pct: f64::NAN,
            claude_5h_pct: f64::NAN,
            claude_weekly_pct: f64::NAN,
            claude_fable_5h_pct: f64::NAN,
            codex_5h_pct: f64::NAN,
            codex_weekly_pct: f64::NAN,
        }
    }

    pub fn has_grok(&self) -> bool {
        !self.grok_remaining_pct.is_nan()
    }

    pub fn has_claude(&self) -> bool {
        !self.claude_5h_pct.is_nan() || !self.claude_weekly_pct.is_nan()
    }

    pub fn has_claude_fable(&self) -> bool {
        !self.claude_fable_5h_pct.is_nan()
    }

    pub fn has_codex(&self) -> bool {
        !self.codex_5h_pct.is_nan() || !self.codex_weekly_pct.is_nan()
    }
}

/// Parses `grok usage --json` (`usedPercent` -> remaining %).
pub fn parse_grok_quota_json(json: &str) -> Option<f64> {
    if json.trim().is_empty() {
        return None;
    }
    let doc: Value = serde_json::from_str(json).ok()?;
    if let Some(used) = doc.get("usedPercent").and_then(|v| v.as_f64()) {
        return Some((100.0 - used).clamp(0.0, 100.0));
    }
    if let Some(rem) = doc.get("remainingPercent").and_then(|v| v.as_f64()) {
        return Some(rem.clamp(0.0, 100.0));
    }
    None
}

/// Parses Claude Code statusline JSON (`rate_limits.five_hour`, `seven_day`, `fable_five_hour` / `fable`).
pub fn parse_claude_quota_json(json: &str) -> Option<(f64, f64, f64)> {
    if json.trim().is_empty() {
        return None;
    }
    let doc: Value = serde_json::from_str(json).ok()?;
    let rl = doc.get("rate_limits")?.as_object()?;
    let h5 = read_remaining(rl.get("five_hour"), "used_percentage");
    let wk = read_remaining(rl.get("seven_day"), "used_percentage");
    let mut fable = read_remaining(rl.get("fable_five_hour"), "used_percentage");
    if fable.is_nan() {
        fable = read_remaining(rl.get("fable"), "used_percentage");
    }
    (!h5.is_nan() || !wk.is_nan() || !fable.is_nan()).then_some((h5, wk, fable))
}

/// Parses a single JSONL line from Codex CLI local session logs (`rate_limits.primary`/`secondary`).
pub fn parse_codex_session_line(line: &str) -> Option<(f64, f64)> {
    if line.trim().is_empty() || !line.contains("rate_limits") {
        return None;
    }
    let doc: Value = serde_json::from_str(line).ok()?;
    let root = doc.get("payload").filter(|v| v.is_object()).unwrap_or(&doc);
    let rl = root.get("rate_limits")?.as_object()?;
    let p = read_remaining(rl.get("primary"), "used_percent");
    let s = read_remaining(rl.get("secondary"), "used_percent");
    (!p.is_nan() || !s.is_nan()).then_some((p, s))
}

fn read_remaining(obj: Option<&Value>, field: &str) -> f64 {
    obj.and_then(|v| v.get(field))
        .and_then(|v| v.as_f64())
        .map(|used| (100.0 - used).clamp(0.0, 100.0))
        .unwrap_or(f64::NAN)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn parses_real_agy_usage_json() {
        let json = r#"{
          "status": "SUCCESS",
          "command": {
            "name": "usage",
            "data": {
              "groups": [
                {
                  "name": "Gemini Models",
                  "buckets": [
                    { "id": "gemini-weekly", "window": "weekly", "remaining_fraction": 0.8584 },
                    { "id": "gemini-5h", "window": "5h", "remaining_fraction": 0.7542 }
                  ]
                },
                {
                  "name": "Claude and GPT models",
                  "buckets": [
                    { "id": "3p-weekly", "window": "weekly", "remaining_fraction": 1 },
                    { "id": "3p-5h", "window": "5h", "remaining_fraction": 0.9 }
                  ]
                }
              ]
            }
          }
        }"#;
        let q = AntigravityQuota::try_parse_json(json).unwrap();
        assert!((q.gemini_5h_pct - 75.42).abs() < 0.01);
        assert!((q.gemini_weekly_pct - 85.84).abs() < 0.01);
        assert!((q.third_party_5h_pct - 90.0).abs() < 0.01);
        assert!((q.third_party_weekly_pct - 100.0).abs() < 0.01);
    }

    #[test]
    fn parses_grok_claude_fable_and_codex() {
        let grok = parse_grok_quota_json(r#"{"status":"ok","usedPercent":42.5}"#).unwrap();
        assert!((grok - 57.5).abs() < 0.01);

        let (c5, cw, cf) = parse_claude_quota_json(
            r#"{"rate_limits":{"five_hour":{"used_percentage":25},"seven_day":{"used_percentage":60},"fable_five_hour":{"used_percentage":15}}}"#,
        )
        .unwrap();
        assert!((c5 - 75.0).abs() < 0.01);
        assert!((cw - 40.0).abs() < 0.01);
        assert!((cf - 85.0).abs() < 0.01);

        let (p, s) = parse_codex_session_line(
            r#"{"payload":{"rate_limits":{"primary":{"used_percent":10},"secondary":{"used_percent":35}}}}"#,
        )
        .unwrap();
        assert!((p - 90.0).abs() < 0.01);
        assert!((s - 65.0).abs() < 0.01);
    }

    #[test]
    fn bad_inputs_return_none() {
        assert!(AntigravityQuota::try_parse_json("").is_none());
        assert!(AntigravityQuota::try_parse_json("{").is_none());
        assert!(parse_grok_quota_json("{}").is_none());
        assert!(parse_claude_quota_json("{}").is_none());
        assert!(parse_codex_session_line(r#"{"payload":{}}"#).is_none());
    }
}

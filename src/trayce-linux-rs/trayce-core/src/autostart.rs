use std::fs;
use std::path::{Path, PathBuf};

pub const AUTOSTART_FILE_NAME: &str = "trayce-monitor.desktop";

pub struct Autostart {
    dir: PathBuf,
    exec_line: String,
    file_path: PathBuf,
}

impl Autostart {
    pub fn new(autostart_dir: impl Into<PathBuf>, exec_line: impl Into<String>) -> Self {
        let dir = autostart_dir.into();
        let file_path = dir.join(AUTOSTART_FILE_NAME);
        Self {
            dir,
            exec_line: exec_line.into(),
            file_path,
        }
    }

    pub fn file_path(&self) -> &Path {
        &self.file_path
    }

    pub fn is_enabled(&self) -> bool {
        let Ok(text) = fs::read_to_string(&self.file_path) else {
            return false;
        };
        for raw in text.lines() {
            let l = raw.trim().replace(' ', "");
            if l.eq_ignore_ascii_case("Hidden=true")
                || l.eq_ignore_ascii_case("X-GNOME-Autostart-enabled=false")
            {
                return false;
            }
        }
        true
    }

    pub fn set(&self, on: bool) -> std::io::Result<()> {
        if on {
            fs::create_dir_all(&self.dir)?;
            let tmp = self.file_path.with_extension("desktop.tmp");
            fs::write(&tmp, Self::content(&self.exec_line))?;
            fs::rename(tmp, &self.file_path)?;
        } else if self.file_path.exists() {
            fs::remove_file(&self.file_path)?;
        }
        Ok(())
    }

    pub fn content(exec_line: &str) -> String {
        format!(
            "[Desktop Entry]\nType=Application\nName=Trayce Monitor\nComment=Monitor de sistema leve na bandeja\nExec={exec_line}\nIcon=trayce-monitor\nTerminal=false\nCategories=System;Monitor;\nX-GNOME-Autostart-enabled=true\nX-GNOME-Autostart-Delay=3\n"
        )
    }

    pub fn exec_arg(a: &str) -> String {
        let safe = !a.is_empty()
            && a.chars()
                .all(|c| c.is_ascii_alphanumeric() || "-_./=:+,@^".contains(c));
        if safe {
            return a.to_string();
        }
        let mut out = String::from("\"");
        for c in a.chars() {
            if matches!(c, '"' | '`' | '$' | '\\') {
                out.push('\\');
            }
            out.push(c);
        }
        out.push('"');
        out.replace('%', "%%")
    }
}

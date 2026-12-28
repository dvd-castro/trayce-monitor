use std::process::Command;

use trayce_core::alert_tracker::AlertMessage;

/// Envia notificacao de GPU quente usando `notify-send` quando disponivel (evita manter conexao extra).
pub fn send_alert(msg: &AlertMessage) {
    let _ = Command::new("notify-send")
        .args([
            "--app-name=Trayce Monitor",
            "--icon=trayce-monitor",
            "--urgency=critical",
            &msg.title,
            &msg.body,
        ])
        .spawn();
}

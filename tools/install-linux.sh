#!/usr/bin/env bash
# Instala o Trayce Monitor para o USUARIO atual (sem sudo): binario em ~/.local/share/trayce-monitor, atalho em
# ~/.local/bin, entrada no menu de aplicativos, icone e INICIO AUTOMATICO com a sessao (ligado por padrao).
# Rode de dentro da pasta extraida do .tar.gz.
#   ./install-linux.sh                    instala (autostart ligado)
#   ./install-linux.sh --no-autostart     instala sem o inicio automatico
#   ./install-linux.sh --uninstall        remove tudo (mantem a configuracao)
#   ./install-linux.sh --uninstall --purge   remove tambem ~/.config/trayce-monitor
# Variaveis: respeita XDG_DATA_HOME e XDG_CONFIG_HOME. Nada fora desses caminhos e tocado.
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
DATA="${XDG_DATA_HOME:-$HOME/.local/share}"
CONF="${XDG_CONFIG_HOME:-$HOME/.config}"
BIN="${HOME}/.local/bin"
APPDIR="$DATA/trayce-monitor"
AUTOSTART="$CONF/autostart/trayce-monitor.desktop"
MENU="$DATA/applications/trayce-monitor.desktop"
DO_AUTOSTART=1; UNINSTALL=0; PURGE=0
while [[ $# -gt 0 ]]; do
  case "$1" in
    --no-autostart) DO_AUTOSTART=0 ;;
    --uninstall) UNINSTALL=1 ;;
    --purge) PURGE=1 ;;
    -h|--help) sed -n '2,10p' "$0"; exit 0 ;;
    *) echo "opcao desconhecida: $1" >&2; exit 2 ;;
  esac; shift
done

# Exec do .desktop: entre aspas se tiver espaco ou caractere reservado (spec Desktop Entry)
exec_quote() {
  local s="$1"
  if [[ "$s" =~ ^[A-Za-z0-9_./:+,@^=-]+$ ]]; then printf '%s' "$s"; return; fi
  s="${s//\\/\\\\}"; s="${s//\"/\\\"}"; s="${s//\`/\\\`}"; s="${s//\$/\\\$}"; s="${s//%/%%}"
  printf '"%s"' "$s"
}

if [[ $UNINSTALL -eq 1 ]]; then
  rm -f "$AUTOSTART" "$MENU" "$BIN/trayce-monitor"
  rm -rf "$APPDIR"
  for s in 48 128 256; do rm -f "$DATA/icons/hicolor/${s}x${s}/apps/trayce-monitor.png"; done
  [[ $PURGE -eq 1 ]] && rm -rf "$CONF/trayce-monitor"
  command -v update-desktop-database >/dev/null && update-desktop-database "$DATA/applications" 2>/dev/null || true
  echo "Trayce Monitor removido. Se ele estiver aberto, saia pelo menu do indicador."
  [[ $PURGE -eq 1 ]] || echo "Configuracao mantida em $CONF/trayce-monitor (use --purge para apagar)."
  exit 0
fi

[[ -x "$HERE/app/trayce-monitor" ]] || { echo "nao achei app/trayce-monitor ao lado deste script; rode de dentro da pasta extraida" >&2; exit 1; }

mkdir -p "$APPDIR" "$BIN" "$DATA/applications" "$CONF/autostart"
rm -rf "$APPDIR"; mkdir -p "$APPDIR"
cp -a "$HERE/app/." "$APPDIR/"
ln -sf "$APPDIR/trayce-monitor" "$BIN/trayce-monitor"
for s in 48 128 256; do
  install -Dm644 "$HERE/icons/trayce-monitor-$s.png" "$DATA/icons/hicolor/${s}x${s}/apps/trayce-monitor.png"
done

EXEC="$(exec_quote "$BIN/trayce-monitor")"
cat > "$MENU" <<DESK
[Desktop Entry]
Type=Application
Name=Trayce Monitor
Comment=Monitor de sistema leve na bandeja
Exec=$EXEC
Icon=trayce-monitor
Terminal=false
Categories=System;Monitor;
StartupNotify=false
Actions=Panel;

[Desktop Action Panel]
Name=Abrir painel
Exec=$EXEC --panel
DESK

if [[ $DO_AUTOSTART -eq 1 ]]; then
  cat > "$AUTOSTART" <<DESK
[Desktop Entry]
Type=Application
Name=Trayce Monitor
Comment=Monitor de sistema leve na bandeja
Exec=$EXEC
Icon=trayce-monitor
Terminal=false
Categories=System;Monitor;
X-GNOME-Autostart-enabled=true
X-GNOME-Autostart-Delay=3
DESK
  echo "Inicio automatico: LIGADO ($AUTOSTART)"
else
  rm -f "$AUTOSTART"
  echo "Inicio automatico: desligado (--no-autostart)"
fi
command -v update-desktop-database >/dev/null && update-desktop-database "$DATA/applications" 2>/dev/null || true
command -v gtk-update-icon-cache >/dev/null && gtk-update-icon-cache -q -t "$DATA/icons/hicolor" 2>/dev/null || true

echo "Instalado em $APPDIR (atalho: $BIN/trayce-monitor)."
echo "Abra pelo menu de aplicativos ou rode: $BIN/trayce-monitor   (precisa do GNOME com a extensao AppIndicator ativa)"

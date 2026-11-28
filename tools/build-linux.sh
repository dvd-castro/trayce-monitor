#!/usr/bin/env bash
# Gera o pacote auto-contido do Trayce Monitor para Linux x64: out/linux/trayce-monitor-<versao>-linux-x64.tar.gz
# Uso: tools/build-linux.sh [--version 0.1.0] [--out DIR] [--aot auto|on|off]
#   --aot auto (padrao)  NativeAOT se houver gcc e zlib estatica; senao .NET auto-contido com trimming parcial.
#   --aot on             NativeAOT; falha se nao der.   --aot off   .NET auto-contido com trimming parcial.
# Precisa: dotnet-sdk-10.0 e acesso ao NuGet (restauracao). NativeAOT precisa tambem de gcc e zlib1g-dev.
set -euo pipefail

VERSION="0.1.0"; AOT="auto"
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
OUT="$ROOT/out/linux"
while [[ $# -gt 0 ]]; do
  case "$1" in
    --version) VERSION="${2:?}"; shift 2 ;;
    --out) OUT="${2:?}"; shift 2 ;;
    --aot) AOT="${2:?}"; shift 2 ;;
    -h|--help) sed -n '2,8p' "$0"; exit 0 ;;
    *) echo "opcao desconhecida: $1" >&2; exit 2 ;;
  esac
done
command -v dotnet >/dev/null || { echo "dotnet nao encontrado (instale o dotnet-sdk-10.0)" >&2; exit 1; }

NAME="trayce-monitor-${VERSION}-linux-x64"
STAGE="$OUT/$NAME"
rm -rf "$STAGE" "$OUT/$NAME.tar.gz"
mkdir -p "$STAGE/app"

can_aot() { command -v gcc >/dev/null && [[ -e /usr/lib/x86_64-linux-gnu/libz.a || -e /usr/lib64/libz.a || -e /usr/lib/libz.a ]]; }
MODE="trim"
case "$AOT" in
  on) MODE="aot" ;;
  auto) can_aot && MODE="aot" ;;
  off) MODE="trim" ;;
  *) echo "--aot deve ser auto, on ou off" >&2; exit 2 ;;
esac

COMMON=(-c Release -r linux-x64 -p:Version="$VERSION" -p:IncludeSourceRevisionInInformationalVersion=false -o "$STAGE/app")
echo ">> publicando ($MODE)"
if [[ "$MODE" == "aot" ]]; then
  if ! dotnet publish "$ROOT/src/Trayce.Linux" "${COMMON[@]}" -p:PublishAot=true -p:CppCompilerAndLinker=gcc -p:ObjCopyName=objcopy -p:OptimizationPreference=Size; then
    [[ "$AOT" == "on" ]] && { echo "NativeAOT falhou" >&2; exit 1; }
    echo ">> NativeAOT falhou; usando auto-contido com trimming" >&2
    rm -rf "$STAGE/app"; mkdir -p "$STAGE/app"; MODE="trim"
  fi
fi
if [[ "$MODE" == "trim" ]]; then
  dotnet publish "$ROOT/src/Trayce.Linux" "${COMMON[@]}" --self-contained -p:PublishTrimmed=true -p:TrimMode=partial \
    -p:DebuggerSupport=false -p:EventSourceSupport=false
fi
rm -f "$STAGE"/app/*.pdb "$STAGE"/app/*.dbg

# icones do app (PNG da marca) e instalador
mkdir -p "$STAGE/icons"
for s in 48 128 256; do cp "$ROOT/assets/brand/png/trayce-icone-app-$s.png" "$STAGE/icons/trayce-monitor-$s.png"; done
cp "$ROOT/tools/install-linux.sh" "$STAGE/install-linux.sh"; chmod +x "$STAGE/install-linux.sh"
cp "$ROOT/LICENSE" "$STAGE/LICENSE"
printf '%s\n' "modo=$MODE" "versao=$VERSION" > "$STAGE/BUILD-INFO.txt"

tar -C "$OUT" -czf "$OUT/$NAME.tar.gz" "$NAME"
( cd "$OUT" && sha256sum "$NAME.tar.gz" > "$NAME.tar.gz.sha256" )
echo ">> pronto: $OUT/$NAME.tar.gz ($MODE)"
du -h "$OUT/$NAME.tar.gz" | cut -f1

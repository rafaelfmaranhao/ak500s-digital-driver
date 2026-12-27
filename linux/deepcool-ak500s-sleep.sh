#!/usr/bin/env bash
set -euo pipefail

# Hook opcional para /usr/lib/systemd/system-sleep/
# Apaga o visor LED ao suspender o sistema; ao retornar, o daemon reconecta automaticamente.
DRIVER_BIN="${AK500S_DRIVER_BIN:-/usr/local/bin/deepcool-ak500s-driver}"

if [[ "${1:-}" == "pre" && -x "$DRIVER_BIN" ]]; then
    "$DRIVER_BIN" --off || true
fi

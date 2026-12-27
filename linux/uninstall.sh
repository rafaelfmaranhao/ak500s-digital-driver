#!/usr/bin/env bash
set -euo pipefail

INSTALL_BIN="${HOME}/.local/bin/deepcool-ak500s-driver"
SERVICE_FILE="${XDG_CONFIG_HOME:-${HOME}/.config}/systemd/user/deepcool-ak500s.service"

echo "[AK500S] Parando e desabilitando serviço systemd --user..."
systemctl --user disable --now deepcool-ak500s.service 2>/dev/null || true

if [[ -f "$SERVICE_FILE" ]]; then
    echo "[AK500S] Removendo ${SERVICE_FILE}..."
    rm -f "$SERVICE_FILE"
    systemctl --user daemon-reload
fi

if [[ -f "$INSTALL_BIN" ]]; then
    echo "[AK500S] Removendo ${INSTALL_BIN}..."
    rm -f "$INSTALL_BIN"
fi

echo "[AK500S] Remoção concluída."
echo "Se desejar remover também a regra udev:"
echo "  sudo rm -f /etc/udev/rules.d/70-deepcool-ak500s.rules && sudo udevadm control --reload-rules"
echo "Se instalou o hook de suspensão:"
echo "  sudo rm -f /usr/lib/systemd/system-sleep/deepcool-ak500s"

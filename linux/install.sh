#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"

INSTALL_BIN_DIR="${HOME}/.local/bin"
INSTALL_BIN="${INSTALL_BIN_DIR}/deepcool-ak500s-driver"
SERVICE_DIR="${XDG_CONFIG_HOME:-${HOME}/.config}/systemd/user"
SERVICE_FILE="${SERVICE_DIR}/deepcool-ak500s.service"
UDEV_RULE_SRC="${SCRIPT_DIR}/70-deepcool-ak500s.rules"
UDEV_RULE_DST="/etc/udev/rules.d/70-deepcool-ak500s.rules"
OLD_UDEV_RULE_DST="/etc/udev/rules.d/99-deepcool-ak500s.rules"
BUILT_BIN="${REPO_ROOT}/dist/linux-x64/deepcool-ak500s-driver"

if [[ ! -x "$BUILT_BIN" ]]; then
    echo "[AK500S] Compilando binário NativeAOT para Linux..."
    dotnet publish "${REPO_ROOT}/src/DeepCoolAk500sDriver.Linux/DeepCoolAk500sDriver.Linux.csproj" \
        -c Release -r linux-x64 -o "${REPO_ROOT}/dist/linux-x64"
fi

echo "[AK500S] Instalando binário em ${INSTALL_BIN}..."
mkdir -p "$INSTALL_BIN_DIR" "$SERVICE_DIR"
install -m 755 "$BUILT_BIN" "$INSTALL_BIN"

echo "[AK500S] Instalando unit systemd em ${SERVICE_FILE}..."
install -m 644 "${SCRIPT_DIR}/deepcool-ak500s.service" "$SERVICE_FILE"

if [[ ! -f "$UDEV_RULE_DST" || -f "$OLD_UDEV_RULE_DST" ]]; then
    echo ""
    echo "[AK500S] Regra udev ainda não instalada corretamente em ${UDEV_RULE_DST}."
    if [[ -t 0 ]] && command -v sudo >/dev/null 2>&1; then
        read -r -p "Deseja instalar a regra udev agora com sudo? [s/N] " REPLY
        if [[ "$REPLY" =~ ^[sSyY]$ ]]; then
            sudo rm -f "$OLD_UDEV_RULE_DST"
            sudo install -m 644 "$UDEV_RULE_SRC" "$UDEV_RULE_DST"
            sudo udevadm control --reload-rules
            sudo udevadm trigger --subsystem-match=hidraw --action=change
        else
            echo "Para instalar manualmente:"
            echo "  sudo rm -f \"${OLD_UDEV_RULE_DST}\""
            echo "  sudo install -m 644 \"${UDEV_RULE_SRC}\" \"${UDEV_RULE_DST}\""
            echo "  sudo udevadm control --reload-rules && sudo udevadm trigger --subsystem-match=hidraw --action=change"
        fi
    else
        echo "Execute manualmente para permitir acesso sem root ao /dev/hidraw*:"
        echo "  sudo rm -f \"${OLD_UDEV_RULE_DST}\""
        echo "  sudo install -m 644 \"${UDEV_RULE_SRC}\" \"${UDEV_RULE_DST}\""
        echo "  sudo udevadm control --reload-rules && sudo udevadm trigger --subsystem-match=hidraw --action=change"
    fi
fi

echo ""
echo "[AK500S] Ativando e iniciando serviço systemd --user..."
systemctl --user daemon-reload
systemctl --user enable --now deepcool-ak500s.service

echo ""
echo "[AK500S] Instalação concluída!"
echo "  Status: systemctl --user status deepcool-ak500s.service"
echo "  Logs:   journalctl --user -u deepcool-ak500s.service -f"
echo "  Teste:  ${INSTALL_BIN} --test"
echo ""
echo "Opcional (apagar visor ao suspender):"
echo "  sudo install -m 755 \"${SCRIPT_DIR}/deepcool-ak500s-sleep.sh\" /usr/lib/systemd/system-sleep/deepcool-ak500s"
echo "  (Ajuste AK500S_DRIVER_BIN ou copie o binário para /usr/local/bin/deepcool-ak500s-driver)"

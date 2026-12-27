# Driver DeepCool Digital — Lightweight Driver (C# / .NET 10)

> [!NOTE]
> **Aviso Legal (Disclaimer):** Este é um projeto independente, comunitário e **não-oficial**, desenvolvido para fins de interoperabilidade de hardware. Este projeto não possui nenhuma afiliação, endosso ou vínculo com a DeepCool. Todos os nomes de produtos e marcas registradas pertencem aos seus respectivos proprietários.

Um driver/monitor de status **ultraleve** para o cooler **DeepCool AK500S Digital** no **Windows** e no **Linux**, escrito do zero em **C# (.NET 10)** com núcleo compartilhado.

Enquanto o software oficial (baseado em Electron/Chromium + múltiplos serviços em segundo plano) consome mais de **250 MB de RAM**:
- No **Windows**, roda diretamente na **Bandeja do Sistema (System Tray)** consumindo apenas **~12 a 18 MB de RAM** e **< 0,1% de CPU**.
- No **Linux**, roda como daemon nativo (**NativeAOT**, sem exigir runtime `.NET` instalado) lendo sensores direto do kernel (`/proc/stat` e `/sys/class/hwmon`) e escrevendo direto em `/dev/hidraw*`.

---

## Principais Recursos

### Comuns (Windows e Linux)
- **Núcleo Unificado (`Core`):** Protocolo USB HID, validação de `config.json` (com *source generator* compatível com NativeAOT), controle de modos (`Temperature`, `Usage`, `Dynamic`) e diagnóstico (`--test`).
- **Sincronização Automática com `config.json`:** Alterações salvas manualmente no arquivo são aplicadas em tempo real (sem reiniciar). No Linux, também é possível enviar `SIGHUP` para recarregar imediatamente.
- **Reconexão Automática:** Reconecta sozinho ao cooler em caso de falha de E/S ou retorno de suspensão.

### Windows
- **Consumo Mínimo de Recursos:**
  - **Uso da CPU (%):** Lido diretamente via API nativa Win32 (`GetSystemTimes`).
  - **Temperatura da CPU (°C):** Lida via `LibreHardwareMonitorLib` com **apenas** o módulo de CPU ativo (`CPU Package` / `Core (Tctl/Tdie)`), com fallback para WMI.
- **Ícone Dinâmico no System Tray:** Exibe a temperatura atual da CPU perto do relógio e menu de contexto rápido.
- **Inicialização com o Windows (Sem Popup UAC):** Tarefa agendada (`schtasks /RL HIGHEST`).
- **Gerenciamento de Energia:** Apaga automaticamente o visor LED ao encerrar, suspender ou desligar o Windows.

### Linux
- **Binário Nativo Único (`NativeAOT`):** Sem dependências externas (nem `libudev`, nem runtime `.NET`).
- **Sem Root:** Acesso ao cooler via regra `udev` (`/dev/hidraw*`) e leitura de sensores sem privilégios elevados.
- **Integração com `systemd`:** Unit `systemd --user`, `SIGTERM`/`SIGINT` apagam o visor antes de encerrar, `SIGHUP` recarrega o `config.json`, e hook opcional `system-sleep` para apagar o visor ao suspender.
- **CLI de Controle:** Suporta `--test`, `--off`, `--config <arquivo>` e `-h`/`--help`.

---

## Protocolo USB HID (Documentação Técnica)

O **DeepCool AK500S Digital** comunica-se como um dispositivo USB HID padrão:
- **Vendor ID (VID):** `0x3633` (`13875`)
- **Product ID (PID):** `0x0004` (`4`)
- **Output Report Length:** `64` bytes (Report ID `0x10` + 63 bytes, preenchido com zeros à direita)

### 1. Pacote de Atualização de Sensores (7 Bytes)
Enviado a cada `1000 ms` no formato `[Byte0, Byte1, Byte2, Byte3, Byte4, Byte5, Byte6]`:

| Byte | Nome | Valores | Descrição |
| :---: | :--- | :---: | :--- |
| **0** | `Report ID` | `0x10` (`16`) | Identificador fixo do relatório HID |
| **1** | `Modo / Unidade` | `0x13` (`19`)<br>`0x23` (`35`)<br>`0x4C` (`76`) | Temperatura em **°C**<br>Temperatura em **°F**<br>Uso da CPU em **%** |
| **2** | `Barra de Uso` | `1` a `10` | Quantidade de barras acesas no topo do visor (`Math.Round(cpuUsage / 10.0)`, mín. `1`) |
| **3** | `Centena` | `0` a `9` | Primeiro dígito do valor numérico (`(valor / 100) % 10`) |
| **4** | `Dezena` | `0` a `9` | Segundo dígito do valor numérico (`(valor / 10) % 10`) |
| **5** | `Unidade` | `0` a `9` | Terceiro dígito do valor numérico (`valor % 10`) |
| **6** | `Alerta` | `0x00` ou `0x01` | `1` faz o visor piscar (alerta de superaquecimento), `0` mantém fixo |

#### Exemplos de Pacotes:
- **45 °C, 25% de uso da CPU, Modo °C, Alerta Desligado:**
  - Decimal: `[16, 19, 3, 0, 4, 5, 0]`
  - Hexadecimal: `10 13 03 00 04 05 00`
- **95 °C, 85% de uso da CPU, Modo °C, Alerta Ligado:**
  - Decimal: `[16, 19, 9, 0, 9, 5, 1]`
  - Hexadecimal: `10 13 09 00 09 05 01`
- **45 °C, 25% de uso da CPU, Modo Uso (%), Alerta Desligado:**
  - Decimal: `[16, 76, 3, 0, 2, 5, 0]`
  - Hexadecimal: `10 4C 03 00 02 05 00`

### 2. Pacote para Desligar o Visor LED (20 Bytes)
Para apagar completamente o display do cooler:
- **Decimal:** `[16, 104, 1, 4, 13, 1, 0, 5, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 128, 22]`
- **Hexadecimal:** `10 68 01 04 0D 01 00 05 00 00 00 00 00 00 00 00 00 00 80 16`

> [!TIP]
> **Correção do Alerta em Fahrenheit (°F):** No software oficial, a condição de alerta de temperatura em Fahrenheit compara o valor ainda em Celsius contra `194` antes da conversão (`32 + C * 1.8`), impedindo que o alarme dispare abaixo de 194 °C. Neste driver, a verificação de limite térmico é sempre feita corretamente sobre a temperatura real em Celsius.

---

## Estrutura do Projeto

- `src/DeepCoolAk500sDriver.Core/`: Biblioteca compartilhada (`net10.0`, AOT-safe, zero pacotes NuGet):
  - `Ak500sProtocol.cs`: Construção dos pacotes de 7 bytes (sensores) e 20 bytes (desligar visor).
  - `AppConfig.cs`: Persistência, validação e serialização *source-generated* do `config.json`.
  - `IAk500sHidClient.cs` e `ICpuSensorReader.cs`: Interfaces de abstração de plataforma.
  - `DisplayController.cs`: Lógica de seleção de modo (`Temperature`, `Usage`, `Dynamic`) e envio.
  - `DiagnosticRunner.cs`: Fluxo compartilhado do comando `--test`.
- `src/DeepCoolAk500sDriver.Windows/`: Frontend WinForms (`net10.0-windows`):
  - `WindowsHidClient.cs`: Comunicação USB HID via `HidSharp`.
  - `WindowsCpuSensorReader.cs`: Uso via `GetSystemTimes` e temperatura via `LibreHardwareMonitorLib` / WMI.
  - `TrayApplicationContext.cs`: Ícone dinâmico na Bandeja do Sistema, menu de contexto e eventos de energia.
  - `Program.cs`: Instância única (`Mutex`) e suporte a `--test`.
- `src/DeepCoolAk500sDriver.Linux/`: Daemon nativo Linux (`net10.0`, `PublishAot=true`):
  - `LinuxHidClient.cs`: Escrita direta em `/dev/hidraw*` localizando via `/sys/class/hidraw/hidraw*/device/uevent`.
  - `LinuxCpuSensorReader.cs`: Uso via `/proc/stat` e temperatura via `/sys/class/hwmon` (fallback `/sys/class/thermal`).
  - `Program.cs`: Lock de instância única, `PeriodicTimer`, `FileSystemWatcher`, sinais POSIX (`SIGTERM`/`SIGINT`/`SIGHUP`) e CLI (`--test`, `--off`, `--config`).
- `linux/`: Scripts e arquivos de integração (`70-deepcool-ak500s.rules`, `deepcool-ak500s.service`, `deepcool-ak500s-sleep.sh`, `install.sh`, `uninstall.sh`).

---

## Como Compilar e Publicar

### Pré-requisitos
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- No Linux, para compilar com **NativeAOT**: `clang` (ou `gcc`), `lld`/`ld` e headers/biblioteca `zlib`.

### Windows (Executável Único Standalone e Comprimido)
Funciona tanto no Windows quanto em cross-publish a partir do Linux (`EnableWindowsTargeting=true`):

```bash
dotnet publish src/DeepCoolAk500sDriver.Windows/DeepCoolAk500sDriver.Windows.csproj -c Release -r win-x64 -o dist/win-x64
```

Gera **`dist/win-x64/DeepCoolAk500sDriver.exe`** pronto para rodar sem exigir o .NET Runtime instalado (`SelfContained=true`, `PublishSingleFile=true`, `EnableCompressionInSingleFile=true`).

### Linux (Binário Nativo Único via NativeAOT)
```bash
dotnet publish src/DeepCoolAk500sDriver.Linux/DeepCoolAk500sDriver.Linux.csproj -c Release -r linux-x64 -o dist/linux-x64
```

Gera **`dist/linux-x64/deepcool-ak500s-driver`** sem exigir o .NET Runtime instalado.

---

## Instalação no Linux

### 1. Instalar regra `udev` (acesso sem root ao `/dev/hidraw*`)
```bash
sudo install -m 644 linux/70-deepcool-ak500s.rules /etc/udev/rules.d/70-deepcool-ak500s.rules
sudo udevadm control --reload-rules && sudo udevadm trigger --subsystem-match=hidraw --action=change
```

### 2. Instalar e ativar o serviço `systemd --user`
```bash
./linux/install.sh
```

O script instala o binário em `~/.local/bin/deepcool-ak500s-driver`, a unit em `~/.config/systemd/user/deepcool-ak500s.service`, e ativa o serviço imediatamente.

### 3. Comandos úteis no Linux
```bash
# Testar sensores e envio HID
deepcool-ak500s-driver --test

# Apagar o visor imediatamente
deepcool-ak500s-driver --off

# Usar arquivo de configuração customizado
deepcool-ak500s-driver --config /caminho/para/config.json

# Ver status e logs do serviço
systemctl --user status deepcool-ak500s.service
journalctl --user -u deepcool-ak500s.service -f

# Remover instalação
./linux/uninstall.sh
```

### 4. (Opcional) Apagar visor ao suspender o sistema
```bash
sudo install -m 755 linux/deepcool-ak500s-sleep.sh /usr/lib/systemd/system-sleep/deepcool-ak500s
```
*(O hook executa `/usr/local/bin/deepcool-ak500s-driver --off` por padrão; copie o binário para lá ou ajuste `AK500S_DRIVER_BIN`.)*

---

## Testar Comunicação via Linha de Comando

Windows:
```powershell
.\dist\win-x64\DeepCoolAk500sDriver.exe --test
```

Linux:
```bash
./dist/linux-x64/deepcool-ak500s-driver --test
```

---

## Configuração (`config.json`)

Na primeira execução, o arquivo `config.json` é criado automaticamente em:
- **Windows:** ao lado do executável (`<pasta-do-exe>\config.json`)
- **Linux:** `$XDG_CONFIG_HOME/deepcool-ak500s/config.json` (normalmente `~/.config/deepcool-ak500s/config.json`) ou `/etc/deepcool-ak500s/config.json` se não houver `HOME`.
- **Override:** flag `--config <arquivo>` (Linux) ou variável de ambiente `AK500S_CONFIG_PATH`.

```json
{
  "Mode": "Temperature",
  "Unit": "Celsius",
  "DisplayEnabled": true,
  "OverheatAlertEnabled": true,
  "OverheatThresholdCelsius": 90,
  "UpdateIntervalMs": 1000,
  "DynamicSwitchTicks": 5
}
```

- **`Mode`**: `"Temperature"`, `"Usage"` ou `"Dynamic"`
- **`Unit`**: `"Celsius"` ou `"Fahrenheit"`
- **`DisplayEnabled`**: `true` (visor ligado) ou `false` (visor apagado)
- **`OverheatAlertEnabled`**: `true` ou `false`
- **`OverheatThresholdCelsius`**: Temperatura limite em °C para piscar o visor (padrão: `90`)
- **`UpdateIntervalMs`**: Intervalo de atualização em milissegundos (padrão: `1000`)
- **`DynamicSwitchTicks`**: Quantidade de ciclos em cada tela no modo Dinâmico (padrão: `5`)

---

## Licença

Distribuído sob a licença **MIT**. Veja o arquivo [LICENSE](LICENSE) para mais detalhes.

# DeepCool AK500S Digital — Lightweight Driver (C# / .NET 8)

> [!NOTE]
> **Aviso Legal (Disclaimer):** Este é um projeto independente, comunitário e **não-oficial**, desenvolvido para fins de interoperabilidade de hardware. Este projeto não possui nenhuma afiliação, endosso ou vínculo com a DeepCool. Todos os nomes de produtos e marcas registradas pertencem aos seus respectivos proprietários.

Um driver/monitor de status **ultraleve** para o cooler **DeepCool AK500S Digital** no Windows, escrito do zero em **C# (.NET 8)**.

Enquanto o software oficial (baseado em Electron/Chromium + múltiplos serviços em segundo plano) consome mais de **250 MB de RAM**, este aplicativo roda diretamente na **Bandeja do Sistema (System Tray)** sem janelas pesadas, consumindo apenas **~12 a 18 MB de RAM** e **< 0,1% de CPU**.

---

## Principais Recursos

- **Consumo Mínimo de Recursos:**
  - **Uso da CPU (%):** Lido diretamente via API nativa Win32 (`GetSystemTimes`), com zero alocação de memória.
  - **Temperatura da CPU (°C):** Lida via `LibreHardwareMonitorLib` com **apenas** o módulo de CPU ativo (`CPU Package` / `Core (Tctl/Tdie)`), sem desperdiçar ciclos de CPU monitorando placas de vídeo, discos ou placas-mãe.
- **Ícone Dinâmico no System Tray:**
  - Exibe a temperatura atual da CPU diretamente no ícone perto do relógio do Windows.
  - Menu de contexto rápido (clique direito) para alternar modos, ajustar o alerta de temperatura ou desligar o visor LED.
- **Sincronização Automática com `config.json`:**
  - Todas as opções alteradas no menu da bandeja são salvas automaticamente em `config.json`.
  - Se você editar e salvar o `config.json` manualmente no Bloco de Notas, o driver aplica as mudanças em tempo real sem precisar reiniciar.
- **Inicialização com o Windows (Sem Popup UAC):**
  - Opção integrada no menu para iniciar junto com o Windows criando uma Tarefa Agendada (`schtasks /RL HIGHEST`), permitindo acesso aos sensores térmicos da CPU no logon sem exibir janelas de confirmação do UAC a cada boot.
- **Gerenciamento de Energia:**
  - Apaga automaticamente o visor LED do cooler ao encerrar o programa, suspender o PC ou desligar o Windows, e reconecta automaticamente ao retornar da suspensão.

---

## Protocolo USB HID (Documentação Técnica)

O **DeepCool AK500S Digital** comunica-se como um dispositivo USB HID padrão:
- **Vendor ID (VID):** `0x3633` (`13875`)
- **Product ID (PID):** `0x0004` (`4`)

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

- [`DeepCoolAk500sDriver/Ak500sProtocol.cs`](DeepCoolAk500sDriver/Ak500sProtocol.cs): Construção dos pacotes de 7 bytes (sensores) e 20 bytes (desligar visor).
- [`DeepCoolAk500sDriver/Ak500sHidClient.cs`](DeepCoolAk500sDriver/Ak500sHidClient.cs): Comunicação USB HID via `HidSharp` com reconexão automática.
- [`DeepCoolAk500sDriver/CpuSensorReader.cs`](DeepCoolAk500sDriver/CpuSensorReader.cs): Leitura de uso da CPU via Win32 `GetSystemTimes` e temperatura via `LibreHardwareMonitorLib`.
- [`DeepCoolAk500sDriver/AppConfig.cs`](DeepCoolAk500sDriver/AppConfig.cs): Persistência e validação do arquivo `config.json`.
- [`DeepCoolAk500sDriver/TrayApplicationContext.cs`](DeepCoolAk500sDriver/TrayApplicationContext.cs): Ícone dinâmico na Bandeja do Sistema, menu de contexto e monitoramento de eventos de energia.
- [`DeepCoolAk500sDriver/Program.cs`](DeepCoolAk500sDriver/Program.cs): Ponto de entrada com controle de instância única (`Mutex`) e modo de diagnóstico (`--test`).

---

## Como Compilar e Gerar o Executável Único

### Pré-requisitos
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) instalado no Windows.

### Gerar Executável Único (*Single-File*)
No terminal PowerShell, dentro da raiz do repositório:

```powershell
dotnet publish .\DeepCoolAk500sDriver\DeepCoolAk500sDriver.csproj -c Release -r win-x64 -o .\dist
```

Isso gerará apenas o arquivo **`.\dist\DeepCoolAk500sDriver.exe`** com todas as bibliotecas necessárias embutidas.

### Testar Comunicação via Linha de Comando
```powershell
.\dist\DeepCoolAk500sDriver.exe --test
```

---

## Configuração (`config.json`)

Na primeira execução, o arquivo `config.json` é criado automaticamente ao lado do executável:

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

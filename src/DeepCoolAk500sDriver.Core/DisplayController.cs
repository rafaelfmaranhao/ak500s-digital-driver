namespace DeepCoolAk500sDriver.Core;

public readonly record struct DisplayTickResult(
    float CpuTempCelsius,
    float CpuUsagePercent,
    bool IsConnected,
    bool ShowUsageDigits);

/// <summary>
/// Controla o ciclo de atualização do display (seleção de modo, alternância dinâmica e envio HID).
/// </summary>
public sealed class DisplayController(ICpuSensorReader sensorReader, IAk500sHidClient hidClient)
{
    private int _dynamicCounter;

    public void ResetDynamicCounter()
    {
        _dynamicCounter = 0;
    }

    public DisplayTickResult Tick(AppConfig config)
    {
        var (cpuTempC, cpuUsage) = sensorReader.ReadMetrics();

        if (!config.DisplayEnabled)
        {
            bool connected = hidClient.EnsureConnected();
            return new DisplayTickResult(cpuTempC, cpuUsage, connected, false);
        }

        bool showUsageDigits = false;
        if (config.Mode == DisplayMode.Usage)
        {
            showUsageDigits = true;
        }
        else if (config.Mode == DisplayMode.Dynamic)
        {
            // Segue a lógica de Ak500sUsbService: alterna entre Temperatura e Uso a cada DynamicSwitchTicks
            showUsageDigits = _dynamicCounter >= config.DynamicSwitchTicks;
            _dynamicCounter++;
            if (_dynamicCounter >= config.DynamicSwitchTicks * 2)
            {
                _dynamicCounter = 0;
            }
        }

        byte[] packet = Ak500sProtocol.BuildSensorPacket(
            cpuTempC,
            cpuUsage,
            showUsageDigits,
            config.Unit,
            config.OverheatAlertEnabled,
            config.OverheatThresholdCelsius);

        bool sent = hidClient.WritePacket(packet);
        return new DisplayTickResult(cpuTempC, cpuUsage, sent, showUsageDigits);
    }
}

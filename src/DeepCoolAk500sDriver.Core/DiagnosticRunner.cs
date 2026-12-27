namespace DeepCoolAk500sDriver.Core;

public static class DiagnosticRunner
{
    public static int Run(
        ICpuSensorReader sensorReader,
        IAk500sHidClient hidClient,
        AppConfig config,
        string? logFilePath = null)
    {
        var lines = new List<string>();
        void Log(string msg)
        {
            Console.WriteLine(msg);
            lines.Add(msg);
        }

        Log("=== Teste de Diagnóstico: DeepCool AK500S Digital Driver ===");
        Log($"[Config] Arquivo: {AppConfig.ConfigFilePath}");
        Log($"[Config] Modo: {config.Mode} | Unidade: {config.Unit} | Alerta: {config.OverheatAlertEnabled} (> {config.OverheatThresholdCelsius}°C)");

        sensorReader.ReadMetrics();
        Thread.Sleep(400);
        var (tempC, usage) = sensorReader.ReadMetrics();

        Log($"[Sensor] Fonte: {sensorReader.TempSensorName}");
        Log($"[Sensor] Temperatura CPU: {tempC:F1} °C | Uso CPU: {usage:F1}%");

        bool connected = hidClient.EnsureConnected();
        Log($"[USB HID] Status: {(connected ? "CONECTADO" : "NÃO ENCONTRADO / SEM ACESSO")} ({hidClient.DeviceName})");
        if (!string.IsNullOrWhiteSpace(hidClient.LastError))
        {
            Log($"[USB HID] Detalhe: {hidClient.LastError}");
        }

        byte[] packet = Ak500sProtocol.BuildSensorPacket(
            tempC,
            usage,
            showUsageDigits: config.Mode == DisplayMode.Usage,
            config.Unit,
            config.OverheatAlertEnabled,
            config.OverheatThresholdCelsius);

        Log($"[Protocolo] Pacote 7 bytes (Hex): {Convert.ToHexString(packet)} | Dec: [{string.Join(", ", packet)}]");

        bool sent = false;
        if (connected)
        {
            sent = hidClient.WritePacket(packet);
            Log($"[USB HID] Envio para o visor do cooler: {(sent ? "SUCESSO!" : "FALHA")}");
            if (!sent && !string.IsNullOrWhiteSpace(hidClient.LastError))
            {
                Log($"[USB HID] Erro no envio: {hidClient.LastError}");
            }
        }

        if (!string.IsNullOrWhiteSpace(logFilePath))
        {
            try
            {
                File.WriteAllLines(logFilePath, lines);
            }
            catch
            {
                // Ignora erro ao gravar log opcional
            }
        }

        return connected && sent ? 0 : 1;
    }
}

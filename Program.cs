using System.Runtime.InteropServices;

namespace DeepCoolAk500sDriver;

internal static class Program
{
    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int dwProcessId);

    private const int AttachParentProcess = -1;

    [STAThread]
    private static int Main(string[] args)
    {
        // Modo de teste rápido via linha de comando (--test) para verificar conexão HID e sensores
        if (args.Contains("--test", StringComparer.OrdinalIgnoreCase))
        {
            AttachConsole(AttachParentProcess);
            return RunDiagnosticTest();
        }

        // Garante instância única do driver em execução
        using var mutex = new Mutex(true, "Global\\DeepCoolAk500sDriver_SingleInstance", out bool createdNew);
        if (!createdNew)
        {
            return 0;
        }

        ApplicationConfiguration.Initialize();
        Application.Run(new TrayApplicationContext());
        return 0;
    }

    private static int RunDiagnosticTest()
    {
        var lines = new List<string>();
        void Log(string msg)
        {
            Console.WriteLine(msg);
            lines.Add(msg);
        }

        Log("=== Teste de Diagnóstico: DeepCool AK500S Digital Driver ===");
        var config = AppConfig.Load();
        Log($"[Config] Arquivo: {AppConfig.ConfigFilePath}");
        Log($"[Config] Modo: {config.Mode} | Unidade: {config.Unit} | Alerta: {config.OverheatAlertEnabled} (> {config.OverheatThresholdCelsius}°C)");

        using var sensorReader = new CpuSensorReader();
        sensorReader.ReadMetrics();
        Thread.Sleep(400);
        var (tempC, usage) = sensorReader.ReadMetrics();

        Log($"[Sensor] Fonte: {sensorReader.TempSensorName}");
        Log($"[Sensor] Temperatura CPU: {tempC:F1} °C | Uso CPU: {usage:F1}%");

        using var hid = new Ak500sHidClient();
        bool connected = hid.EnsureConnected();
        Log($"[USB HID] Status: {(connected ? "CONECTADO" : "NÃO ENCONTRADO")} ({hid.DeviceName})");

        byte[] packet = Ak500sProtocol.BuildSensorPacket(
            tempC,
            usage,
            showUsageDigits: config.Mode == DisplayMode.Usage,
            config.Unit,
            config.OverheatAlertEnabled,
            config.OverheatThresholdCelsius);

        Log($"[Protocolo] Pacote 7 bytes (Hex): {Convert.ToHexString(packet)} | Dec: [{string.Join(", ", packet)}]");

        if (connected)
        {
            bool sent = hid.WritePacket(packet);
            Log($"[USB HID] Envio para o visor do cooler: {(sent ? "SUCESSO!" : "FALHA")}");
        }

        File.WriteAllLines(Path.Combine(AppContext.BaseDirectory, "diagnostic.log"), lines);
        return connected ? 0 : 1;
    }
}

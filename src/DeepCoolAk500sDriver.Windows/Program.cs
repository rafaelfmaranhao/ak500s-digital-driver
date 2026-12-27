using System.Runtime.InteropServices;
using DeepCoolAk500sDriver.Core;

namespace DeepCoolAk500sDriver.Windows;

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
            var config = AppConfig.Load();
            using var sensorReader = new WindowsCpuSensorReader();
            using var hidClient = new WindowsHidClient();
            return DiagnosticRunner.Run(
                sensorReader,
                hidClient,
                config,
                Path.Combine(AppContext.BaseDirectory, "diagnostic.log"));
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
}

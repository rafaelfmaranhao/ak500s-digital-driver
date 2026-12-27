using System.Runtime.InteropServices;
using DeepCoolAk500sDriver.Core;

namespace DeepCoolAk500sDriver.Linux;

internal static partial class Program
{
    [LibraryImport("libc")]
    private static partial uint geteuid();

    private static async Task<int> Main(string[] args)
    {
        bool runTest = false;
        bool turnOff = false;
        bool showHelp = false;
        string? configPath = null;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (string.Equals(arg, "--test", StringComparison.OrdinalIgnoreCase))
            {
                runTest = true;
            }
            else if (string.Equals(arg, "--off", StringComparison.OrdinalIgnoreCase))
            {
                turnOff = true;
            }
            else if (string.Equals(arg, "--help", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(arg, "-h", StringComparison.OrdinalIgnoreCase))
            {
                showHelp = true;
            }
            else if (string.Equals(arg, "--config", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 >= args.Length)
                {
                    Console.Error.WriteLine("Erro: --config requer um caminho de arquivo.");
                    return 1;
                }

                configPath = args[++i];
            }
            else if (arg.StartsWith("--config=", StringComparison.OrdinalIgnoreCase))
            {
                configPath = arg["--config=".Length..];
            }
            else
            {
                Console.Error.WriteLine($"Argumento desconhecido: {arg}");
                PrintHelp();
                return 1;
            }
        }

        if (showHelp)
        {
            PrintHelp();
            return 0;
        }

        if (!string.IsNullOrWhiteSpace(configPath))
        {
            AppConfig.ConfigurePath(configPath);
        }

        if (turnOff)
        {
            using var hid = new LinuxHidClient();
            if (hid.TurnOffDisplay())
            {
                Console.WriteLine($"[USB HID] Visor desligado com sucesso ({hid.DeviceName}).");
                return 0;
            }

            Console.Error.WriteLine($"[USB HID] Falha ao desligar visor: {hid.LastError ?? "erro desconhecido"}");
            return 1;
        }

        if (runTest)
        {
            var testConfig = AppConfig.Load();
            using var testSensors = new LinuxCpuSensorReader();
            using var testHid = new LinuxHidClient();
            return DiagnosticRunner.Run(testSensors, testHid, testConfig);
        }

        return await RunDaemonAsync();
    }

    private static void PrintHelp()
    {
        Console.WriteLine("DeepCool AK500S Digital Driver (Linux)");
        Console.WriteLine();
        Console.WriteLine("Uso: deepcool-ak500s-driver [opções]");
        Console.WriteLine();
        Console.WriteLine("Opções:");
        Console.WriteLine("  --test             Executa diagnóstico de sensores e comunicação USB HID");
        Console.WriteLine("  --off              Envia comando para apagar o visor LED e encerra");
        Console.WriteLine("  --config <arquivo> Usa um arquivo config.json personalizado");
        Console.WriteLine("  -h, --help         Exibe esta ajuda");
        Console.WriteLine();
        Console.WriteLine($"Config padrão: {AppConfig.ConfigFilePath}");
        Console.WriteLine("Sinais: SIGTERM/SIGINT apagam o visor e encerram; SIGHUP recarrega o config.json.");
    }

    private static async Task<int> RunDaemonAsync()
    {
        using var lockStream = TryAcquireInstanceLock();
        if (lockStream == null)
        {
            Console.WriteLine("[AK500S] Outra instância do driver já está em execução.");
            return 0;
        }

        var config = AppConfig.Load();
        Console.WriteLine($"[AK500S] Iniciando daemon (config: {AppConfig.ConfigFilePath})");
        Console.WriteLine($"[AK500S] Modo: {config.Mode} | Unidade: {config.Unit} | Intervalo: {config.UpdateIntervalMs}ms | Alerta: {config.OverheatAlertEnabled} (>= {config.OverheatThresholdCelsius}°C)");

        using var sensorReader = new LinuxCpuSensorReader();
        using var hidClient = new LinuxHidClient();
        var controller = new DisplayController(sensorReader, hidClient);

        Console.WriteLine($"[Sensor] Fonte: {sensorReader.TempSensorName}");

        using var cts = new CancellationTokenSource();
        int reloadPending = 0;

        using var sigTerm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, ctx =>
        {
            ctx.Cancel = true;
            cts.Cancel();
        });
        using var sigInt = PosixSignalRegistration.Create(PosixSignal.SIGINT, ctx =>
        {
            ctx.Cancel = true;
            cts.Cancel();
        });
        using var sigHup = PosixSignalRegistration.Create(PosixSignal.SIGHUP, _ =>
        {
            Interlocked.Exchange(ref reloadPending, 1);
        });

        using var configWatcher = CreateConfigWatcher(() => Interlocked.Exchange(ref reloadPending, 1));

        bool? lastConnected = null;
        string? lastError = null;
        var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(config.UpdateIntervalMs));

        try
        {
            while (!cts.Token.IsCancellationRequested)
            {
                if (Interlocked.Exchange(ref reloadPending, 0) == 1)
                {
                    var reloaded = AppConfig.Load();
                    bool intervalChanged = reloaded.UpdateIntervalMs != config.UpdateIntervalMs;
                    bool modeChanged = reloaded.Mode != config.Mode;
                    bool turnedOff = config.DisplayEnabled && !reloaded.DisplayEnabled;

                    config = reloaded;

                    if (modeChanged)
                    {
                        controller.ResetDynamicCounter();
                    }

                    if (intervalChanged)
                    {
                        timer.Dispose();
                        timer = new PeriodicTimer(TimeSpan.FromMilliseconds(config.UpdateIntervalMs));
                    }

                    Console.WriteLine($"[Config] Recarregado: Modo={config.Mode}, Unidade={config.Unit}, Visor={(config.DisplayEnabled ? "Ligado" : "Desligado")}, Intervalo={config.UpdateIntervalMs}ms, Alerta={(config.OverheatAlertEnabled ? $">={config.OverheatThresholdCelsius}°C" : "Off")}");

                    if (turnedOff)
                    {
                        hidClient.TurnOffDisplay();
                    }
                }

                var tick = controller.Tick(config);
                if (lastConnected != tick.IsConnected || (!tick.IsConnected && !string.Equals(lastError, hidClient.LastError, StringComparison.Ordinal)))
                {
                    lastConnected = tick.IsConnected;
                    lastError = hidClient.LastError;

                    if (tick.IsConnected)
                    {
                        Console.WriteLine($"[USB HID] Conectado: {hidClient.DeviceName} (CPU {tick.CpuTempCelsius:F1}°C | Uso {tick.CpuUsagePercent:F1}%)");
                    }
                    else
                    {
                        Console.WriteLine($"[USB HID] Desconectado: {hidClient.LastError ?? hidClient.DeviceName}");
                    }
                }

                if (!await timer.WaitForNextTickAsync(cts.Token))
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Encerramento limpo solicitado por SIGTERM/SIGINT
        }
        finally
        {
            timer.Dispose();
            Console.WriteLine("[AK500S] Encerrando e apagando visor...");
            hidClient.TurnOffDisplay();
        }

        return 0;
    }

    private static FileStream? TryAcquireInstanceLock()
    {
        string? runtimeDir = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
        string lockPath = !string.IsNullOrWhiteSpace(runtimeDir) && Directory.Exists(runtimeDir)
            ? Path.Combine(runtimeDir, "deepcool-ak500s-driver.lock")
            : Path.Combine("/tmp", $"deepcool-ak500s-driver-{geteuid()}.lock");

        try
        {
            return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static FileSystemWatcher? CreateConfigWatcher(Action onChanged)
    {
        try
        {
            string path = AppConfig.ConfigFilePath;
            string? dir = Path.GetDirectoryName(path);
            string file = Path.GetFileName(path);
            if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(file))
            {
                return null;
            }

            Directory.CreateDirectory(dir);
            var watcher = new FileSystemWatcher(dir, file)
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName | NotifyFilters.CreationTime,
                EnableRaisingEvents = true
            };

            watcher.Changed += (_, _) => onChanged();
            watcher.Created += (_, _) => onChanged();
            watcher.Renamed += (_, _) => onChanged();
            return watcher;
        }
        catch
        {
            return null;
        }
    }
}

using System.Management;
using System.Runtime.InteropServices;
using DeepCoolAk500sDriver.Core;
using LibreHardwareMonitor.Hardware;

namespace DeepCoolAk500sDriver.Windows;

/// <summary>
/// Leitor ultraleve de temperatura e uso da CPU no Windows.
/// - Uso da CPU (%): via chamada nativa Win32 GetSystemTimes (zero sobrecarga, instantâneo).
/// - Temperatura da CPU (°C): via LibreHardwareMonitor (apenas CPU habilitada) com fallback para WMI.
/// </summary>
public sealed class WindowsCpuSensorReader : ICpuSensorReader
{
    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;

        public readonly ulong ToUInt64() => ((ulong)dwHighDateTime << 32) | dwLowDateTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out FILETIME lpIdleTime, out FILETIME lpKernelTime, out FILETIME lpUserTime);

    private readonly Computer _computer;
    private IHardware? _cpuHardware;
    private ISensor? _preferredTempSensor;

    private ulong _prevIdleTime;
    private ulong _prevTotalTime;
    private float _lastCpuUsage = 5.0f;
    private float _lastCpuTemp = 40.0f;

    public string TempSensorName { get; private set; } = "Inicializando...";

    public WindowsCpuSensorReader()
    {
        // Inicializa contadores de tempo da CPU
        if (GetSystemTimes(out var idle, out var kernel, out var user))
        {
            _prevIdleTime = idle.ToUInt64();
            _prevTotalTime = kernel.ToUInt64() + user.ToUInt64();
        }

        // Habilita SOMENTE CPU no LibreHardwareMonitor para manter uso de RAM e CPU mínimo
        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = false,
            IsMemoryEnabled = false,
            IsMotherboardEnabled = false,
            IsControllerEnabled = false,
            IsNetworkEnabled = false,
            IsStorageEnabled = false
        };

        try
        {
            _computer.Open();
            _cpuHardware = _computer.Hardware.FirstOrDefault(h => h.HardwareType == HardwareType.Cpu);
        }
        catch
        {
            // Caso não tenha permissão de administrador, faremos fallback
        }
    }

    public (float CpuTempCelsius, float CpuUsagePercent) ReadMetrics()
    {
        float usage = ReadCpuUsagePercent();
        float temp = ReadCpuTemperatureCelsius();
        return (temp, usage);
    }

    private float ReadCpuUsagePercent()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user))
        {
            return _lastCpuUsage;
        }

        ulong idleTicks = idle.ToUInt64();
        ulong totalTicks = kernel.ToUInt64() + user.ToUInt64();

        ulong totalDiff = totalTicks - _prevTotalTime;
        ulong idleDiff = idleTicks - _prevIdleTime;

        _prevTotalTime = totalTicks;
        _prevIdleTime = idleTicks;

        if (totalDiff > 0)
        {
            double busyRatio = 1.0 - ((double)idleDiff / totalDiff);
            _lastCpuUsage = (float)Math.Clamp(busyRatio * 100.0, 0.0, 100.0);
        }

        return _lastCpuUsage;
    }

    private float ReadCpuTemperatureCelsius()
    {
        try
        {
            if (_cpuHardware != null)
            {
                _cpuHardware.Update();

                if (_preferredTempSensor?.Value is > 0 and < 150)
                {
                    _lastCpuTemp = _preferredTempSensor.Value.Value;
                    return _lastCpuTemp;
                }

                var tempSensors = _cpuHardware.Sensors
                    .Where(s => s.SensorType == SensorType.Temperature && s.Value is > 0 and < 150)
                    .ToList();

                if (tempSensors.Count > 0)
                {
                    // Prioriza: CPU Package -> Core (Tctl/Tdie) -> Core Max -> Core Average -> primeiro disponível
                    _preferredTempSensor =
                        tempSensors.FirstOrDefault(s => s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase)) ??
                        tempSensors.FirstOrDefault(s => s.Name.Contains("Tctl", StringComparison.OrdinalIgnoreCase) || s.Name.Contains("Tdie", StringComparison.OrdinalIgnoreCase)) ??
                        tempSensors.FirstOrDefault(s => s.Name.Contains("Core Max", StringComparison.OrdinalIgnoreCase)) ??
                        tempSensors.FirstOrDefault(s => s.Name.Contains("Average", StringComparison.OrdinalIgnoreCase)) ??
                        tempSensors[0];

                    TempSensorName = $"{_cpuHardware.Name} ({_preferredTempSensor.Name})";
                    _lastCpuTemp = _preferredTempSensor.Value!.Value;
                    return _lastCpuTemp;
                }
            }
        }
        catch
        {
            // Continua para fallback WMI se falhar
        }

        // Fallback via WMI ThermalZoneInformation caso não esteja rodando como Administrador
        try
        {
            using var searcher = new ManagementObjectSearcher(
                @"root\CIMV2",
                "SELECT Temperature FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation");
            foreach (ManagementObject obj in searcher.Get())
            {
                if (obj["Temperature"] != null)
                {
                    double kelvinTimes10OrKelvin = Convert.ToDouble(obj["Temperature"]);
                    double celsius = kelvinTimes10OrKelvin > 1000
                        ? (kelvinTimes10OrKelvin / 10.0) - 273.15
                        : kelvinTimes10OrKelvin - 273.15;

                    if (celsius is > 0 and < 150)
                    {
                        TempSensorName = "WMI ThermalZone (Execute como Admin p/ sensor exato da CPU)";
                        _lastCpuTemp = (float)celsius;
                        return _lastCpuTemp;
                    }
                }
            }
        }
        catch
        {
            // Ignora se WMI não suportar ThermalZone na placa-mãe
        }

        if (_preferredTempSensor == null)
        {
            TempSensorName = "Sem acesso ao sensor (Execute como Administrador)";
        }

        return _lastCpuTemp;
    }

    public void Dispose()
    {
        try
        {
            _computer.Close();
        }
        catch
        {
            // Ignora erros ao fechar
        }
    }
}

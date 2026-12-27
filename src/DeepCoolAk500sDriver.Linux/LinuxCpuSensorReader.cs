using System.Globalization;
using DeepCoolAk500sDriver.Core;

namespace DeepCoolAk500sDriver.Linux;

/// <summary>
/// Leitor nativo e sem root de temperatura e uso da CPU no Linux:
/// - Uso da CPU (%): delta de /proc/stat.
/// - Temperatura (°C): /sys/class/hwmon (k10temp/zenpower/coretemp), com fallback para /sys/class/thermal.
/// </summary>
public sealed class LinuxCpuSensorReader : ICpuSensorReader
{
    private const string ProcStatPath = "/proc/stat";
    private const string HwmonClassPath = "/sys/class/hwmon";
    private const string ThermalClassPath = "/sys/class/thermal";

    private static readonly string[] Tier1HwmonDrivers = ["k10temp", "zenpower", "zenpower3", "coretemp"];
    private static readonly string[] Tier2HwmonDrivers = ["cpu_thermal", "amd_energy", "acpitz"];
    private static readonly string[] PreferredLabels = ["Tctl", "Tdie", "Package id 0", "Package", "Tccd1", "Core 0"];

    private ulong _prevIdleTicks;
    private ulong _prevTotalTicks;
    private float _lastCpuUsage = 5.0f;
    private float _lastCpuTemp = 40.0f;

    private string? _cachedTempInputPath;

    public string TempSensorName { get; private set; } = "Inicializando...";

    public LinuxCpuSensorReader()
    {
        if (TryReadCpuStat(out ulong idle, out ulong total))
        {
            _prevIdleTicks = idle;
            _prevTotalTicks = total;
        }

        DiscoverTempSensor();
    }

    public (float CpuTempCelsius, float CpuUsagePercent) ReadMetrics()
    {
        float usage = ReadCpuUsagePercent();
        float temp = ReadCpuTemperatureCelsius();
        return (temp, usage);
    }

    private float ReadCpuUsagePercent()
    {
        if (!TryReadCpuStat(out ulong idleTicks, out ulong totalTicks))
        {
            return _lastCpuUsage;
        }

        ulong totalDiff = totalTicks >= _prevTotalTicks ? totalTicks - _prevTotalTicks : 0;
        ulong idleDiff = idleTicks >= _prevIdleTicks ? idleTicks - _prevIdleTicks : 0;

        _prevTotalTicks = totalTicks;
        _prevIdleTicks = idleTicks;

        if (totalDiff > 0)
        {
            double busyRatio = 1.0 - ((double)idleDiff / totalDiff);
            _lastCpuUsage = (float)Math.Clamp(busyRatio * 100.0, 0.0, 100.0);
        }

        return _lastCpuUsage;
    }

    private static bool TryReadCpuStat(out ulong idleAll, out ulong total)
    {
        idleAll = 0;
        total = 0;

        try
        {
            using var reader = new StreamReader(ProcStatPath);
            string? line = reader.ReadLine();
            if (string.IsNullOrEmpty(line) || !line.StartsWith("cpu ", StringComparison.Ordinal))
            {
                return false;
            }

            string[] parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            // cpu user nice system idle iowait irq softirq steal ...
            if (parts.Length < 5)
            {
                return false;
            }

            ulong user = ParseUInt64(parts, 1);
            ulong nice = ParseUInt64(parts, 2);
            ulong system = ParseUInt64(parts, 3);
            ulong idle = ParseUInt64(parts, 4);
            ulong iowait = ParseUInt64(parts, 5);
            ulong irq = ParseUInt64(parts, 6);
            ulong softirq = ParseUInt64(parts, 7);
            ulong steal = ParseUInt64(parts, 8);

            idleAll = idle + iowait;
            total = user + nice + system + idle + iowait + irq + softirq + steal;
            return total > 0;
        }
        catch
        {
            return false;
        }
    }

    private static ulong ParseUInt64(string[] parts, int index)
    {
        if (index >= parts.Length)
        {
            return 0;
        }

        return ulong.TryParse(parts[index], NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong value)
            ? value
            : 0;
    }

    private float ReadCpuTemperatureCelsius()
    {
        if (_cachedTempInputPath != null && TryReadMillidegrees(_cachedTempInputPath, out float cachedTemp))
        {
            _lastCpuTemp = cachedTemp;
            return _lastCpuTemp;
        }

        _cachedTempInputPath = null;
        if (DiscoverTempSensor() && _cachedTempInputPath != null && TryReadMillidegrees(_cachedTempInputPath, out float newTemp))
        {
            _lastCpuTemp = newTemp;
            return _lastCpuTemp;
        }

        return _lastCpuTemp;
    }

    private bool DiscoverTempSensor()
    {
        if (TryDiscoverHwmon(Tier1HwmonDrivers, out string? path, out string? name) ||
            TryDiscoverHwmon(Tier2HwmonDrivers, out path, out name) ||
            TryDiscoverThermalZone(out path, out name))
        {
            _cachedTempInputPath = path;
            TempSensorName = name ?? path!;
            return true;
        }

        TempSensorName = "Nenhum sensor térmico da CPU encontrado";
        return false;
    }

    private static bool TryDiscoverHwmon(string[] preferredDrivers, out string? sensorPath, out string? sensorName)
    {
        sensorPath = null;
        sensorName = null;

        if (!Directory.Exists(HwmonClassPath))
        {
            return false;
        }

        string[] hwmonDirs;
        try
        {
            hwmonDirs = Directory.GetDirectories(HwmonClassPath, "hwmon*");
            Array.Sort(hwmonDirs, StringComparer.Ordinal);
        }
        catch
        {
            return false;
        }

        foreach (string targetDriver in preferredDrivers)
        {
            foreach (string dir in hwmonDirs)
            {
                string driverName = ReadTrimmedFile(Path.Combine(dir, "name"));
                if (!string.Equals(driverName, targetDriver, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (TryPickBestTempInput(dir, driverName, out sensorPath, out sensorName))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool TryPickBestTempInput(string hwmonDir, string driverName, out string? sensorPath, out string? sensorName)
    {
        sensorPath = null;
        sensorName = null;

        string[] inputs;
        try
        {
            inputs = Directory.GetFiles(hwmonDir, "temp*_input");
            Array.Sort(inputs, StringComparer.Ordinal);
        }
        catch
        {
            return false;
        }

        var candidates = new List<(string InputPath, string Label)>();
        foreach (string inputPath in inputs)
        {
            if (!TryReadMillidegrees(inputPath, out _))
            {
                continue;
            }

            string labelPath = inputPath.Replace("_input", "_label", StringComparison.Ordinal);
            string label = File.Exists(labelPath) ? ReadTrimmedFile(labelPath) : string.Empty;
            candidates.Add((inputPath, label));
        }

        if (candidates.Count == 0)
        {
            return false;
        }

        foreach (string preferred in PreferredLabels)
        {
            foreach (var candidate in candidates)
            {
                if (string.Equals(candidate.Label, preferred, StringComparison.OrdinalIgnoreCase) ||
                    candidate.Label.Contains(preferred, StringComparison.OrdinalIgnoreCase))
                {
                    sensorPath = candidate.InputPath;
                    sensorName = $"{driverName} ({candidate.Label})";
                    return true;
                }
            }
        }

        var first = candidates[0];
        sensorPath = first.InputPath;
        sensorName = string.IsNullOrEmpty(first.Label)
            ? $"{driverName} ({Path.GetFileName(first.InputPath)})"
            : $"{driverName} ({first.Label})";
        return true;
    }

    private static bool TryDiscoverThermalZone(out string? sensorPath, out string? sensorName)
    {
        sensorPath = null;
        sensorName = null;

        if (!Directory.Exists(ThermalClassPath))
        {
            return false;
        }

        string[] zones;
        try
        {
            zones = Directory.GetDirectories(ThermalClassPath, "thermal_zone*");
            Array.Sort(zones, StringComparer.Ordinal);
        }
        catch
        {
            return false;
        }

        string? fallbackPath = null;
        string? fallbackName = null;

        foreach (string zone in zones)
        {
            string tempPath = Path.Combine(zone, "temp");
            if (!TryReadMillidegrees(tempPath, out _))
            {
                continue;
            }

            string type = ReadTrimmedFile(Path.Combine(zone, "type"));
            string displayName = string.IsNullOrEmpty(type)
                ? $"thermal ({Path.GetFileName(zone)})"
                : $"thermal ({type})";

            if (type.Contains("x86_pkg_temp", StringComparison.OrdinalIgnoreCase) ||
                type.Contains("cpu", StringComparison.OrdinalIgnoreCase) ||
                type.Contains("TCPU", StringComparison.OrdinalIgnoreCase))
            {
                sensorPath = tempPath;
                sensorName = displayName;
                return true;
            }

            if (fallbackPath == null)
            {
                fallbackPath = tempPath;
                fallbackName = displayName;
            }
        }

        if (fallbackPath != null)
        {
            sensorPath = fallbackPath;
            sensorName = fallbackName;
            return true;
        }

        return false;
    }

    private static bool TryReadMillidegrees(string path, out float celsius)
    {
        celsius = 0;

        try
        {
            string text = ReadTrimmedFile(path);
            if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int raw))
            {
                return false;
            }

            if (raw is <= 0 or >= 150000)
            {
                return false;
            }

            celsius = raw / 1000.0f;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string ReadTrimmedFile(string path)
    {
        try
        {
            return File.ReadAllText(path).Trim();
        }
        catch
        {
            return string.Empty;
        }
    }

    public void Dispose()
    {
        // Sem recursos não gerenciados para liberar
    }
}

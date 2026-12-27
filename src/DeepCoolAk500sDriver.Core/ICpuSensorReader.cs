namespace DeepCoolAk500sDriver.Core;

public interface ICpuSensorReader : IDisposable
{
    string TempSensorName { get; }

    (float CpuTempCelsius, float CpuUsagePercent) ReadMetrics();
}

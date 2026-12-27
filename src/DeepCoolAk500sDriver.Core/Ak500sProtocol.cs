namespace DeepCoolAk500sDriver.Core;

/// <summary>
/// Implementa o protocolo USB HID do DeepCool AK500S Digital (VID: 0x3633, PID: 0x0004)
/// extraído via engenharia reversa (REA) de AkUsbService / Ak500sUsbService (out/main/index.jsc).
/// </summary>
public static class Ak500sProtocol
{
    public const int VendorId = 0x3633;  // 13875 (DeepCool)
    public const int ProductId = 0x0004; // 4 (AK500S-DIGITAL)
    public const int OutputReportLength = 64; // Report ID (1 byte) + 63 bytes de payload

    public const byte ReportId = 0x10;           // 16
    public const byte ModeTempCelsius = 0x13;    // 19 ('C')
    public const byte ModeTempFahrenheit = 0x23; // 35 ('F')
    public const byte ModeCpuUsage = 0x4C;       // 76 ('%')

    /// <summary>
    /// Pacote de 20 bytes enviado por AkUsbService.prototype.displayClose para apagar o visor LED.
    /// Hex: 10 68 01 04 0d 01 00 05 00 00 00 00 00 00 00 00 00 00 80 16
    /// </summary>
    private static readonly byte[] DisplayOffPacket =
    [
        16, 104, 1, 4, 13, 1, 0, 5, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 128, 22
    ];

    public static byte[] BuildDisplayOffPacket() => (byte[])DisplayOffPacket.Clone();

    /// <summary>
    /// Constrói o pacote de 7 bytes de atualização do display do AK500S Digital:
    /// [0] = 0x10 (Report ID 16)
    /// [1] = 0x13 (°C), 0x23 (°F) ou 0x4C (% Uso)
    /// [2] = Barra superior de uso da CPU (1 a 10 segmentos)
    /// [3] = Centena do valor numérico (0..9)
    /// [4] = Dezena do valor numérico (0..9)
    /// [5] = Unidade do valor numérico (0..9)
    /// [6] = Flag de alerta piscante de alta temperatura (0 ou 1)
    /// </summary>
    public static byte[] BuildSensorPacket(
        float cpuTempCelsius,
        float cpuUsagePercent,
        bool showUsageDigits,
        TemperatureUnit unit,
        bool overheatAlertEnabled,
        int overheatThresholdCelsius)
    {
        // Cálculo idêntico ao driver oficial:
        // Math.floor(cpuUsage / 10) < 1 ? 1 : Math.round(cpuUsage / 10)
        double clampedUsage = Math.Clamp(cpuUsagePercent, 0f, 100f);
        int usageBars = Math.Floor(clampedUsage / 10.0) < 1.0
            ? 1
            : (int)Math.Round(clampedUsage / 10.0, MidpointRounding.AwayFromZero);
        usageBars = Math.Clamp(usageBars, 1, 10);

        byte modeByte;
        int displayValue;

        if (showUsageDigits)
        {
            modeByte = ModeCpuUsage;
            displayValue = (int)Math.Round(clampedUsage, MidpointRounding.AwayFromZero);
        }
        else if (unit == TemperatureUnit.Fahrenheit)
        {
            modeByte = ModeTempFahrenheit;
            displayValue = (int)Math.Round(32.0 + cpuTempCelsius * 1.8, MidpointRounding.AwayFromZero);
        }
        else
        {
            modeByte = ModeTempCelsius;
            displayValue = (int)Math.Round(cpuTempCelsius, MidpointRounding.AwayFromZero);
        }

        displayValue = Math.Clamp(displayValue, 0, 999);
        byte hundreds = (byte)((displayValue / 100) % 10);
        byte tens = (byte)((displayValue / 10) % 10);
        byte ones = (byte)(displayValue % 10);

        // Nota: Corrige também o bug do driver oficial em Fahrenheit comparando sempre contra o limite em °C
        int roundedTempC = (int)Math.Round(cpuTempCelsius, MidpointRounding.AwayFromZero);
        byte alarmFlag = (overheatAlertEnabled && roundedTempC >= overheatThresholdCelsius)
            ? (byte)1
            : (byte)0;

        return
        [
            ReportId,
            modeByte,
            (byte)usageBars,
            hundreds,
            tens,
            ones,
            alarmFlag
        ];
    }
}

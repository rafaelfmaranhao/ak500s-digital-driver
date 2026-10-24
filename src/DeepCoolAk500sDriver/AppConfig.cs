using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeepCoolAk500sDriver;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum DisplayMode
{
    Temperature,
    Usage,
    Dynamic
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TemperatureUnit
{
    Celsius,
    Fahrenheit
}

public sealed class AppConfig
{
    public DisplayMode Mode { get; set; } = DisplayMode.Temperature;
    public TemperatureUnit Unit { get; set; } = TemperatureUnit.Celsius;
    public bool DisplayEnabled { get; set; } = true;
    public bool OverheatAlertEnabled { get; set; } = true;
    public int OverheatThresholdCelsius { get; set; } = 90;
    public int UpdateIntervalMs { get; set; } = 1000;
    public int DynamicSwitchTicks { get; set; } = 5;

    [JsonIgnore]
    public static string ConfigFilePath => Path.Combine(AppContext.BaseDirectory, "config.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static AppConfig Load()
    {
        try
        {
            if (File.Exists(ConfigFilePath))
            {
                string json = File.ReadAllText(ConfigFilePath);
                var cfg = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
                if (cfg != null)
                {
                    cfg.Validate();
                    return cfg;
                }
            }
        }
        catch
        {
            // Em caso de JSON inválido, usa configuração padrão
        }

        var defaultConfig = new AppConfig();
        defaultConfig.Save();
        return defaultConfig;
    }

    public void Save()
    {
        try
        {
            Validate();
            string json = JsonSerializer.Serialize(this, JsonOptions);
            File.WriteAllText(ConfigFilePath, json);
        }
        catch
        {
            // Ignora falhas de permissão de escrita
        }
    }

    public void Validate()
    {
        UpdateIntervalMs = Math.Clamp(UpdateIntervalMs, 250, 10000);
        OverheatThresholdCelsius = Math.Clamp(OverheatThresholdCelsius, 50, 115);
        DynamicSwitchTicks = Math.Clamp(DynamicSwitchTicks, 1, 60);
    }
}

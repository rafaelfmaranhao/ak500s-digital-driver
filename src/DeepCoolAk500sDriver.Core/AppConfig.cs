using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeepCoolAk500sDriver.Core;

[JsonConverter(typeof(JsonStringEnumConverter<DisplayMode>))]
public enum DisplayMode
{
    Temperature,
    Usage,
    Dynamic
}

[JsonConverter(typeof(JsonStringEnumConverter<TemperatureUnit>))]
public enum TemperatureUnit
{
    Celsius,
    Fahrenheit
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(AppConfig))]
internal sealed partial class AppConfigJsonContext : JsonSerializerContext;

public sealed class AppConfig
{
    private static string? _customConfigPath;

    public DisplayMode Mode { get; set; } = DisplayMode.Temperature;
    public TemperatureUnit Unit { get; set; } = TemperatureUnit.Celsius;
    public bool DisplayEnabled { get; set; } = true;
    public bool OverheatAlertEnabled { get; set; } = true;
    public int OverheatThresholdCelsius { get; set; } = 90;
    public int UpdateIntervalMs { get; set; } = 1000;
    public int DynamicSwitchTicks { get; set; } = 5;

    [JsonIgnore]
    public static string ConfigFilePath => ResolveConfigFilePath();

    public static void ConfigurePath(string? customPath)
    {
        _customConfigPath = string.IsNullOrWhiteSpace(customPath)
            ? null
            : Path.GetFullPath(customPath);
    }

    private static string ResolveConfigFilePath()
    {
        if (!string.IsNullOrWhiteSpace(_customConfigPath))
        {
            return _customConfigPath;
        }

        string? envPath = Environment.GetEnvironmentVariable("AK500S_CONFIG_PATH");
        if (!string.IsNullOrWhiteSpace(envPath))
        {
            return Path.GetFullPath(envPath);
        }

        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(AppContext.BaseDirectory, "config.json");
        }

        string? xdgConfigHome = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (!string.IsNullOrWhiteSpace(xdgConfigHome))
        {
            return Path.Combine(xdgConfigHome, "deepcool-ak500s", "config.json");
        }

        string? home = Environment.GetEnvironmentVariable("HOME");
        if (!string.IsNullOrWhiteSpace(home))
        {
            return Path.Combine(home, ".config", "deepcool-ak500s", "config.json");
        }

        return "/etc/deepcool-ak500s/config.json";
    }

    public static AppConfig Load()
    {
        try
        {
            if (File.Exists(ConfigFilePath))
            {
                string json = File.ReadAllText(ConfigFilePath);
                var cfg = JsonSerializer.Deserialize(json, AppConfigJsonContext.Default.AppConfig);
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
            string path = ConfigFilePath;
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string json = JsonSerializer.Serialize(this, AppConfigJsonContext.Default.AppConfig);
            File.WriteAllText(path, json);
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

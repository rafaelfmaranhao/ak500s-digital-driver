using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace DeepCoolAk500sDriver;

/// <summary>
/// Contexto de aplicação sem janela (System Tray) que consome o mínimo de RAM/CPU,
/// sincronizado automaticamente com o arquivo config.json.
/// </summary>
public sealed class TrayApplicationContext : ApplicationContext
{
    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool DestroyIcon(IntPtr handle);

    private const string StartupRegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string StartupAppName = "DeepCoolAk500sDriver";

    private AppConfig _config;
    private readonly Ak500sHidClient _hidClient;
    private readonly CpuSensorReader _sensorReader;
    private readonly System.Windows.Forms.Timer _updateTimer;
    private readonly NotifyIcon _notifyIcon;
    private FileSystemWatcher? _configWatcher;

    private ToolStripMenuItem _statusItem = null!;
    private ToolStripMenuItem _sensorInfoItem = null!;
    private ToolStripMenuItem _modeTempCItem = null!;
    private ToolStripMenuItem _modeTempFItem = null!;
    private ToolStripMenuItem _modeUsageItem = null!;
    private ToolStripMenuItem _modeDynamicItem = null!;
    private ToolStripMenuItem _displayOffItem = null!;
    private ToolStripMenuItem _alertEnableItem = null!;
    private ToolStripMenuItem _startupItem = null!;

    private int _dynamicCounter;
    private int _lastDrawnIconValue = -999;
    private bool _lastDrawnConnected;
    private Icon? _currentDynamicIcon;

    public TrayApplicationContext()
    {
        _config = AppConfig.Load();
        _hidClient = new Ak500sHidClient();
        _sensorReader = new CpuSensorReader();

        _notifyIcon = new NotifyIcon
        {
            Visible = true,
            Text = "DeepCool AK500S Digital Driver",
            ContextMenuStrip = BuildContextMenu()
        };

        UpdateTrayIcon(0, false);
        SetupConfigFileWatcher();
        SyncMenuCheckStates();

        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.SessionEnding += OnSessionEnding;

        _updateTimer = new System.Windows.Forms.Timer
        {
            Interval = _config.UpdateIntervalMs
        };
        _updateTimer.Tick += (_, _) => TickUpdate();
        _updateTimer.Start();

        // Faz a primeira atualização imediata
        TickUpdate();
    }

    private ContextMenuStrip BuildContextMenu()
    {
        var menu = new ContextMenuStrip();

        _statusItem = new ToolStripMenuItem("AK500S: Iniciando...") { Enabled = false };
        _sensorInfoItem = new ToolStripMenuItem("Sensor: Detectando...") { Enabled = false };

        _modeTempCItem = new ToolStripMenuItem("Temperatura da CPU (°C) + Barra de Uso", null, (_, _) =>
        {
            _config.DisplayEnabled = true;
            _config.Mode = DisplayMode.Temperature;
            _config.Unit = TemperatureUnit.Celsius;
            SaveAndRefresh();
        });

        _modeTempFItem = new ToolStripMenuItem("Temperatura da CPU (°F) + Barra de Uso", null, (_, _) =>
        {
            _config.DisplayEnabled = true;
            _config.Mode = DisplayMode.Temperature;
            _config.Unit = TemperatureUnit.Fahrenheit;
            SaveAndRefresh();
        });

        _modeUsageItem = new ToolStripMenuItem("Apenas Uso da CPU (%)", null, (_, _) =>
        {
            _config.DisplayEnabled = true;
            _config.Mode = DisplayMode.Usage;
            SaveAndRefresh();
        });

        _modeDynamicItem = new ToolStripMenuItem("Modo Dinâmico (Alternar Temp e Uso a cada 5s)", null, (_, _) =>
        {
            _config.DisplayEnabled = true;
            _config.Mode = DisplayMode.Dynamic;
            _dynamicCounter = 0;
            SaveAndRefresh();
        });

        _displayOffItem = new ToolStripMenuItem("Desligar Visor LED", null, (_, _) =>
        {
            _config.DisplayEnabled = !_config.DisplayEnabled;
            if (!_config.DisplayEnabled)
            {
                _hidClient.TurnOffDisplay();
            }
            SaveAndRefresh();
        });

        var alertMenu = new ToolStripMenuItem("Alerta de Alta Temperatura (Piscar)");
        _alertEnableItem = new ToolStripMenuItem($"Ativado (> {_config.OverheatThresholdCelsius} °C)", null, (_, _) =>
        {
            _config.OverheatAlertEnabled = !_config.OverheatAlertEnabled;
            SaveAndRefresh();
        });
        alertMenu.DropDownItems.Add(_alertEnableItem);
        alertMenu.DropDownItems.Add(new ToolStripSeparator());

        foreach (int threshold in new[] { 80, 85, 90, 95 })
        {
            int t = threshold;
            alertMenu.DropDownItems.Add(new ToolStripMenuItem($"Limite: {t} °C", null, (_, _) =>
            {
                _config.OverheatAlertEnabled = true;
                _config.OverheatThresholdCelsius = t;
                SaveAndRefresh();
            }));
        }

        _startupItem = new ToolStripMenuItem("Iniciar junto com o Windows", null, (_, _) =>
        {
            ToggleWindowsStartup();
            SyncMenuCheckStates();
        });

        var openConfigItem = new ToolStripMenuItem("Editar config.json...", null, (_, _) =>
        {
            try
            {
                if (!File.Exists(AppConfig.ConfigFilePath))
                {
                    _config.Save();
                }
                Process.Start(new ProcessStartInfo("notepad.exe", $"\"{AppConfig.ConfigFilePath}\"")
                {
                    UseShellExecute = true
                });
            }
            catch
            {
                // Ignora erro ao abrir bloco de notas
            }
        });

        var exitItem = new ToolStripMenuItem("Sair (Apagar Visor)", null, (_, _) => ExitThread());

        menu.Items.Add(_statusItem);
        menu.Items.Add(_sensorInfoItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_modeTempCItem);
        menu.Items.Add(_modeTempFItem);
        menu.Items.Add(_modeUsageItem);
        menu.Items.Add(_modeDynamicItem);
        menu.Items.Add(_displayOffItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(alertMenu);
        menu.Items.Add(_startupItem);
        menu.Items.Add(openConfigItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exitItem);

        return menu;
    }

    private void SaveAndRefresh()
    {
        _config.Save();
        _updateTimer.Interval = _config.UpdateIntervalMs;
        SyncMenuCheckStates();
        TickUpdate();
    }

    private void SyncMenuCheckStates()
    {
        bool on = _config.DisplayEnabled;
        _modeTempCItem.Checked = on && _config.Mode == DisplayMode.Temperature && _config.Unit == TemperatureUnit.Celsius;
        _modeTempFItem.Checked = on && _config.Mode == DisplayMode.Temperature && _config.Unit == TemperatureUnit.Fahrenheit;
        _modeUsageItem.Checked = on && _config.Mode == DisplayMode.Usage;
        _modeDynamicItem.Checked = on && _config.Mode == DisplayMode.Dynamic;
        _displayOffItem.Checked = !on;

        _alertEnableItem.Checked = _config.OverheatAlertEnabled;
        _alertEnableItem.Text = $"Ativado (> {_config.OverheatThresholdCelsius} °C)";
        _startupItem.Checked = IsWindowsStartupEnabled();
    }

    private void SetupConfigFileWatcher()
    {
        try
        {
            string? dir = Path.GetDirectoryName(AppConfig.ConfigFilePath);
            string file = Path.GetFileName(AppConfig.ConfigFilePath);
            if (!string.IsNullOrEmpty(dir))
            {
                _configWatcher = new FileSystemWatcher(dir, file)
                {
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size,
                    EnableRaisingEvents = true
                };
                _configWatcher.Changed += (_, _) =>
                {
                    try
                    {
                        Thread.Sleep(100);
                        var reloaded = AppConfig.Load();
                        _notifyIcon.ContextMenuStrip?.BeginInvoke(() =>
                        {
                            _config = reloaded;
                            _updateTimer.Interval = _config.UpdateIntervalMs;
                            SyncMenuCheckStates();
                            if (!_config.DisplayEnabled)
                            {
                                _hidClient.TurnOffDisplay();
                            }
                        });
                    }
                    catch
                    {
                        // Ignora conflito temporário de leitura
                    }
                };
            }
        }
        catch
        {
            // Ignora falha no FileSystemWatcher
        }
    }

    private void TickUpdate()
    {
        var (cpuTempC, cpuUsage) = _sensorReader.ReadMetrics();

        bool connected;
        if (!_config.DisplayEnabled)
        {
            connected = _hidClient.EnsureConnected();
        }
        else
        {
            bool showUsageDigits = false;
            if (_config.Mode == DisplayMode.Usage)
            {
                showUsageDigits = true;
            }
            else if (_config.Mode == DisplayMode.Dynamic)
            {
                // Segue a lógica de Ak500sUsbService: alterna entre Temperatura e Uso a cada DynamicSwitchTicks
                showUsageDigits = _dynamicCounter >= _config.DynamicSwitchTicks;
                _dynamicCounter++;
                if (_dynamicCounter >= _config.DynamicSwitchTicks * 2)
                {
                    _dynamicCounter = 0;
                }
            }

            byte[] packet = Ak500sProtocol.BuildSensorPacket(
                cpuTempC,
                cpuUsage,
                showUsageDigits,
                _config.Unit,
                _config.OverheatAlertEnabled,
                _config.OverheatThresholdCelsius);

            connected = _hidClient.WritePacket(packet);
        }

        int roundedTemp = (int)Math.Round(cpuTempC);
        int roundedUsage = (int)Math.Round(cpuUsage);

        string statusConn = connected ? "Conectado" : "Desconectado";
        string statusText = $"CPU: {roundedTemp} °C  |  Uso: {roundedUsage}%  |  AK500S: {statusConn}";
        _statusItem.Text = statusText;
        _sensorInfoItem.Text = $"Sensor: {_sensorReader.TempSensorName}";

        // Texto do tooltip do NotifyIcon (máximo 63 caracteres no Windows)
        string tooltip = $"AK500S ({statusConn})\nCPU: {roundedTemp}°C | Uso: {roundedUsage}%";
        _notifyIcon.Text = tooltip.Length > 63 ? tooltip[..63] : tooltip;

        UpdateTrayIcon(roundedTemp, connected);
    }

    private void UpdateTrayIcon(int tempC, bool connected)
    {
        if (tempC == _lastDrawnIconValue && connected == _lastDrawnConnected && _currentDynamicIcon != null)
        {
            return;
        }

        _lastDrawnIconValue = tempC;
        _lastDrawnConnected = connected;

        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            Color bgColor = !connected
                ? Color.FromArgb(90, 90, 90)
                : (tempC >= _config.OverheatThresholdCelsius ? Color.FromArgb(200, 30, 30) : Color.FromArgb(0, 128, 115));

            using var brush = new SolidBrush(bgColor);
            g.FillRectangle(brush, 0, 0, 32, 32);

            // Barra de destaque superior estilo AK500S Digital
            using var accentBrush = new SolidBrush(connected ? Color.FromArgb(40, 230, 200) : Color.LightGray);
            g.FillRectangle(accentBrush, 2, 2, 28, 4);

            string text = tempC > 0 ? tempC.ToString() : "--";
            using var font = new Font("Segoe UI", text.Length >= 3 ? 11f : 13f, FontStyle.Bold, GraphicsUnit.Pixel);
            using var textBrush = new SolidBrush(Color.White);
            var size = g.MeasureString(text, font);
            float x = (32 - size.Width) / 2f;
            float y = 7 + ((23 - size.Height) / 2f);
            g.DrawString(text, font, textBrush, x, y);
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            var newIcon = (Icon)Icon.FromHandle(hIcon).Clone();
            _notifyIcon.Icon = newIcon;
            _currentDynamicIcon?.Dispose();
            _currentDynamicIcon = newIcon;
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static bool IsWindowsStartupEnabled()
    {
        try
        {
            using var proc = Process.Start(new ProcessStartInfo("schtasks.exe", $"/Query /TN \"{StartupAppName}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });
            proc?.WaitForExit(2000);
            return proc?.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static void ToggleWindowsStartup()
    {
        try
        {
            if (IsWindowsStartupEnabled())
            {
                using var delProc = Process.Start(new ProcessStartInfo("schtasks.exe", $"/Delete /TN \"{StartupAppName}\" /F")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false
                });
                delProc?.WaitForExit(3000);
            }
            else
            {
                string exePath = Environment.ProcessPath ?? Application.ExecutablePath;
                // Cria tarefa agendada ao fazer logon com privilégios mais altos (/RL HIGHEST) para não pedir UAC no boot
                string args = $"/Create /TN \"{StartupAppName}\" /TR \"\\\"{exePath}\\\"\" /SC ONLOGON /RL HIGHEST /F";
                using var createProc = Process.Start(new ProcessStartInfo("schtasks.exe", args)
                {
                    CreateNoWindow = true,
                    UseShellExecute = false
                });
                createProc?.WaitForExit(3000);
            }
        }
        catch
        {
            // Ignora falha de permissão
        }
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend)
        {
            _updateTimer.Stop();
            _hidClient.TurnOffDisplay();
            _hidClient.Disconnect();
        }
        else if (e.Mode == PowerModes.Resume)
        {
            _hidClient.Disconnect();
            _updateTimer.Start();
            TickUpdate();
        }
    }

    private void OnSessionEnding(object sender, SessionEndingEventArgs e)
    {
        _hidClient.TurnOffDisplay();
    }

    protected override void ExitThreadCore()
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.SessionEnding -= OnSessionEnding;

        _updateTimer.Stop();
        _updateTimer.Dispose();
        _configWatcher?.Dispose();

        // Apaga o display do AK500S Digital ao fechar o driver
        _hidClient.TurnOffDisplay();
        _hidClient.Dispose();
        _sensorReader.Dispose();

        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _currentDynamicIcon?.Dispose();

        base.ExitThreadCore();
    }
}

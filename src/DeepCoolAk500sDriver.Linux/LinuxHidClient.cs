using System.Globalization;
using DeepCoolAk500sDriver.Core;

namespace DeepCoolAk500sDriver.Linux;

/// <summary>
/// Comunica diretamente com /dev/hidraw* no Linux (zero dependências nativas / AOT-safe),
/// localizando o DeepCool AK500S Digital via /sys/class/hidraw/hidraw*/device/uevent.
/// </summary>
public sealed class LinuxHidClient : IAk500sHidClient
{
    private const string HidrawClassPath = "/sys/class/hidraw";

    private FileStream? _stream;
    private string? _devicePath;
    private string? _deviceName;
    private readonly byte[] _reportBuffer = new byte[Ak500sProtocol.OutputReportLength];

    public bool IsConnected => _stream != null;
    public string DeviceName => _deviceName ?? "Desconectado";
    public string? LastError { get; private set; }

    public bool EnsureConnected()
    {
        if (_stream != null)
        {
            return true;
        }

        if (!TryFindDevice(out string? devPath, out string? hidName))
        {
            LastError = "Dispositivo USB HID 3633:0004 não encontrado em /sys/class/hidraw.";
            _deviceName = "Não encontrado";
            return false;
        }

        _deviceName = string.IsNullOrWhiteSpace(hidName)
            ? $"AK500S-DIGITAL ({devPath})"
            : $"{hidName} ({devPath})";

        try
        {
            // bufferSize: 0 garante uma única syscall write(2) direta no character device hidraw.
            // Não usar RandomAccess.Write, pois pwrite falha com ESPIPE em /dev/hidraw*.
            _stream = new FileStream(
                devPath!,
                FileMode.Open,
                FileAccess.Write,
                FileShare.ReadWrite,
                bufferSize: 0);
            _devicePath = devPath;
            LastError = null;
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            LastError = $"Permissão negada em {devPath}. Instale a regra udev (linux/70-deepcool-ak500s.rules) e recarregue o udev.";
            Disconnect();
            return false;
        }
        catch (Exception ex)
        {
            LastError = $"Falha ao abrir {devPath}: {ex.Message}";
            Disconnect();
            return false;
        }
    }

    public bool WritePacket(ReadOnlySpan<byte> payload)
    {
        if (!EnsureConnected() || _stream == null)
        {
            return false;
        }

        try
        {
            byte[] buffer = payload.Length <= _reportBuffer.Length
                ? _reportBuffer
                : new byte[payload.Length];

            Array.Clear(buffer, 0, buffer.Length);
            payload.CopyTo(buffer);

            _stream.Write(buffer, 0, buffer.Length);
            LastError = null;
            return true;
        }
        catch (Exception ex)
        {
            LastError = $"Falha ao escrever em {_devicePath}: {ex.Message}";
            Disconnect();
            return false;
        }
    }

    public bool TurnOffDisplay()
    {
        return WritePacket(Ak500sProtocol.BuildDisplayOffPacket());
    }

    public void Disconnect()
    {
        try
        {
            _stream?.Dispose();
        }
        catch
        {
            // Ignora erros ao fechar stream
        }
        finally
        {
            _stream = null;
            _devicePath = null;
        }
    }

    public void Dispose()
    {
        Disconnect();
    }

    private static bool TryFindDevice(out string? devPath, out string? hidName)
    {
        devPath = null;
        hidName = null;

        if (!Directory.Exists(HidrawClassPath))
        {
            return false;
        }

        string[] entries;
        try
        {
            entries = Directory.GetDirectories(HidrawClassPath, "hidraw*");
            Array.Sort(entries, StringComparer.Ordinal);
        }
        catch
        {
            return false;
        }

        foreach (string entry in entries)
        {
            string ueventPath = Path.Combine(entry, "device", "uevent");
            if (!File.Exists(ueventPath))
            {
                continue;
            }

            try
            {
                bool matchedId = false;
                string? parsedName = null;

                foreach (string line in File.ReadLines(ueventPath))
                {
                    if (line.StartsWith("HID_ID=", StringComparison.Ordinal))
                    {
                        matchedId = MatchesVendorAndProduct(line.AsSpan(7));
                    }
                    else if (line.StartsWith("HID_NAME=", StringComparison.Ordinal))
                    {
                        parsedName = line.Substring(9).Trim();
                    }
                }

                if (matchedId)
                {
                    string nodeName = Path.GetFileName(entry);
                    devPath = Path.Combine("/dev", nodeName);
                    hidName = parsedName;
                    return true;
                }
            }
            catch
            {
                // Ignora nós inacessíveis e continua procurando
            }
        }

        return false;
    }

    private static bool MatchesVendorAndProduct(ReadOnlySpan<char> hidIdValue)
    {
        // Formato esperado: BBBB:VVVVVVVV:PPPPPPPP (hexadecimal)
        int firstColon = hidIdValue.IndexOf(':');
        if (firstColon < 0)
        {
            return false;
        }

        ReadOnlySpan<char> rest = hidIdValue[(firstColon + 1)..];
        int secondColon = rest.IndexOf(':');
        if (secondColon < 0)
        {
            return false;
        }

        ReadOnlySpan<char> vidSpan = rest[..secondColon];
        ReadOnlySpan<char> pidSpan = rest[(secondColon + 1)..].Trim();

        return int.TryParse(vidSpan, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int vid)
               && int.TryParse(pidSpan, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int pid)
               && vid == Ak500sProtocol.VendorId
               && pid == Ak500sProtocol.ProductId;
    }
}

using DeepCoolAk500sDriver.Core;
using HidSharp;

namespace DeepCoolAk500sDriver.Windows;

/// <summary>
/// Gerencia a conexão USB HID direta com o DeepCool AK500S Digital (VID 0x3633, PID 0x0004)
/// via HidSharp no Windows, com reconexão automática.
/// </summary>
public sealed class WindowsHidClient : IAk500sHidClient
{
    private HidDevice? _device;
    private HidStream? _stream;
    private int _maxOutputReportLen = Ak500sProtocol.OutputReportLength;

    public bool IsConnected => _stream != null;
    public string DeviceName => _device != null ? "AK500S-DIGITAL (0x3633:0x0004)" : "Desconectado";
    public string? LastError { get; private set; }

    public bool EnsureConnected()
    {
        if (_stream != null)
        {
            return true;
        }

        try
        {
            var devices = DeviceList.Local.GetHidDevices(Ak500sProtocol.VendorId, Ak500sProtocol.ProductId);
            foreach (var dev in devices)
            {
                int outLen = dev.GetMaxOutputReportLength();
                if (outLen <= 0)
                {
                    continue;
                }

                if (dev.TryOpen(out HidStream? stream) && stream != null)
                {
                    _device = dev;
                    _stream = stream;
                    _maxOutputReportLen = outLen;
                    LastError = null;
                    return true;
                }
            }

            LastError = "Dispositivo USB HID 3633:0004 não encontrado ou sem acesso.";
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            Disconnect();
        }

        return false;
    }

    public bool WritePacket(ReadOnlySpan<byte> payload)
    {
        if (!EnsureConnected() || _stream == null)
        {
            return false;
        }

        try
        {
            // No Windows (hid.dll / hidapi), o buffer enviado a WriteFile deve ter o tamanho
            // de OutputReportByteLength do descritor HID, preenchido com zeros à direita.
            int bufferLength = Math.Max(_maxOutputReportLen, payload.Length);
            byte[] reportBuffer = new byte[bufferLength];
            payload.CopyTo(reportBuffer);

            _stream.Write(reportBuffer, 0, reportBuffer.Length);
            LastError = null;
            return true;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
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
            _device = null;
        }
    }

    public void Dispose()
    {
        Disconnect();
    }
}

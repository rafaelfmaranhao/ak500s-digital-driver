namespace DeepCoolAk500sDriver.Core;

public interface IAk500sHidClient : IDisposable
{
    bool IsConnected { get; }
    string DeviceName { get; }
    string? LastError { get; }

    bool EnsureConnected();
    bool WritePacket(ReadOnlySpan<byte> payload);
    bool TurnOffDisplay();
    void Disconnect();
}

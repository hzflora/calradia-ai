using System.Runtime.InteropServices;

namespace CalradiaAI.Speech;

public sealed record MicrophoneDeviceInfo(int Index, string Name, int Channels);

public sealed record SelectedMicrophoneStatus(
    bool IsValid,
    int DeviceIndex,
    string DeviceName,
    string DisplayLabelTr);

/// <summary>
/// Minimal Windows WinMM capture-device inspector compatible with NAudio 2.2.1.
/// Preserves the user's configured MicDeviceNumber without silently switching devices.
/// </summary>
public static class MicrophoneCatalog
{
    public static IReadOnlyList<MicrophoneDeviceInfo> EnumerateCaptureDevices()
    {
        if (!OperatingSystem.IsWindows())
        {
            return Array.Empty<MicrophoneDeviceInfo>();
        }

        var count = (int)waveInGetNumDevs();
        if (count <= 0)
        {
            return Array.Empty<MicrophoneDeviceInfo>();
        }

        var devices = new List<MicrophoneDeviceInfo>(count);
        var capsSize = (uint)Marshal.SizeOf<WAVEINCAPSW>();

        for (var i = 0; i < count; i++)
        {
            if (waveInGetDevCapsW((IntPtr)i, out var caps, capsSize) == 0)
            {
                var name = string.IsNullOrWhiteSpace(caps.szPname) ? $"Mikrofon #{i}" : caps.szPname.Trim();
                devices.Add(new MicrophoneDeviceInfo(i, name, caps.wChannels));
            }
        }

        return Array.AsReadOnly(devices.ToArray());
    }

    public static SelectedMicrophoneStatus DescribeSelectedDevice(
        int configuredIndex,
        IReadOnlyList<MicrophoneDeviceInfo>? devicesOverride = null)
    {
        var devices = devicesOverride ?? EnumerateCaptureDevices();
        if (configuredIndex < 0)
        {
            return new SelectedMicrophoneStatus(
                IsValid: false,
                DeviceIndex: configuredIndex,
                DeviceName: "Geçersiz aygıt",
                DisplayLabelTr: $"Mikrofon: Geçersiz aygıt dizini ({configuredIndex}).");
        }

        var match = devices.FirstOrDefault(d => d.Index == configuredIndex);
        if (match is null)
        {
            return new SelectedMicrophoneStatus(
                IsValid: false,
                DeviceIndex: configuredIndex,
                DeviceName: "Bulunamadı",
                DisplayLabelTr: devices.Count == 0
                    ? $"Mikrofon: Ses giriş aygıtı bulunamadı (seçili dizin: {configuredIndex})."
                    : $"Mikrofon: Dizin {configuredIndex} bulunamadı (mevcut aygıt sayısı: {devices.Count}).");
        }

        return new SelectedMicrophoneStatus(
            IsValid: true,
            DeviceIndex: match.Index,
            DeviceName: match.Name,
            DisplayLabelTr: $"Mikrofon: {match.Name} ({match.Index})");
    }

    [DllImport("winmm.dll", SetLastError = false)]
    private static extern uint waveInGetNumDevs();

    [DllImport("winmm.dll", CharSet = CharSet.Unicode, SetLastError = false)]
    private static extern uint waveInGetDevCapsW(IntPtr uDeviceID, out WAVEINCAPSW pwinc, uint cbwinc);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WAVEINCAPSW
    {
        public ushort wMid;
        public ushort wPid;
        public uint vDriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string szPname;
        public uint dwFormats;
        public ushort wChannels;
        public ushort wReserved1;
    }
}

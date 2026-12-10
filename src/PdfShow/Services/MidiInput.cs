using System.Runtime.InteropServices;

namespace PdfShow.Services;

/// <summary>MIDI input through winmm (no extra DLLs). Note-on messages are mapped to commands.</summary>
public sealed class MidiInput : IDisposable
{
    private IntPtr _handle;
    private MidiInProc? _callback; // keep the delegate alive while the device is open
    public event Action<int, int, int>? NoteOn;      // channel (1-16), note, velocity
    public event Action<int, int, int>? ControlChange; // channel, cc, value

    public static List<string> Devices()
    {
        var list = new List<string>();
        try
        {
            uint n = midiInGetNumDevs();
            for (uint i = 0; i < n; i++)
            {
                var caps = new MIDIINCAPS();
                if (midiInGetDevCaps((UIntPtr)i, ref caps, (uint)Marshal.SizeOf<MIDIINCAPS>()) == 0)
                    list.Add(caps.szPname);
            }
        }
        catch (Exception ex) { Log.Error("MIDI device list", ex); }
        return list;
    }

    public bool Open(string deviceName)
    {
        Close();
        var devices = Devices();
        int id = devices.FindIndex(d => d.Equals(deviceName, StringComparison.OrdinalIgnoreCase));
        if (id < 0) { Log.Warn($"MIDI device not found: {deviceName}"); return false; }

        _callback = OnMidi;
        int r = midiInOpen(out _handle, (uint)id, _callback, IntPtr.Zero, CALLBACK_FUNCTION);
        if (r != 0) { Log.Warn($"midiInOpen failed ({r}) for {deviceName}"); _handle = IntPtr.Zero; return false; }
        midiInStart(_handle);
        Log.Info($"MIDI input open: {deviceName}");
        return true;
    }

    public void Close()
    {
        if (_handle == IntPtr.Zero) return;
        try { midiInStop(_handle); midiInReset(_handle); midiInClose(_handle); } catch { }
        _handle = IntPtr.Zero;
    }

    private void OnMidi(IntPtr h, uint msg, IntPtr inst, IntPtr p1, IntPtr p2)
    {
        if (msg != MIM_DATA) return;
        try
        {
            int data = (int)(p1.ToInt64() & 0xFFFFFF);
            int status = data & 0xFF, d1 = (data >> 8) & 0x7F, d2 = (data >> 16) & 0x7F;
            int type = status & 0xF0, ch = (status & 0x0F) + 1;
            if (type == 0x90 && d2 > 0) NoteOn?.Invoke(ch, d1, d2);
            else if (type == 0xB0) ControlChange?.Invoke(ch, d1, d2);
        }
        catch (Exception ex) { Log.Error("MIDI callback", ex); }
    }

    public void Dispose() => Close();

    // ---- winmm ----
    private delegate void MidiInProc(IntPtr hMidiIn, uint wMsg, IntPtr dwInstance, IntPtr dwParam1, IntPtr dwParam2);
    private const uint MIM_DATA = 0x3C3;
    private const int CALLBACK_FUNCTION = 0x30000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MIDIINCAPS
    {
        public ushort wMid, wPid;
        public uint vDriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szPname;
        public uint dwSupport;
    }

    [DllImport("winmm.dll")] private static extern uint midiInGetNumDevs();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] private static extern int midiInGetDevCaps(UIntPtr id, ref MIDIINCAPS caps, uint size);
    [DllImport("winmm.dll")] private static extern int midiInOpen(out IntPtr h, uint id, MidiInProc cb, IntPtr inst, int flags);
    [DllImport("winmm.dll")] private static extern int midiInStart(IntPtr h);
    [DllImport("winmm.dll")] private static extern int midiInStop(IntPtr h);
    [DllImport("winmm.dll")] private static extern int midiInReset(IntPtr h);
    [DllImport("winmm.dll")] private static extern int midiInClose(IntPtr h);
}

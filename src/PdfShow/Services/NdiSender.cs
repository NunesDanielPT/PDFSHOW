using System.Runtime.InteropServices;

namespace PdfShow.Services;

/// <summary>
/// NDI video sender. Loads the NDI runtime dynamically (Processing.NDI.Lib.x64.dll from the
/// NDI Tools / NDI Runtime install), so PDFSHOW runs fine on machines without NDI.
/// The last frame is re-sent every second so receivers keep the source alive.
/// </summary>
public sealed class NdiSender : IDisposable
{
    private static IntPtr _lib;
    private static bool _initialized;
    private static InitializeFn? _initialize;
    private static SendCreateFn? _sendCreate;
    private static SendDestroyFn? _sendDestroy;
    private static SendVideoFn? _sendVideo;

    private IntPtr _sender;
    private IntPtr _namePtr;
    private byte[]? _frame;
    private int _w, _h;
    private readonly object _gate = new();
    private Timer? _keepAlive;

    public static string? LastError { get; private set; }

    public bool IsRunning => _sender != IntPtr.Zero;

    public static bool TryLoadRuntime()
    {
        if (_initialized) return true;
        try
        {
            var candidates = new List<string>();
            foreach (var env in new[] { "NDI_RUNTIME_DIR_V6", "NDI_RUNTIME_DIR_V5", "NDI_RUNTIME_DIR_V4" })
            {
                var dir = Environment.GetEnvironmentVariable(env);
                if (!string.IsNullOrEmpty(dir)) candidates.Add(Path.Combine(dir, "Processing.NDI.Lib.x64.dll"));
            }
            candidates.Add(Path.Combine(AppContext.BaseDirectory, "Processing.NDI.Lib.x64.dll"));
            candidates.Add("Processing.NDI.Lib.x64.dll");

            foreach (var c in candidates)
                if ((Path.IsPathRooted(c) ? File.Exists(c) : true) && NativeLibrary.TryLoad(c, out _lib)) break;

            if (_lib == IntPtr.Zero)
            {
                LastError = "NDI runtime not found. Install NDI Tools or the NDI Runtime (ndi.video).";
                return false;
            }
            _initialize = Get<InitializeFn>("NDIlib_initialize");
            _sendCreate = Get<SendCreateFn>("NDIlib_send_create");
            _sendDestroy = Get<SendDestroyFn>("NDIlib_send_destroy");
            _sendVideo = Get<SendVideoFn>("NDIlib_send_send_video_v2");
            if (!_initialize())
            {
                LastError = "NDIlib_initialize failed (CPU not supported?).";
                return false;
            }
            _initialized = true;
            return true;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            Log.Error("NDI load", ex);
            return false;
        }
    }

    private static T Get<T>(string name) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(_lib, name));

    public bool Start(string name)
    {
        Stop();
        if (!TryLoadRuntime()) return false;
        _namePtr = Marshal.StringToCoTaskMemUTF8(name);
        var create = new NDIlib_send_create_t { p_ndi_name = _namePtr, p_groups = IntPtr.Zero, clock_video = false, clock_audio = false };
        _sender = _sendCreate!(ref create);
        if (_sender == IntPtr.Zero)
        {
            LastError = "NDIlib_send_create failed.";
            Marshal.FreeCoTaskMem(_namePtr); _namePtr = IntPtr.Zero;
            return false;
        }
        _keepAlive = new Timer(_ => Resend(), null, 1000, 1000);
        Log.Info($"NDI sender started: {name}");
        return true;
    }

    /// <summary>Sends a BGRA frame (premultiplied, stride = w*4). The buffer is copied.</summary>
    public void Send(byte[] bgra, int w, int h)
    {
        lock (_gate)
        {
            if (_frame == null || _frame.Length != bgra.Length) _frame = new byte[bgra.Length];
            Buffer.BlockCopy(bgra, 0, _frame, 0, bgra.Length);
            _w = w; _h = h;
        }
        Task.Run(Resend);
    }

    private void Resend()
    {
        lock (_gate)
        {
            if (_sender == IntPtr.Zero || _frame == null) return;
            var handle = GCHandle.Alloc(_frame, GCHandleType.Pinned);
            try
            {
                var vf = new NDIlib_video_frame_v2_t
                {
                    xres = _w,
                    yres = _h,
                    FourCC = 0x41524742, // 'BGRA'
                    frame_rate_N = 30000,
                    frame_rate_D = 1001,
                    picture_aspect_ratio = 0f,       // 0 = square pixels
                    frame_format_type = 1,           // progressive
                    timecode = long.MaxValue,        // NDIlib_send_timecode_synthesize
                    p_data = handle.AddrOfPinnedObject(),
                    line_stride_in_bytes = _w * 4,
                    p_metadata = IntPtr.Zero,
                    timestamp = 0
                };
                _sendVideo!(_sender, ref vf);
            }
            catch (Exception ex) { Log.Error("NDI send", ex); }
            finally { handle.Free(); }
        }
    }

    public void Stop()
    {
        _keepAlive?.Dispose(); _keepAlive = null;
        lock (_gate)
        {
            if (_sender != IntPtr.Zero) { try { _sendDestroy!(_sender); } catch { } _sender = IntPtr.Zero; }
            if (_namePtr != IntPtr.Zero) { Marshal.FreeCoTaskMem(_namePtr); _namePtr = IntPtr.Zero; }
        }
    }

    public void Dispose() => Stop();

    // ---- NDI SDK interop ----
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    private delegate bool InitializeFn();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr SendCreateFn(ref NDIlib_send_create_t settings);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SendDestroyFn(IntPtr instance);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SendVideoFn(IntPtr instance, ref NDIlib_video_frame_v2_t frame);

    [StructLayout(LayoutKind.Sequential)]
    private struct NDIlib_send_create_t
    {
        public IntPtr p_ndi_name;
        public IntPtr p_groups;
        [MarshalAs(UnmanagedType.U1)] public bool clock_video;
        [MarshalAs(UnmanagedType.U1)] public bool clock_audio;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NDIlib_video_frame_v2_t
    {
        public int xres;
        public int yres;
        public int FourCC;
        public int frame_rate_N;
        public int frame_rate_D;
        public float picture_aspect_ratio;
        public int frame_format_type;
        public long timecode;
        public IntPtr p_data;
        public int line_stride_in_bytes;
        public IntPtr p_metadata;
        public long timestamp;
    }
}

using System.Net;
using System.Net.Sockets;
using System.Text;

namespace PdfShow.Services;

/// <summary>
/// Minimal OSC-over-UDP receiver. Addresses: /pdfshow/next, /pdfshow/prev, /pdfshow/goto 5,
/// /pdfshow/file/next, /pdfshow/file/load 2, /pdfshow/black, /pdfshow/black/on, /pdfshow/logo ...
/// The "/pdfshow" prefix is optional. A numeric argument of 0 on a toggle (e.g. /pdfshow/black 0)
/// means off, any other number means on (handy for buttons that send 1 on press / 0 on release:
/// only presses with value != 0 trigger navigation).
/// </summary>
public sealed class OscServer : IDisposable
{
    private readonly IRemoteTarget _target;
    private UdpClient? _udp;
    private CancellationTokenSource? _cts;

    public int Port { get; private set; }
    public bool Running => _udp != null;
    public event Action<string>? MessageReceived;

    public OscServer(IRemoteTarget target) => _target = target;

    public void Start(int port)
    {
        Stop();
        try
        {
            _udp = new UdpClient(new IPEndPoint(IPAddress.Any, port));
            Port = port;
            _cts = new CancellationTokenSource();
            _ = Task.Run(() => Loop(_udp, _cts.Token));
            Log.Info($"OSC listening on UDP {port}");
        }
        catch (Exception ex)
        {
            Log.Error($"OSC could not bind UDP {port}", ex);
            _udp = null;
            throw;
        }
    }

    public void Stop()
    {
        try { _cts?.Cancel(); } catch { }
        try { _udp?.Dispose(); } catch { }
        _udp = null;
    }

    private async Task Loop(UdpClient udp, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var res = await udp.ReceiveAsync(ct).ConfigureAwait(false);
                foreach (var (address, args) in OscParser.Parse(res.Buffer))
                    Handle(address, args);
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) { /* ICMP port unreachable etc. — keep listening */ }
            catch (Exception ex) { Log.Error("OSC receive", ex); }
        }
    }

    private void Handle(string address, List<object> args)
    {
        MessageReceived?.Invoke(address + (args.Count > 0 ? " " + string.Join(" ", args) : ""));
        if (!RemoteCommandParser.TryParse(address, out var cmd)) return;

        double? num = args.Count > 0 ? OscParser.AsNumber(args[0]) : null;
        int iarg = num.HasValue ? (int)Math.Round(num.Value) : 0;

        // Toggles with an explicit value become on/off
        if (num.HasValue && cmd == RemoteCommand.Black) cmd = iarg != 0 ? RemoteCommand.BlackOn : RemoteCommand.BlackOff;
        else if (num.HasValue && cmd == RemoteCommand.Logo) cmd = iarg != 0 ? RemoteCommand.LogoOn : RemoteCommand.LogoOff;
        // Momentary buttons: ignore the release (value 0) for navigation
        else if (num.HasValue && iarg == 0 && cmd is RemoteCommand.Next or RemoteCommand.Prev or RemoteCommand.NextFile
                     or RemoteCommand.PrevFile or RemoteCommand.First or RemoteCommand.Last) return;

        _target.Execute(cmd, iarg);
    }

    public void Dispose() => Stop();
}

public static class OscParser
{
    public static List<(string address, List<object> args)> Parse(byte[] data)
    {
        var result = new List<(string, List<object>)>();
        try { ParseInto(data, 0, data.Length, result, 0); } catch { /* malformed packet */ }
        return result;
    }

    private static void ParseInto(byte[] d, int start, int end, List<(string, List<object>)> result, int depth)
    {
        if (depth > 8 || end - start < 4) return;
        int pos = start;
        var first = ReadString(d, ref pos, end);
        if (first == "#bundle")
        {
            pos += 8; // timetag
            while (pos + 4 <= end)
            {
                int size = ReadInt(d, ref pos);
                if (size <= 0 || pos + size > end) break;
                ParseInto(d, pos, pos + size, result, depth + 1);
                pos += size;
            }
            return;
        }
        if (!first.StartsWith('/')) return;

        var args = new List<object>();
        if (pos < end && d[pos] == (byte)',')
        {
            var tags = ReadString(d, ref pos, end);
            foreach (var t in tags.Skip(1))
            {
                switch (t)
                {
                    case 'i': args.Add(ReadInt(d, ref pos)); break;
                    case 'f':
                        {
                            var b = new[] { d[pos + 3], d[pos + 2], d[pos + 1], d[pos] };
                            if (!BitConverter.IsLittleEndian) Array.Reverse(b);
                            args.Add(BitConverter.ToSingle(b, 0)); pos += 4; break;
                        }
                    case 's': args.Add(ReadString(d, ref pos, end)); break;
                    case 'T': args.Add(1); break;
                    case 'F': args.Add(0); break;
                    case 'h': case 'd': case 't': pos += 8; break;
                    case 'b': { int n = ReadInt(d, ref pos); pos += (n + 3) & ~3; break; }
                    default: break; // N, I, etc. carry no data
                }
            }
        }
        result.Add((first, args));
    }

    private static string ReadString(byte[] d, ref int pos, int end)
    {
        int s = pos;
        while (pos < end && d[pos] != 0) pos++;
        var str = Encoding.UTF8.GetString(d, s, pos - s);
        pos++;                       // null terminator
        pos = (pos + 3) & ~3;        // 4-byte alignment
        return str;
    }

    private static int ReadInt(byte[] d, ref int pos)
    {
        int v = (d[pos] << 24) | (d[pos + 1] << 16) | (d[pos + 2] << 8) | d[pos + 3];
        pos += 4;
        return v;
    }

    public static double? AsNumber(object o) => o switch
    {
        int i => i,
        float f => f,
        string s when double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) => v,
        _ => null
    };
}

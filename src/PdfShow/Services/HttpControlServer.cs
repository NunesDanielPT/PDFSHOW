using System.Net;
using System.Net.Sockets;
using System.Text;

namespace PdfShow.Services;

/// <summary>
/// Tiny HTTP server (no admin rights / URL ACL needed) for Bitfocus Companion "Generic HTTP"
/// and a phone/tablet web remote.
///   GET or POST /api/next, /api/prev, /api/goto/5, /api/file/next, /api/file/load/2,
///               /api/black, /api/black/on, /api/logo/off, /api/clear, /api/timer/start ...
///   GET /api/state  → JSON (current file, page, pages, black, logo, timers)
///   GET /           → web remote
/// </summary>
public sealed class HttpControlServer : IDisposable
{
    private readonly IRemoteTarget _target;
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;

    public int Port { get; private set; }

    public HttpControlServer(IRemoteTarget target) => _target = target;

    public void Start(int port)
    {
        Stop();
        _listener = new TcpListener(IPAddress.Any, port);
        _listener.Start();
        Port = port;
        _cts = new CancellationTokenSource();
        _ = Task.Run(() => AcceptLoop(_listener, _cts.Token));
        Log.Info($"HTTP control on port {port}");
    }

    public void Stop()
    {
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        _listener = null;
    }

    private async Task AcceptLoop(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                _ = Task.Run(() => HandleClient(client, ct));
            }
            catch (OperationCanceledException) { break; }
            catch (ObjectDisposedException) { break; }
            catch (Exception ex) { Log.Warn($"HTTP accept: {ex.Message}"); await Task.Delay(200).ConfigureAwait(false); }
        }
    }

    private async Task HandleClient(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                client.ReceiveTimeout = 3000;
                using var stream = client.GetStream();
                var buf = new byte[8192];
                int read = 0;
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(3000);
                // read until end of headers
                while (read < buf.Length)
                {
                    int n = await stream.ReadAsync(buf.AsMemory(read), timeout.Token).ConfigureAwait(false);
                    if (n == 0) break;
                    read += n;
                    if (Encoding.ASCII.GetString(buf, 0, read).Contains("\r\n\r\n")) break;
                }
                var header = Encoding.ASCII.GetString(buf, 0, read);
                var firstLine = header.Split("\r\n")[0].Split(' ');
                if (firstLine.Length < 2) return;
                var method = firstLine[0];
                var path = Uri.UnescapeDataString(firstLine[1].Split('?')[0]);

                if (method == "OPTIONS") { await Respond(stream, 204, "text/plain", ""); return; }

                if (path == "/" || path == "/index.html")
                {
                    await Respond(stream, 200, "text/html; charset=utf-8", WebRemote.Html);
                    return;
                }
                if (path.Equals("/api/state", StringComparison.OrdinalIgnoreCase))
                {
                    await Respond(stream, 200, "application/json", _target.StateJson());
                    return;
                }

                // trailing number = argument (/api/goto/5, /api/file/load/2)
                var segs = path.Trim('/').Split('/').ToList();
                int arg = 0;
                if (segs.Count > 1 && int.TryParse(segs[^1], out var n2)) { arg = n2; segs.RemoveAt(segs.Count - 1); }
                var cmdPath = string.Join('/', segs);

                if (RemoteCommandParser.TryParse(cmdPath, out var cmd))
                {
                    _target.Execute(cmd, arg);
                    await Respond(stream, 200, "application/json", _target.StateJson());
                }
                else
                {
                    await Respond(stream, 404, "application/json", "{\"error\":\"unknown command\"}");
                }
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or SocketException) { }
            catch (Exception ex) { Log.Warn($"HTTP client: {ex.Message}"); }
        }
    }

    private static async Task Respond(NetworkStream s, int code, string type, string body)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var status = code switch { 200 => "OK", 204 => "No Content", 404 => "Not Found", _ => "Error" };
        var head = $"HTTP/1.1 {code} {status}\r\nContent-Type: {type}\r\nContent-Length: {bytes.Length}\r\n" +
                   "Access-Control-Allow-Origin: *\r\nAccess-Control-Allow-Methods: GET, POST, OPTIONS\r\n" +
                   "Cache-Control: no-store\r\nConnection: close\r\n\r\n";
        var hb = Encoding.ASCII.GetBytes(head);
        await s.WriteAsync(hb).ConfigureAwait(false);
        if (bytes.Length > 0) await s.WriteAsync(bytes).ConfigureAwait(false);
    }

    public void Dispose() => Stop();
}

internal static class WebRemote
{
    public const string Html = """
<!doctype html>
<html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1,user-scalable=no">
<title>PDFSHOW Remote</title>
<style>
 body{margin:0;background:#111;color:#eee;font-family:Segoe UI,system-ui,sans-serif;display:flex;flex-direction:column;height:100vh}
 header{padding:12px 16px;background:#1b1b1b;border-bottom:1px solid #333}
 #file{font-size:15px;color:#aaa;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
 #page{font-size:40px;font-weight:700}
 #timer{font-size:22px;font-variant-numeric:tabular-nums}
 .warn{color:#ffb020}.over{color:#ff4040}
 main{flex:1;display:grid;grid-template-columns:1fr 1fr;gap:10px;padding:10px}
 button{border:0;border-radius:10px;font-size:20px;font-weight:600;color:#fff;background:#2a2a2a}
 button:active{filter:brightness(1.4)}
 #next{grid-column:2;grid-row:1/3;background:#1f6f3f;font-size:34px}
 #prev{grid-column:1;grid-row:1/3;font-size:34px}
 .on{background:#b02020!important}
</style></head><body>
<header><div id="file">—</div><div id="page">– / –</div><div id="timer"></div></header>
<main>
 <button id="prev" onclick="c('prev')">◀ PREV</button>
 <button id="next" onclick="c('next')">NEXT ▶</button>
 <button id="black" onclick="c('black')">BLACK</button>
 <button id="logo" onclick="c('logo')">LOGO</button>
 <button onclick="c('file/prev')">⏮ PREV FILE</button>
 <button onclick="c('file/next')">NEXT FILE ⏭</button>
</main>
<script>
function fmt(s){const n=s<0;s=Math.abs(Math.round(s));const h=Math.floor(s/3600),m=Math.floor(s%3600/60),x=s%60;
 return (n?'-':'')+(h?h+':':'')+String(m).padStart(2,'0')+':'+String(x).padStart(2,'0');}
function show(s){
 document.getElementById('file').textContent=s.file||'—';
 document.getElementById('page').textContent=s.pages?(s.page+' / '+s.pages):'– / –';
 const t=document.getElementById('timer');
 t.textContent='⏱ '+fmt(s.elapsedSeconds)+(s.remainingSeconds!=null?'   ⌛ '+fmt(s.remainingSeconds):'');
 t.className=s.remainingSeconds==null?'':(s.remainingSeconds<0?'over':(s.warning?'warn':''));
 document.getElementById('black').classList.toggle('on',s.black);
 document.getElementById('logo').classList.toggle('on',s.logo);
}
async function c(p){try{show(await (await fetch('/api/'+p,{method:'POST'})).json())}catch(e){}}
async function poll(){try{show(await (await fetch('/api/state')).json())}catch(e){} setTimeout(poll,1000)}
poll();
</script></body></html>
""";
}

using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PdfShow.Services;

/// <summary>Composes what is on air (page / black / logo) into BGRA frames and sends them over NDI.</summary>
public sealed class NdiOutput : IDisposable
{
    private readonly PresentationController _ctl;
    private readonly NdiSender _sender = new();
    private int _renderGen;

    public bool IsRunning => _sender.IsRunning;
    public string Status { get; private set; } = "NDI off";

    public NdiOutput(PresentationController ctl)
    {
        _ctl = ctl;
        _ctl.OutputChanged += OnOutputChanged;
    }

    public bool Start()
    {
        var s = _ctl.Settings;
        if (!_sender.Start(string.IsNullOrWhiteSpace(s.NdiName) ? "PDFSHOW" : s.NdiName))
        {
            Status = "NDI error: " + (NdiSender.LastError ?? "unknown");
            return false;
        }
        Status = $"NDI: \"{s.NdiName}\" {s.NdiWidth}×{s.NdiHeight}";
        OnOutputChanged();
        return true;
    }

    public void Stop()
    {
        _sender.Stop();
        Status = "NDI off";
    }

    private async void OnOutputChanged()
    {
        if (!_sender.IsRunning) return;
        int gen = ++_renderGen;
        try
        {
            int w = Math.Clamp(_ctl.Settings.NdiWidth, 320, 7680), h = Math.Clamp(_ctl.Settings.NdiHeight, 240, 4320);
            ImageSource? img = null;
            if (_ctl.Logo) img = _ctl.LogoImage;
            else if (!_ctl.Black && _ctl.Doc != null) img = await _ctl.Doc.RenderAsync(_ctl.PageIndex, w, h);
            if (gen != _renderGen) return; // a newer change arrived while rendering

            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(Brushes.Black, null, new Rect(0, 0, w, h));
                if (img is BitmapSource bs && bs.PixelWidth > 0)
                {
                    double scale = Math.Min((double)w / bs.PixelWidth, (double)h / bs.PixelHeight);
                    double dw = bs.PixelWidth * scale, dh = bs.PixelHeight * scale;
                    dc.DrawImage(bs, new Rect((w - dw) / 2, (h - dh) / 2, dw, dh));
                }
            }
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            var buf = new byte[w * h * 4];
            rtb.CopyPixels(buf, w * 4, 0);
            _sender.Send(buf, w, h);
        }
        catch (Exception ex) { Log.Error("NDI compose", ex); }
    }

    public void Dispose()
    {
        _ctl.OutputChanged -= OnOutputChanged;
        _sender.Dispose();
    }
}

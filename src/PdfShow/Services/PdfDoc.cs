using System.Windows.Media.Imaging;
using WinPdf = global::Windows.Data.Pdf;
using WinStorage = global::Windows.Storage;
using WinStreams = global::Windows.Storage.Streams;

namespace PdfShow.Services;

/// <summary>
/// A loaded PDF, rendered with the Windows built-in PDF engine (Windows.Data.Pdf, same as Edge).
/// Renders are serialized (the engine is not happy with concurrent page renders) and cached.
/// </summary>
public sealed class PdfDoc : IDisposable
{
    private readonly WinPdf.PdfDocument _doc;
    private readonly SemaphoreSlim _renderLock = new(1, 1);
    private readonly Dictionary<(int page, int w, int h), BitmapSource> _cache = new();
    private readonly LinkedList<(int, int, int)> _lru = new();
    private const int MaxCacheEntries = 60;
    private bool _disposed;

    public string FilePath { get; }
    public int PageCount { get; }

    private PdfDoc(string path, WinPdf.PdfDocument doc)
    {
        FilePath = path;
        _doc = doc;
        PageCount = (int)doc.PageCount;
    }

    public static async Task<PdfDoc> OpenAsync(string path, string? password = null)
    {
        var file = await WinStorage.StorageFile.GetFileFromPathAsync(Path.GetFullPath(path));
        var doc = string.IsNullOrEmpty(password)
            ? await WinPdf.PdfDocument.LoadFromFileAsync(file)
            : await WinPdf.PdfDocument.LoadFromFileAsync(file, password);
        return new PdfDoc(path, doc);
    }

    /// <summary>Page size in points (1/72") — used to compute aspect ratios.</summary>
    public (double w, double h) PageSize(int index)
    {
        using var page = _doc.GetPage((uint)Math.Clamp(index, 0, PageCount - 1));
        return (page.Size.Width, page.Size.Height);
    }

    public BitmapSource? TryGetCached(int index, int boxW, int boxH)
    {
        lock (_cache) return _cache.TryGetValue((index, boxW, boxH), out var b) ? b : null;
    }

    /// <summary>Renders page (0-based) to fit inside boxW x boxH pixels, keeping aspect ratio.</summary>
    public async Task<BitmapSource?> RenderAsync(int index, int boxW, int boxH, bool cache = true)
    {
        if (_disposed || index < 0 || index >= PageCount || boxW < 8 || boxH < 8) return null;
        var key = (index, boxW, boxH);
        lock (_cache)
        {
            if (_cache.TryGetValue(key, out var hit))
            {
                _lru.Remove(key); _lru.AddFirst(key);
                return hit;
            }
        }

        await _renderLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed) return null;
            lock (_cache) if (_cache.TryGetValue(key, out var hit2)) return hit2;

            using var page = _doc.GetPage((uint)index);
            double pw = Math.Max(1, page.Size.Width), ph = Math.Max(1, page.Size.Height);
            double scale = Math.Min(boxW / pw, boxH / ph);
            var opts = new WinPdf.PdfPageRenderOptions
            {
                DestinationWidth = (uint)Math.Max(1, Math.Round(pw * scale)),
                DestinationHeight = (uint)Math.Max(1, Math.Round(ph * scale)),
                BackgroundColor = global::Windows.UI.Color.FromArgb(255, 255, 255, 255)
            };

            using var ras = new WinStreams.InMemoryRandomAccessStream();
            await page.RenderToStreamAsync(ras, opts);
            ras.Seek(0);
            using var ms = new MemoryStream();
            using (var s = ras.AsStreamForRead()) await s.CopyToAsync(ms).ConfigureAwait(false);
            ms.Position = 0;

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();

            if (!cache) return bmp; // thumbnails: don't evict the output's prefetched slides
            lock (_cache)
            {
                _cache[key] = bmp;
                _lru.AddFirst(key);
                while (_lru.Count > MaxCacheEntries)
                {
                    _cache.Remove(_lru.Last!.Value);
                    _lru.RemoveLast();
                }
            }
            return bmp;
        }
        catch (Exception ex)
        {
            Log.Error($"Render page {index + 1} of {FilePath} failed", ex);
            return null;
        }
        finally
        {
            _renderLock.Release();
        }
    }

    public void Dispose()
    {
        _disposed = true;
        lock (_cache) { _cache.Clear(); _lru.Clear(); }
    }
}

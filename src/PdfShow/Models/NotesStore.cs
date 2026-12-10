using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PdfShow.Models;

/// <summary>
/// Speaker notes per page. PDFs do not carry speaker notes, so they are kept in a sidecar file
/// next to the PDF ("deck.pdf.notes.json"). If that folder is read-only (USB stick, network share)
/// the notes go to %AppData%\PDFSHOW\notes instead.
/// </summary>
public sealed class NotesStore
{
    private readonly Dictionary<int, string> _notes = new();
    private readonly string _pdfPath;
    private string _savePath;

    private NotesStore(string pdfPath)
    {
        _pdfPath = pdfPath;
        _savePath = SidecarPath(pdfPath);
    }

    public static string SidecarPath(string pdf) => pdf + ".notes.json";

    public static string FallbackPath(string pdf)
    {
        var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(pdf.ToLowerInvariant())))[..16];
        return Path.Combine(AppSettings.Folder, "notes", $"{Path.GetFileNameWithoutExtension(pdf)}_{hash}.json");
    }

    public static NotesStore Load(string pdfPath)
    {
        var s = new NotesStore(pdfPath);
        foreach (var candidate in new[] { SidecarPath(pdfPath), FallbackPath(pdfPath) })
        {
            try
            {
                if (!File.Exists(candidate)) continue;
                var data = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(candidate));
                if (data == null) continue;
                foreach (var kv in data)
                    if (int.TryParse(kv.Key, out var page)) s._notes[page] = kv.Value;
                s._savePath = candidate;
                break;
            }
            catch (Exception ex) { Log.Error($"Notes load failed: {candidate}", ex); }
        }
        return s;
    }

    /// <summary>Page is 1-based, as people read it.</summary>
    public string Get(int page) => _notes.TryGetValue(page, out var t) ? t : "";

    public void Set(int page, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) _notes.Remove(page);
        else _notes[page] = text;
    }

    public bool HasAny => _notes.Count > 0;

    /// <summary>Imports a plain text file where pages are separated by lines like "--- 3" or "## 3".</summary>
    public int ImportText(string file)
    {
        int count = 0, page = 1;
        var sb = new StringBuilder();
        void Flush()
        {
            var t = sb.ToString().Trim();
            if (t.Length > 0) { _notes[page] = t; count++; }
            sb.Clear();
        }
        foreach (var raw in File.ReadAllLines(file))
        {
            var line = raw.Trim();
            var marker = line.StartsWith("---") ? line[3..] : line.StartsWith("##") ? line[2..] : null;
            if (marker != null && int.TryParse(marker.Trim().TrimStart('#', '-', ' ').Replace("Slide", "", StringComparison.OrdinalIgnoreCase).Trim(), out var p))
            {
                Flush();
                page = Math.Max(1, p);
                continue;
            }
            sb.AppendLine(raw);
        }
        Flush();
        return count;
    }

    public void Save()
    {
        var json = JsonSerializer.Serialize(_notes.OrderBy(k => k.Key).ToDictionary(k => k.Key.ToString(), k => k.Value), AppSettings.JsonOpts);
        foreach (var target in new[] { _savePath, FallbackPath(_pdfPath) }.Distinct())
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllText(target, json);
                _savePath = target;
                return;
            }
            catch (Exception ex) { Log.Warn($"Notes save to {target} failed: {ex.Message}"); }
        }
    }
}

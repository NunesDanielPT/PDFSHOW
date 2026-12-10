using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace PdfShow.Models;

public sealed class PlaylistItem : INotifyPropertyChanged
{
    private string _path = "";
    private string _title = "";
    private int _durationMinutes;
    private int _pageCount;
    private bool _isLive;
    private bool _missing;

    public string Path { get => _path; set { _path = value; OnChanged(); } }
    public string Title { get => _title; set { _title = value; OnChanged(); } }

    /// <summary>Speaker slot length in minutes (0 = no countdown).</summary>
    public int DurationMinutes { get => _durationMinutes; set { _durationMinutes = Math.Max(0, value); OnChanged(); OnChanged(nameof(Info)); } }

    [System.Text.Json.Serialization.JsonIgnore]
    public int PageCount { get => _pageCount; set { _pageCount = value; OnChanged(); OnChanged(nameof(Info)); } }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsLive { get => _isLive; set { _isLive = value; OnChanged(); } }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool Missing { get => _missing; set { _missing = value; OnChanged(); OnChanged(nameof(Info)); } }

    [System.Text.Json.Serialization.JsonIgnore]
    public string Info
    {
        get
        {
            if (Missing) return "FILE NOT FOUND";
            var p = PageCount > 0 ? $"{PageCount} pages" : "";
            var d = DurationMinutes > 0 ? $"{DurationMinutes} min" : "";
            return string.Join("  ·  ", new[] { p, d }.Where(s => s.Length > 0));
        }
    }

    public static PlaylistItem FromFile(string path, int defaultMinutes) => new()
    {
        Path = path,
        Title = System.IO.Path.GetFileNameWithoutExtension(path),
        DurationMinutes = defaultMinutes,
        Missing = !File.Exists(path)
    };

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnChanged([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}

/// <summary>Serializable playlist (.pdfshow file). Paths are stored absolute and relative to the playlist file.</summary>
public sealed class PlaylistFile
{
    public int Version { get; set; } = 1;
    public List<Entry> Items { get; set; } = new();

    public sealed class Entry
    {
        public string Path { get; set; } = "";
        public string RelativePath { get; set; } = "";
        public string Title { get; set; } = "";
        public int DurationMinutes { get; set; }
    }

    public static void Save(string file, IEnumerable<PlaylistItem> items)
    {
        var dir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(file)) ?? "";
        var pf = new PlaylistFile
        {
            Items = items.Select(i => new Entry
            {
                Path = i.Path,
                RelativePath = System.IO.Path.GetRelativePath(dir, i.Path),
                Title = i.Title,
                DurationMinutes = i.DurationMinutes
            }).ToList()
        };
        File.WriteAllText(file, JsonSerializer.Serialize(pf, AppSettings.JsonOpts));
    }

    public static List<PlaylistItem> Load(string file)
    {
        var dir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(file)) ?? "";
        var pf = JsonSerializer.Deserialize<PlaylistFile>(File.ReadAllText(file), AppSettings.JsonOpts) ?? new PlaylistFile();
        var list = new List<PlaylistItem>();
        foreach (var e in pf.Items)
        {
            var path = e.Path;
            // If the playlist folder was moved (USB pen, other laptop), fall back to the relative path
            if (!File.Exists(path) && !string.IsNullOrEmpty(e.RelativePath))
            {
                var rel = System.IO.Path.GetFullPath(System.IO.Path.Combine(dir, e.RelativePath));
                if (File.Exists(rel)) path = rel;
            }
            list.Add(new PlaylistItem
            {
                Path = path,
                Title = string.IsNullOrWhiteSpace(e.Title) ? System.IO.Path.GetFileNameWithoutExtension(path) : e.Title,
                DurationMinutes = e.DurationMinutes,
                Missing = !File.Exists(path)
            });
        }
        return list;
    }
}

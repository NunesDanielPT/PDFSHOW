using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PdfShow.Models;

namespace PdfShow.Services;

public enum TimerState { Normal, Warning, Over }

/// <summary>
/// Single source of truth for what is on air. Lives on the UI thread; remote commands from
/// other threads are marshalled through the dispatcher.
/// </summary>
public sealed class PresentationController : INotifyPropertyChanged, IRemoteTarget
{
    private readonly Dispatcher _ui;
    private readonly DispatcherTimer _tick;
    private int _loadGeneration;

    public AppSettings Settings { get; private set; }
    public ObservableCollection<PlaylistItem> Playlist { get; } = new();

    public PresentationController(AppSettings settings)
    {
        Settings = settings;
        _ui = Application.Current.Dispatcher;
        _tick = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        _tick.Tick += (_, _) => UpdateClock();
        _tick.Start();
        LoadLogo();
        UpdateClock();
    }

    // ------------------------------------------------------------------ state

    private PdfDoc? _doc;
    public PdfDoc? Doc { get => _doc; private set { _doc = value; OnChanged(); OnChanged(nameof(HasDoc)); } }
    public bool HasDoc => _doc != null;

    public NotesStore? Notes { get; private set; }

    private PlaylistItem? _current;
    public PlaylistItem? CurrentItem { get => _current; private set { _current = value; OnChanged(); OnChanged(nameof(CurrentTitle)); } }
    public string CurrentTitle => _current?.Title ?? "No file loaded — drop PDFs here or click Add";

    public int CurrentItemIndex => _current == null ? -1 : Playlist.IndexOf(_current);

    private int _page;
    /// <summary>0-based page index.</summary>
    public int PageIndex
    {
        get => _page;
        private set
        {
            _page = value;
            OnChanged(); OnChanged(nameof(PageLabel)); OnChanged(nameof(IsLastPage)); OnChanged(nameof(Progress));
            OnChanged(nameof(CurrentNotes));
        }
    }

    public int PageCount => _doc?.PageCount ?? 0;
    public string PageLabel => _doc == null ? "– / –" : $"{_page + 1} / {_doc.PageCount}";
    public bool IsLastPage => _doc != null && _page >= _doc.PageCount - 1;
    public double Progress => _doc == null || _doc.PageCount <= 1 ? (_doc == null ? 0 : 1) : (double)_page / (_doc.PageCount - 1);

    public PlaylistItem? NextItem
    {
        get
        {
            int i = CurrentItemIndex;
            return i >= 0 && i + 1 < Playlist.Count ? Playlist[i + 1] : null;
        }
    }

    public string CurrentNotes
    {
        get => Notes?.Get(_page + 1) ?? "";
        set
        {
            if (Notes == null) return;
            Notes.Set(_page + 1, value);
            ScheduleNotesSave();
            OnChanged();
        }
    }

    private bool _black, _logo;
    public bool Black { get => _black; private set { _black = value; OnChanged(); OnChanged(nameof(OutputStateLabel)); } }
    public bool Logo { get => _logo; private set { _logo = value; OnChanged(); OnChanged(nameof(OutputStateLabel)); } }
    public string OutputStateLabel => _black ? "BLACK" : _logo ? "LOGO" : "LIVE";

    public BitmapSource? LogoImage { get; private set; }

    /// <summary>Raised whenever what should be on the output changes (page, file, black, logo).</summary>
    public event Action? OutputChanged;
    /// <summary>Raised when a new document is loaded (thumbnails must be rebuilt).</summary>
    public event Action? DocumentChanged;
    public event Action<string>? Error;

    /// <summary>Output window size in physical pixels, used for prefetching renders.</summary>
    public (int w, int h) OutputPixels { get; set; } = (1920, 1080);

    // ------------------------------------------------------------------ playlist

    public void AddFiles(IEnumerable<string> files, int insertAt = -1)
    {
        foreach (var f in files.Where(f => f.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)))
        {
            var item = PlaylistItem.FromFile(f, Settings.DefaultDurationMinutes);
            if (insertAt >= 0 && insertAt <= Playlist.Count) Playlist.Insert(insertAt++, item);
            else Playlist.Add(item);
            _ = ProbePageCount(item);
        }
        OnChanged(nameof(NextItem));
    }

    private static async Task ProbePageCount(PlaylistItem item)
    {
        try
        {
            if (!File.Exists(item.Path)) { item.Missing = true; return; }
            using var d = await PdfDoc.OpenAsync(item.Path);
            item.PageCount = d.PageCount;
        }
        catch { /* shown as unknown */ }
    }

    public void RemoveItem(PlaylistItem item)
    {
        if (item == _current) return; // never remove what's on air
        Playlist.Remove(item);
        OnChanged(nameof(NextItem));
    }

    public void MoveItem(PlaylistItem item, int delta)
    {
        int i = Playlist.IndexOf(item), j = i + delta;
        if (i < 0 || j < 0 || j >= Playlist.Count) return;
        Playlist.Move(i, j);
        OnChanged(nameof(NextItem));
    }

    public void LoadPlaylist(string file)
    {
        var items = PlaylistFile.Load(file);
        Playlist.Clear();
        foreach (var i in items) { Playlist.Add(i); _ = ProbePageCount(i); }
        Settings.LastPlaylistPath = file;
        Settings.Save();
        OnChanged(nameof(NextItem));
    }

    public void SavePlaylist(string file)
    {
        PlaylistFile.Save(file, Playlist);
        Settings.LastPlaylistPath = file;
        Settings.Save();
    }

    // ------------------------------------------------------------------ loading

    public async Task<bool> LoadItemAsync(PlaylistItem item, int page = 0)
    {
        int gen = ++_loadGeneration;
        if (!File.Exists(item.Path))
        {
            item.Missing = true;
            Error?.Invoke($"File not found:\n{item.Path}");
            return false;
        }
        PdfDoc newDoc;
        try
        {
            newDoc = await PdfDoc.OpenAsync(item.Path);
        }
        catch (Exception ex)
        {
            Log.Error($"Open {item.Path}", ex);
            Error?.Invoke($"Could not open PDF:\n{item.Path}\n\n{ex.Message}");
            return false;
        }
        if (gen != _loadGeneration) { newDoc.Dispose(); return false; }

        // Pre-render the first page before switching, so the output never shows an empty frame
        int startPage = Math.Clamp(page, 0, Math.Max(0, newDoc.PageCount - 1));
        await newDoc.RenderAsync(startPage, OutputPixels.w, OutputPixels.h);
        if (gen != _loadGeneration) { newDoc.Dispose(); return false; }

        FlushNotes();
        var old = _doc;
        if (_current != null) _current.IsLive = false;

        item.PageCount = newDoc.PageCount;
        item.Missing = false;
        item.IsLive = true;
        Notes = NotesStore.Load(item.Path);
        Doc = newDoc;
        CurrentItem = item;
        _page = startPage;
        _advancedSinceLoad = false;
        OnChanged(nameof(PageIndex)); OnChanged(nameof(PageLabel)); OnChanged(nameof(IsLastPage));
        OnChanged(nameof(Progress)); OnChanged(nameof(CurrentNotes)); OnChanged(nameof(PageCount));
        OnChanged(nameof(NextItem)); OnChanged(nameof(CurrentItemIndex));

        if (Settings.ResetTimerOnFileLoad) TimerReset();

        DocumentChanged?.Invoke();
        OutputChanged?.Invoke();
        Prefetch();
        old?.Dispose();
        Log.Info($"Loaded {item.Path} ({newDoc.PageCount} pages)");
        return true;
    }

    // ------------------------------------------------------------------ navigation

    private bool _advancedSinceLoad;

    public void GoTo(int index)
    {
        if (_doc == null) return;
        index = Math.Clamp(index, 0, _doc.PageCount - 1);
        if (index == _page) return;
        if (!_advancedSinceLoad && Settings.AutoStartTimerOnFirstAdvance && !TimerRunning) TimerStart();
        _advancedSinceLoad = true;
        PageIndex = index;
        OutputChanged?.Invoke();
        Prefetch();
    }

    public void Next()
    {
        if (_doc == null) return;
        // On the last slide NEXT does nothing: the show never leaves the slide or jumps to another file.
        if (_page < _doc.PageCount - 1) GoTo(_page + 1);
    }

    public void Prev() { if (_doc != null && _page > 0) GoTo(_page - 1); }
    public void First() => GoTo(0);
    public void Last() { if (_doc != null) GoTo(_doc.PageCount - 1); }

    public async Task NextFile()
    {
        var n = NextItem;
        if (n != null) await LoadItemAsync(n);
    }

    public async Task PrevFile()
    {
        int i = CurrentItemIndex;
        if (i > 0) await LoadItemAsync(Playlist[i - 1]);
    }

    public void SetBlack(bool on) { Black = on; if (on) Logo = false; OutputChanged?.Invoke(); }
    public void SetLogo(bool on) { Logo = on; if (on) Black = false; OutputChanged?.Invoke(); }
    public void ToggleBlack() => SetBlack(!_black);
    public void ToggleLogo() => SetLogo(!_logo);
    public void Clear() { Black = false; Logo = false; OutputChanged?.Invoke(); }

    private void Prefetch()
    {
        var d = _doc;
        if (d == null) return;
        var (w, h) = OutputPixels;
        for (int i = 1; i <= 2; i++)
            if (_page + i < d.PageCount) _ = d.RenderAsync(_page + i, w, h);
        if (_page > 0) _ = d.RenderAsync(_page - 1, w, h);
    }

    // ------------------------------------------------------------------ timers

    private DateTime? _runStart;
    private TimeSpan _accum;
    public bool TimerRunning => _runStart != null;
    public TimeSpan Elapsed => _accum + (_runStart.HasValue ? DateTime.UtcNow - _runStart.Value : TimeSpan.Zero);
    public TimeSpan? Remaining => (_current?.DurationMinutes ?? 0) > 0 ? TimeSpan.FromMinutes(_current!.DurationMinutes) - Elapsed : null;

    public void TimerStart() { if (_runStart == null) _runStart = DateTime.UtcNow; OnChanged(nameof(TimerRunning)); UpdateClock(); }
    public void TimerStop() { if (_runStart != null) { _accum += DateTime.UtcNow - _runStart.Value; _runStart = null; } OnChanged(nameof(TimerRunning)); UpdateClock(); }
    public void TimerReset() { _accum = TimeSpan.Zero; _runStart = null; OnChanged(nameof(TimerRunning)); UpdateClock(); }
    public void TimerToggle() { if (TimerRunning) TimerStop(); else TimerStart(); }

    public string ClockText { get; private set; } = "";
    public string ElapsedText { get; private set; } = "00:00";
    public string RemainingText { get; private set; } = "";
    public TimerState RemainingState { get; private set; }

    public void RefreshTimers() => UpdateClock();

    private void UpdateClock()
    {
        ClockText = DateTime.Now.ToString("HH:mm:ss");
        ElapsedText = Fmt(Elapsed);
        var rem = Remaining;
        RemainingText = rem.HasValue ? Fmt(rem.Value) : "no limit";
        RemainingState = rem == null ? TimerState.Normal
            : rem.Value < TimeSpan.Zero ? TimerState.Over
            : rem.Value <= TimeSpan.FromMinutes(Settings.WarnMinutes) ? TimerState.Warning
            : TimerState.Normal;
        OnChanged(nameof(ClockText)); OnChanged(nameof(ElapsedText));
        OnChanged(nameof(RemainingText)); OnChanged(nameof(RemainingState));
    }

    public static string Fmt(TimeSpan t)
    {
        var neg = t < TimeSpan.Zero;
        t = t.Duration();
        var s = t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes:00}:{t.Seconds:00}";
        return neg ? "+" + s : s; // overtime shown as +mm:ss
    }

    // ------------------------------------------------------------------ notes

    private DispatcherTimer? _notesSave;

    private void ScheduleNotesSave()
    {
        _notesSave ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _notesSave.Tick -= NotesSaveTick;
        _notesSave.Tick += NotesSaveTick;
        _notesSave.Stop();
        _notesSave.Start();
    }

    private void NotesSaveTick(object? s, EventArgs e) { _notesSave?.Stop(); FlushNotes(); }

    public void FlushNotes()
    {
        try { Notes?.Save(); } catch (Exception ex) { Log.Error("Notes save", ex); }
    }

    public int ImportNotes(string txtFile)
    {
        if (Notes == null) return 0;
        int n = Notes.ImportText(txtFile);
        FlushNotes();
        OnChanged(nameof(CurrentNotes));
        return n;
    }

    // ------------------------------------------------------------------ settings / logo

    public void ApplySettings(AppSettings s)
    {
        Settings = s;
        s.Save();
        LoadLogo();
        UpdateClock();
        OutputChanged?.Invoke();
    }

    private void LoadLogo()
    {
        LogoImage = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(Settings.LogoPath) && File.Exists(Settings.LogoPath))
            {
                var b = new BitmapImage();
                b.BeginInit();
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.UriSource = new Uri(Settings.LogoPath);
                b.EndInit();
                b.Freeze();
                LogoImage = b;
            }
        }
        catch (Exception ex) { Log.Error("Logo load", ex); }
        OnChanged(nameof(LogoImage));
    }

    // ------------------------------------------------------------------ remote (any thread)

    public void Execute(RemoteCommand cmd, int arg = 0) =>
        _ui.InvokeAsync(() => ExecuteOnUi(cmd, arg));

    public void ExecuteOnUi(RemoteCommand cmd, int arg)
    {
        try
        {
            switch (cmd)
            {
                case RemoteCommand.Next: Next(); break;
                case RemoteCommand.Prev: Prev(); break;
                case RemoteCommand.First: First(); break;
                case RemoteCommand.Last: Last(); break;
                case RemoteCommand.GoTo: if (arg > 0) GoTo(arg - 1); break;
                case RemoteCommand.NextFile: _ = NextFile(); break;
                case RemoteCommand.PrevFile: _ = PrevFile(); break;
                case RemoteCommand.LoadFile: if (arg > 0 && arg <= Playlist.Count) _ = LoadItemAsync(Playlist[arg - 1]); break;
                case RemoteCommand.Black: ToggleBlack(); break;
                case RemoteCommand.BlackOn: SetBlack(true); break;
                case RemoteCommand.BlackOff: SetBlack(false); break;
                case RemoteCommand.Logo: ToggleLogo(); break;
                case RemoteCommand.LogoOn: SetLogo(true); break;
                case RemoteCommand.LogoOff: SetLogo(false); break;
                case RemoteCommand.Clear: Clear(); break;
                case RemoteCommand.TimerStart: TimerStart(); break;
                case RemoteCommand.TimerStop: TimerStop(); break;
                case RemoteCommand.TimerReset: TimerReset(); break;
            }
        }
        catch (Exception ex) { Log.Error($"Command {cmd}", ex); }
    }

    public string StateJson()
    {
        try
        {
            return _ui.Invoke(() =>
            {
                var rem = Remaining;
                return JsonSerializer.Serialize(new
                {
                    file = _current?.Title,
                    fileIndex = CurrentItemIndex + 1,
                    files = Playlist.Count,
                    nextFile = NextItem?.Title,
                    page = _doc == null ? 0 : _page + 1,
                    pages = PageCount,
                    lastPage = IsLastPage,
                    black = _black,
                    logo = _logo,
                    timerRunning = TimerRunning,
                    elapsedSeconds = Math.Round(Elapsed.TotalSeconds),
                    remainingSeconds = rem.HasValue ? Math.Round(rem.Value.TotalSeconds) : (double?)null,
                    warning = RemainingState != TimerState.Normal
                });
            }, DispatcherPriority.Send, CancellationToken.None, TimeSpan.FromSeconds(2));
        }
        catch { return "{}"; }
    }

    // ------------------------------------------------------------------ INotifyPropertyChanged

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnChanged([CallerMemberName] string? n = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
}

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using PdfShow.Models;
using PdfShow.Services;

namespace PdfShow.Views;

public partial class PresenterWindow : Window
{
    private readonly PresentationController _ctl;
    private readonly OscServer _osc;
    private readonly HttpControlServer _http;
    private readonly MidiInput _midi = new();
    private readonly NdiOutput _ndi;
    private readonly GlobalClickerHook _hook;
    private OutputWindow? _output;
    private readonly ObservableCollection<ThumbItem> _thumbs = new();
    private int _previewGen, _thumbGen;
    private string _goToBuffer = "";
    private readonly DispatcherTimer _resizeDebounce;
    private bool _confirmedClose;

    public PresenterWindow(AppSettings settings, string[] args)
    {
        InitializeComponent();
        _ctl = new PresentationController(settings);
        DataContext = _ctl;
        ThumbList.ItemsSource = _thumbs;
        NotesBox.FontSize = settings.NotesFontSize;

        _osc = new OscServer(_ctl);
        _osc.MessageReceived += m => Dispatcher.InvokeAsync(() => StatusLast.Text = "OSC  " + m);
        _http = new HttpControlServer(_ctl);
        _ndi = new NdiOutput(_ctl);
        _hook = new GlobalClickerHook(cmd => _ctl.Execute(cmd));
        _midi.NoteOn += OnMidiNote;

        _ctl.OutputChanged += () => { RefreshPreviews(); UpdateThumbSelection(); UpdateStateVisuals(); };
        _ctl.DocumentChanged += RebuildThumbnails;
        _ctl.PropertyChanged += OnControllerChanged;
        _ctl.Error += msg => MessageBox.Show(this, msg, "PDFSHOW", MessageBoxButton.OK, MessageBoxImage.Warning);

        _resizeDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _resizeDebounce.Tick += (_, _) => { _resizeDebounce.Stop(); RefreshPreviews(); };
        CurrentHost.SizeChanged += (_, _) => { _resizeDebounce.Stop(); _resizeDebounce.Start(); };
        NextHost.SizeChanged += (_, _) => { _resizeDebounce.Stop(); _resizeDebounce.Start(); };

        PreviewKeyDown += (_, e) => HandleKey(e);
        Drop += OnDrop;
        Closing += OnClosing;
        Loaded += async (_, _) => await StartupAsync(args);

        PopulateScreens();
        UpdateStateVisuals();
    }

    // ================================================================ startup / shutdown

    private async Task StartupAsync(string[] args)
    {
        ApplyRemoteSettings();

        var pdfs = args.Where(a => a.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) && File.Exists(a)).ToList();
        var playlist = args.FirstOrDefault(a => a.EndsWith(".pdfshow", StringComparison.OrdinalIgnoreCase) && File.Exists(a));
        try
        {
            if (playlist != null) _ctl.LoadPlaylist(playlist);
            else if (pdfs.Count == 0 && File.Exists(_ctl.Settings.LastPlaylistPath)) _ctl.LoadPlaylist(_ctl.Settings.LastPlaylistPath);
        }
        catch (Exception ex) { Log.Error("Playlist restore", ex); }
        if (pdfs.Count > 0) _ctl.AddFiles(pdfs);

        if (_ctl.Settings.OpenOutputOnStart && Screens.All().Count > 1) ShowOutput(true);

        // Load the first file so the operator sees it right away (output starts on page 1)
        var first = pdfs.Count > 0 ? _ctl.Playlist.FirstOrDefault(p => p.Path == pdfs[0]) : _ctl.Playlist.FirstOrDefault(p => !p.Missing);
        if (first != null) await _ctl.LoadItemAsync(first);

        Activate();
        if (_ctl.Settings.CheckUpdatesOnStart) _ = CheckUpdatesAsync(false);
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!_confirmedClose && _output != null)
        {
            var r = MessageBox.Show(this, "Close PDFSHOW? The output screen will go off.", "PDFSHOW",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (r != MessageBoxResult.Yes) { e.Cancel = true; return; }
        }
        _confirmedClose = true;
        try
        {
            _ctl.FlushNotes();
            _ctl.Settings.NotesFontSize = NotesBox.FontSize;
            _ctl.Settings.Save();
            _hook.Dispose(); _midi.Dispose(); _osc.Dispose(); _http.Dispose(); _ndi.Dispose();
            if (_output != null) { _output.AllowClose = true; _output.Close(); }
        }
        catch (Exception ex) { Log.Error("Shutdown", ex); }
    }

    // ================================================================ remote control

    private void ApplyRemoteSettings()
    {
        var s = _ctl.Settings;
        var parts = new List<string>();

        _osc.Stop();
        if (s.OscEnabled)
        {
            try { _osc.Start(s.OscPort); parts.Add($"OSC :{s.OscPort}"); }
            catch { parts.Add($"OSC port {s.OscPort} BUSY"); }
        }

        _http.Stop();
        if (s.HttpEnabled)
        {
            try { _http.Start(s.HttpPort); parts.Add($"Web/HTTP http://{LocalIp()}:{s.HttpPort}"); }
            catch { parts.Add($"HTTP port {s.HttpPort} BUSY"); }
        }

        _midi.Close();
        if (s.MidiEnabled && !string.IsNullOrEmpty(s.MidiDevice))
            parts.Add(_midi.Open(s.MidiDevice) ? $"MIDI {s.MidiDevice}" : "MIDI device not found");

        if (s.GlobalClickerCapture) { _hook.Enable(); parts.Add("Global clicker ON"); }
        else _hook.Disable();

        StatusRemote.Text = parts.Count == 0 ? "Remote control off" : string.Join("   ·   ", parts);

        if (s.NdiEnabled && !_ndi.IsRunning) _ndi.Start();
        else if (!s.NdiEnabled && _ndi.IsRunning) _ndi.Stop();
        NdiToggle.IsChecked = _ndi.IsRunning;
        StatusNdi.Text = _ndi.Status;
    }

    private void OnMidiNote(int ch, int note, int vel)
    {
        var s = _ctl.Settings;
        if (s.MidiChannel > 0 && ch != s.MidiChannel) return;
        Dispatcher.InvokeAsync(() => StatusLast.Text = $"MIDI  ch{ch} note {note} vel {vel}");
        RemoteCommand? cmd =
            note == s.MidiNoteNext ? RemoteCommand.Next :
            note == s.MidiNotePrev ? RemoteCommand.Prev :
            note == s.MidiNoteBlack ? RemoteCommand.Black :
            note == s.MidiNoteLogo ? RemoteCommand.Logo :
            note == s.MidiNoteNextFile ? RemoteCommand.NextFile :
            note == s.MidiNotePrevFile ? RemoteCommand.PrevFile : null;
        if (cmd.HasValue) _ctl.Execute(cmd.Value);
    }

    private static string LocalIp()
    {
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    if (ua.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ua.Address))
                        return ua.Address.ToString();
            }
        }
        catch { }
        return "localhost";
    }

    // ================================================================ keyboard

    /// <summary>Shared by presenter and output windows. Works with standard presentation clickers.</summary>
    public void HandleKey(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        bool typingInBox = Keyboard.FocusedElement is TextBox;

        // Clickers send PageUp/PageDown: always navigate, even when typing notes
        if (key == Key.PageDown || key == Key.Next) { _ctl.Next(); e.Handled = true; return; }
        if (key == Key.PageUp || key == Key.Prior) { _ctl.Prev(); e.Handled = true; return; }
        if (typingInBox)
        {
            if (key == Key.Escape) { Keyboard.ClearFocus(); FocusManager.SetFocusedElement(this, this); e.Handled = true; }
            return;
        }

        if (ctrl)
        {
            switch (key)
            {
                case Key.Right: case Key.Down: _ = _ctl.NextFile(); e.Handled = true; return;
                case Key.Left: case Key.Up: _ = _ctl.PrevFile(); e.Handled = true; return;
                case Key.O: AddPdf_Click(this, new RoutedEventArgs()); e.Handled = true; return;
                case Key.S: SavePlaylist_Click(this, new RoutedEventArgs()); e.Handled = true; return;
            }
            return;
        }

        // number + Enter = go to page (like PowerPoint)
        int digit = (key >= Key.D0 && key <= Key.D9) ? key - Key.D0
                  : (key >= Key.NumPad0 && key <= Key.NumPad9) ? key - Key.NumPad0 : -1;
        if (digit >= 0 && _goToBuffer.Length < 4)
        {
            _goToBuffer += digit;
            GoToBufferText.Text = $"go to {_goToBuffer} ↵";
            e.Handled = true;
            return;
        }
        if (key == Key.Enter && _goToBuffer.Length > 0)
        {
            if (int.TryParse(_goToBuffer, out var p) && p > 0) _ctl.GoTo(p - 1);
            ClearGoTo(); e.Handled = true; return;
        }
        if (key == Key.Back && _goToBuffer.Length > 0)
        {
            _goToBuffer = _goToBuffer[..^1];
            GoToBufferText.Text = _goToBuffer.Length > 0 ? $"go to {_goToBuffer} ↵" : "";
            e.Handled = true; return;
        }

        switch (key)
        {
            case Key.Right: case Key.Down: case Key.Space: case Key.Enter: case Key.N:
                _ctl.Next(); break;
            case Key.Left: case Key.Up: case Key.Back: case Key.P:
                _ctl.Prev(); break;
            case Key.Home: _ctl.First(); break;
            case Key.End: _ctl.Last(); break;
            case Key.B: case Key.OemPeriod: _ctl.ToggleBlack(); break;   // clickers' "blank screen" button sends '.' or B
            case Key.L: case Key.W: case Key.OemComma: _ctl.ToggleLogo(); break;
            case Key.C: _ctl.Clear(); break;
            case Key.T: _ctl.TimerToggle(); break;
            case Key.F5: if (_output == null) ShowOutput(true); else _ctl.First(); break;
            case Key.Escape: ClearGoTo(); break; // never kills the output — on purpose
            default: return;
        }
        ClearGoTo();
        e.Handled = true;
    }

    private void ClearGoTo() { _goToBuffer = ""; GoToBufferText.Text = ""; }

    // ================================================================ previews

    private (int w, int h) PixelSize(FrameworkElement el)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        return ((int)(el.ActualWidth * dpi.DpiScaleX), (int)(el.ActualHeight * dpi.DpiScaleY));
    }

    private async void RefreshPreviews()
    {
        int gen = ++_previewGen;
        try
        {
            var doc = _ctl.Doc;
            EmptyHint.Visibility = doc == null ? Visibility.Visible : Visibility.Collapsed;
            if (doc == null) { CurrentImage.Source = null; NextImage.Source = null; EndCard.Visibility = Visibility.Collapsed; return; }

            int page = _ctl.PageIndex;
            var (cw, ch) = PixelSize(CurrentHost);
            var (nw, nh) = PixelSize(NextHost);

            // Use the output render when available (already cached), otherwise render for this box
            var cur = doc.TryGetCached(page, _ctl.OutputPixels.w, _ctl.OutputPixels.h) ?? await doc.RenderAsync(page, cw, ch);
            if (gen != _previewGen) return;
            CurrentImage.Source = cur;

            if (page + 1 < doc.PageCount)
            {
                EndCard.Visibility = Visibility.Collapsed;
                var nxt = await doc.RenderAsync(page + 1, nw, nh);
                if (gen != _previewGen) return;
                NextImage.Source = nxt;
            }
            else
            {
                NextImage.Source = null;
                var n = _ctl.NextItem;
                EndCardNext.Text = n != null ? $"Next file: {n.Title}\n(Ctrl+→ or “Next file”)" : "End of playlist";
                EndCard.Visibility = Visibility.Visible;
            }
        }
        catch (Exception ex) { Log.Error("Preview refresh", ex); }
    }

    private void UpdateStateVisuals()
    {
        BlackBtn.IsChecked = _ctl.Black;
        LogoBtn.IsChecked = _ctl.Logo;
        StateBadge.Background = (Brush)FindResource(_ctl.Black || _ctl.Logo ? "Warn" : "Live");
        CurrentHost.BorderBrush = StateBadge.Background;
        if (_ctl.Black || _ctl.Logo)
        {
            CurrentOverlayText.Text = _ctl.Black ? "OUTPUT: BLACK" : (_ctl.LogoImage == null ? "OUTPUT: LOGO (no logo set → black)" : "OUTPUT: LOGO");
            CurrentOverlay.Visibility = Visibility.Visible;
        }
        else CurrentOverlay.Visibility = Visibility.Collapsed;
        TimerBtn.Content = _ctl.TimerRunning ? "⏸ Pause" : "▶ Start";
    }

    private void OnControllerChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PresentationController.RemainingState):
                RemainingText.Foreground = _ctl.RemainingState switch
                {
                    TimerState.Over => (Brush)FindResource("Live"),
                    TimerState.Warning => (Brush)FindResource("Warn"),
                    _ => (Brush)FindResource("Fg")
                };
                break;
            case nameof(PresentationController.TimerRunning):
                TimerBtn.Content = _ctl.TimerRunning ? "⏸ Pause" : "▶ Start";
                break;
            case nameof(PresentationController.NextItem):
                if (_ctl.IsLastPage) RefreshPreviews();
                break;
            case nameof(PresentationController.CurrentNotes):
                if (_ctl.PageIndex < _thumbs.Count) _thumbs[_ctl.PageIndex].HasNotes = !string.IsNullOrWhiteSpace(_ctl.CurrentNotes);
                break;
        }
    }

    // ================================================================ thumbnails

    private async void RebuildThumbnails()
    {
        int gen = ++_thumbGen;
        _thumbs.Clear();
        var doc = _ctl.Doc;
        if (doc == null) return;
        for (int i = 0; i < doc.PageCount; i++)
            _thumbs.Add(new ThumbItem { Index = i, IsCurrent = i == _ctl.PageIndex, HasNotes = !string.IsNullOrWhiteSpace(_ctl.Notes?.Get(i + 1)) });
        UpdateThumbSelection();

        // render lazily, one at a time, starting near the current page
        var order = Enumerable.Range(0, doc.PageCount).OrderBy(i => Math.Abs(i - _ctl.PageIndex)).ToList();
        foreach (var i in order)
        {
            if (gen != _thumbGen) return;
            var img = await doc.RenderAsync(i, 360, 210, cache: false);
            if (gen != _thumbGen) return;
            if (i < _thumbs.Count) _thumbs[i].Image = img;
            await Task.Delay(1); // let the UI breathe
        }
    }

    private void UpdateThumbSelection()
    {
        foreach (var t in _thumbs) t.IsCurrent = t.Index == _ctl.PageIndex;
        if (_ctl.PageIndex < _thumbs.Count) ThumbList.ScrollIntoView(_thumbs[_ctl.PageIndex]);
    }

    private void ThumbList_Click(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && ItemsControl.ContainerFromElement(ThumbList, d) is ListBoxItem li && li.DataContext is ThumbItem t)
            _ctl.GoTo(t.Index);
    }

    // ================================================================ output

    private void PopulateScreens()
    {
        var screens = Screens.All();
        ScreenCombo.ItemsSource = screens;
        var target = Screens.Resolve(_ctl.Settings.OutputDevice) ?? screens.FirstOrDefault();
        ScreenCombo.SelectedItem = screens.FirstOrDefault(s => s.DeviceName == target?.DeviceName);
    }

    private void ShowOutput(bool on)
    {
        if (on)
        {
            if (ScreenCombo.SelectedItem is not ScreenInfo s) { PopulateScreens(); s = (ScreenCombo.SelectedItem as ScreenInfo)!; }
            if (s == null) return;
            if (s.IsPrimary && Screens.All().Count > 1)
            {
                var r = MessageBox.Show(this, "The selected output is the primary screen (where this window is). Continue?",
                    "PDFSHOW", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (r != MessageBoxResult.Yes) { OutputToggle.IsChecked = false; return; }
            }
            if (_output == null)
            {
                _output = new OutputWindow(_ctl, s, HandleKey) { Owner = null };
                _output.Show();
            }
            else _output.MoveTo(s);
            _ctl.Settings.OutputDevice = s.DeviceName;
            _ctl.Settings.Save();
            Activate(); // keep keyboard focus on the presenter
        }
        else if (_output != null)
        {
            _output.AllowClose = true;
            _output.Close();
            _output = null;
        }
        OutputToggle.IsChecked = _output != null;
        OutputToggle.Content = _output != null ? "Output ON" : "Output OFF";
    }

    private void OutputToggle_Click(object sender, RoutedEventArgs e) => ShowOutput(OutputToggle.IsChecked == true);

    private void ScreenCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_output != null && ScreenCombo.SelectedItem is ScreenInfo s && s.DeviceName != _output.Screen.DeviceName) ShowOutput(true);
    }

    private void RefreshScreens_Click(object sender, RoutedEventArgs e) => PopulateScreens();
    private void Identify_Click(object sender, RoutedEventArgs e) => _output?.Identify();

    private void NdiToggle_Click(object sender, RoutedEventArgs e)
    {
        if (NdiToggle.IsChecked == true)
        {
            if (!_ndi.Start()) MessageBox.Show(this, _ndi.Status, "NDI", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        else _ndi.Stop();
        _ctl.Settings.NdiEnabled = _ndi.IsRunning;
        _ctl.Settings.Save();
        NdiToggle.IsChecked = _ndi.IsRunning;
        StatusNdi.Text = _ndi.Status;
    }

    // ================================================================ buttons

    private void Next_Click(object sender, RoutedEventArgs e) => _ctl.Next();
    private void Prev_Click(object sender, RoutedEventArgs e) => _ctl.Prev();
    private void Black_Click(object sender, RoutedEventArgs e) => _ctl.ToggleBlack();
    private void Logo_Click(object sender, RoutedEventArgs e) => _ctl.ToggleLogo();
    private async void NextFile_Click(object sender, RoutedEventArgs e) => await _ctl.NextFile();
    private async void PrevFile_Click(object sender, RoutedEventArgs e) => await _ctl.PrevFile();
    private void TimerToggle_Click(object sender, RoutedEventArgs e) => _ctl.TimerToggle();
    private void TimerReset_Click(object sender, RoutedEventArgs e) => _ctl.TimerReset();

    private void AddPdf_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "PDF files (*.pdf)|*.pdf", Multiselect = true, Title = "Add PDFs" };
        if (dlg.ShowDialog(this) != true) return;
        bool wasEmpty = _ctl.Doc == null;
        int insertAt = PlaylistBox.SelectedIndex >= 0 ? PlaylistBox.SelectedIndex + 1 : -1;
        _ctl.AddFiles(dlg.FileNames, insertAt);
        if (wasEmpty) _ = LoadFirstAvailable();
    }

    private async Task LoadFirstAvailable()
    {
        var first = _ctl.Playlist.FirstOrDefault(p => !p.Missing);
        if (first != null) await _ctl.LoadItemAsync(first);
    }

    private void OpenPlaylist_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "PDFSHOW playlist (*.pdfshow)|*.pdfshow", Title = "Open playlist" };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            _ctl.LoadPlaylist(dlg.FileName);
            var missing = _ctl.Playlist.Count(p => p.Missing);
            if (missing > 0) MessageBox.Show(this, $"{missing} file(s) in this playlist were not found.", "PDFSHOW", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex) { MessageBox.Show(this, "Could not open playlist:\n" + ex.Message, "PDFSHOW"); }
    }

    private void SavePlaylist_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog { Filter = "PDFSHOW playlist (*.pdfshow)|*.pdfshow", FileName = "Event.pdfshow", Title = "Save playlist" };
        if (File.Exists(_ctl.Settings.LastPlaylistPath))
        {
            dlg.InitialDirectory = Path.GetDirectoryName(_ctl.Settings.LastPlaylistPath);
            dlg.FileName = Path.GetFileName(_ctl.Settings.LastPlaylistPath);
        }
        if (dlg.ShowDialog(this) != true) return;
        try { _ctl.SavePlaylist(dlg.FileName); }
        catch (Exception ex) { MessageBox.Show(this, "Could not save playlist:\n" + ex.Message, "PDFSHOW"); }
    }

    private void RemoveItem_Click(object sender, RoutedEventArgs e)
    {
        if (PlaylistBox.SelectedItem is PlaylistItem it)
        {
            if (it.IsLive) { MessageBox.Show(this, "This file is on air. Load another one first.", "PDFSHOW"); return; }
            _ctl.RemoveItem(it);
        }
    }

    private void MoveUp_Click(object sender, RoutedEventArgs e) { if (PlaylistBox.SelectedItem is PlaylistItem it) _ctl.MoveItem(it, -1); }
    private void MoveDown_Click(object sender, RoutedEventArgs e) { if (PlaylistBox.SelectedItem is PlaylistItem it) _ctl.MoveItem(it, +1); }

    private async void PlaylistBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (PlaylistBox.SelectedItem is PlaylistItem it) await _ctl.LoadItemAsync(it);
    }

    private async void LoadSelected_Click(object sender, RoutedEventArgs e)
    {
        if (PlaylistBox.SelectedItem is PlaylistItem it) await _ctl.LoadItemAsync(it);
    }

    private void PlaylistBox_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        DurationBox.Text = PlaylistBox.SelectedItem is PlaylistItem it ? it.DurationMinutes.ToString() : "";

    private void DurationBox_Commit(object sender, RoutedEventArgs e)
    {
        if (PlaylistBox.SelectedItem is PlaylistItem it && int.TryParse(DurationBox.Text.Trim(), out var m))
        {
            it.DurationMinutes = m;
            _ctl.RefreshTimers();
        }
    }

    private void DurationBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { DurationBox_Commit(sender, e); Keyboard.ClearFocus(); e.Handled = true; }
    }

    // notes
    private void NotesSmaller_Click(object sender, RoutedEventArgs e) => NotesBox.FontSize = Math.Max(10, NotesBox.FontSize - 2);
    private void NotesBigger_Click(object sender, RoutedEventArgs e) => NotesBox.FontSize = Math.Min(60, NotesBox.FontSize + 2);

    private void EditNotes_Click(object sender, RoutedEventArgs e)
    {
        bool edit = EditNotesToggle.IsChecked == true;
        NotesBox.IsReadOnly = !edit;
        NotesBox.Background = edit ? (Brush)FindResource("Panel2") : Brushes.Transparent;
        if (edit) { NotesBox.Focus(); NotesBox.CaretIndex = NotesBox.Text.Length; }
        else { Keyboard.ClearFocus(); _ctl.FlushNotes(); }
    }

    private void ImportNotes_Click(object sender, RoutedEventArgs e)
    {
        if (_ctl.Doc == null) return;
        var dlg = new OpenFileDialog { Filter = "Text (*.txt;*.md)|*.txt;*.md|All files|*.*", Title = "Import notes" };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            int n = _ctl.ImportNotes(dlg.FileName);
            foreach (var t in _thumbs) t.HasNotes = !string.IsNullOrWhiteSpace(_ctl.Notes?.Get(t.Index + 1));
            MessageBox.Show(this, $"Imported notes for {n} page(s).", "PDFSHOW");
        }
        catch (Exception ex) { MessageBox.Show(this, "Import failed:\n" + ex.Message, "PDFSHOW"); }
    }

    // drag & drop
    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        var pl = files.FirstOrDefault(f => f.EndsWith(".pdfshow", StringComparison.OrdinalIgnoreCase));
        if (pl != null) { _ctl.LoadPlaylist(pl); return; }
        bool wasEmpty = _ctl.Doc == null;
        _ctl.AddFiles(files.OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase));
        if (wasEmpty) await LoadFirstAvailable();
    }

    // settings / help
    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var w = new SettingsWindow(_ctl.Settings.Clone()) { Owner = this };
        w.CheckUpdatesRequested += () => _ = CheckUpdatesAsync(true);
        if (w.ShowDialog() == true)
        {
            _ctl.ApplySettings(w.Result);
            if (_ndi.IsRunning) { _ndi.Stop(); }
            ApplyRemoteSettings();
            UpdateStateVisuals();
        }
    }

    private void Help_Click(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(this,
            "NEXT: → ↓ Space Enter N PageDown (clicker)\n" +
            "PREV: ← ↑ Backspace P PageUp (clicker)\n" +
            "Go to page: type the number + Enter\n" +
            "First / last: Home / End\n" +
            "Black: B or .      Logo: L or ,      Clear: C\n" +
            "Next / prev file: Ctrl+→ / Ctrl+←\n" +
            "Timer start/pause: T\n" +
            "Output on: F5      Esc never closes the output\n\n" +
            "OSC (UDP): /pdfshow/next, /prev, /goto 5, /file/next, /file/load 2, /black, /black 1, /logo, /clear, /timer/start\n" +
            "HTTP: /api/next, /api/goto/5, /api/state … and a web remote at http://<this-pc>:<port>/",
            "PDFSHOW shortcuts", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private async Task CheckUpdatesAsync(bool manual)
    {
        var info = await UpdateChecker.CheckAsync();
        if (info == null)
        {
            if (manual) MessageBox.Show(this, $"You have the latest version ({UpdateChecker.CurrentVersion.ToString(3)}).", "PDFSHOW");
            return;
        }
        // Never interrupt a running show with a dialog: only ask when the output is off or on manual check
        if (!manual && _output != null) { StatusLast.Text = $"Update available: {info.Tag} (Settings → Check for updates)"; return; }
        var r = MessageBox.Show(this, $"PDFSHOW {info.Tag} is available (you have {UpdateChecker.CurrentVersion.ToString(3)}).\n\nDownload and install now?",
            "Update available", MessageBoxButton.YesNo, MessageBoxImage.Information);
        if (r != MessageBoxResult.Yes) return;
        try
        {
            StatusLast.Text = "Downloading update…";
            if (await UpdateChecker.DownloadAndRunAsync(info, new Progress<double>(p => StatusLast.Text = $"Downloading update… {p:P0}")))
            {
                _confirmedClose = true;
                Close();
            }
        }
        catch (Exception ex) { MessageBox.Show(this, "Update failed:\n" + ex.Message, "PDFSHOW"); }
    }
}

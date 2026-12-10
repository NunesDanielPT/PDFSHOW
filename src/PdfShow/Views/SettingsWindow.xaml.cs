using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using PdfShow.Models;
using PdfShow.Services;

namespace PdfShow.Views;

public partial class SettingsWindow : Window
{
    public AppSettings Result { get; }
    public event Action? CheckUpdatesRequested;

    public SettingsWindow(AppSettings s)
    {
        InitializeComponent();
        Result = s;

        OpenOutputOnStart.IsChecked = s.OpenOutputOnStart;
        FadeMs.Text = s.FadeMs.ToString();
        LogoPath.Text = s.LogoPath;

        ResetTimerOnFileLoad.IsChecked = s.ResetTimerOnFileLoad;
        AutoStartTimer.IsChecked = s.AutoStartTimerOnFirstAdvance;
        WarnMinutes.Text = s.WarnMinutes.ToString();
        DefaultDuration.Text = s.DefaultDurationMinutes.ToString();

        NextAtEnd.IsChecked = s.NextAtEndGoesToNextFile;
        GlobalClicker.IsChecked = s.GlobalClickerCapture;

        OscEnabled.IsChecked = s.OscEnabled; OscPort.Text = s.OscPort.ToString();
        HttpEnabled.IsChecked = s.HttpEnabled; HttpPort.Text = s.HttpPort.ToString();

        MidiEnabled.IsChecked = s.MidiEnabled;
        LoadMidiDevices(s.MidiDevice);
        MidiChannel.Text = s.MidiChannel.ToString();
        NoteNext.Text = s.MidiNoteNext.ToString();
        NotePrev.Text = s.MidiNotePrev.ToString();
        NoteBlack.Text = s.MidiNoteBlack.ToString();
        NoteLogo.Text = s.MidiNoteLogo.ToString();
        NoteNextFile.Text = s.MidiNoteNextFile.ToString();
        NotePrevFile.Text = s.MidiNotePrevFile.ToString();

        NdiEnabled.IsChecked = s.NdiEnabled;
        NdiName.Text = s.NdiName;
        NdiWidth.Text = s.NdiWidth.ToString();
        NdiHeight.Text = s.NdiHeight.ToString();

        CheckUpdates.IsChecked = s.CheckUpdatesOnStart;
        VersionText.Text = $"PDFSHOW {UpdateChecker.CurrentVersion.ToString(3)}";
    }

    private void LoadMidiDevices(string selected)
    {
        var devs = MidiInput.Devices();
        if (!string.IsNullOrEmpty(selected) && !devs.Contains(selected)) devs.Insert(0, selected);
        MidiDevice.ItemsSource = devs;
        MidiDevice.SelectedItem = devs.Contains(selected) ? selected : devs.FirstOrDefault();
    }

    private static int Int(TextBox tb, int fallback, int min, int max) =>
        int.TryParse(tb.Text.Trim(), out var v) ? Math.Clamp(v, min, max) : fallback;

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var s = Result;
        s.OpenOutputOnStart = OpenOutputOnStart.IsChecked == true;
        s.FadeMs = Int(FadeMs, s.FadeMs, 0, 3000);
        s.LogoPath = LogoPath.Text.Trim();

        s.ResetTimerOnFileLoad = ResetTimerOnFileLoad.IsChecked == true;
        s.AutoStartTimerOnFirstAdvance = AutoStartTimer.IsChecked == true;
        s.WarnMinutes = Int(WarnMinutes, s.WarnMinutes, 0, 120);
        s.DefaultDurationMinutes = Int(DefaultDuration, s.DefaultDurationMinutes, 0, 600);

        s.NextAtEndGoesToNextFile = NextAtEnd.IsChecked == true;
        s.GlobalClickerCapture = GlobalClicker.IsChecked == true;

        s.OscEnabled = OscEnabled.IsChecked == true; s.OscPort = Int(OscPort, s.OscPort, 1, 65535);
        s.HttpEnabled = HttpEnabled.IsChecked == true; s.HttpPort = Int(HttpPort, s.HttpPort, 1, 65535);
        if (s.OscEnabled && s.HttpEnabled && s.OscPort == s.HttpPort)
        {
            MessageBox.Show(this, "OSC and HTTP can't use the same port number.", "PDFSHOW");
            return;
        }

        s.MidiEnabled = MidiEnabled.IsChecked == true;
        s.MidiDevice = MidiDevice.SelectedItem as string ?? "";
        s.MidiChannel = Int(MidiChannel, 0, 0, 16);
        s.MidiNoteNext = Int(NoteNext, s.MidiNoteNext, 0, 127);
        s.MidiNotePrev = Int(NotePrev, s.MidiNotePrev, 0, 127);
        s.MidiNoteBlack = Int(NoteBlack, s.MidiNoteBlack, 0, 127);
        s.MidiNoteLogo = Int(NoteLogo, s.MidiNoteLogo, 0, 127);
        s.MidiNoteNextFile = Int(NoteNextFile, s.MidiNoteNextFile, 0, 127);
        s.MidiNotePrevFile = Int(NotePrevFile, s.MidiNotePrevFile, 0, 127);

        s.NdiEnabled = NdiEnabled.IsChecked == true;
        s.NdiName = string.IsNullOrWhiteSpace(NdiName.Text) ? "PDFSHOW" : NdiName.Text.Trim();
        s.NdiWidth = Int(NdiWidth, s.NdiWidth, 320, 7680);
        s.NdiHeight = Int(NdiHeight, s.NdiHeight, 240, 4320);

        s.CheckUpdatesOnStart = CheckUpdates.IsChecked == true;
        DialogResult = true;
    }

    private void BrowseLogo_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "Images (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp", Title = "Logo image" };
        if (dlg.ShowDialog(this) == true) LogoPath.Text = dlg.FileName;
    }

    private void ClearLogo_Click(object sender, RoutedEventArgs e) => LogoPath.Text = "";
    private void RefreshMidi_Click(object sender, RoutedEventArgs e) => LoadMidiDevices(MidiDevice.SelectedItem as string ?? "");
    private void CheckUpdates_Click(object sender, RoutedEventArgs e) => CheckUpdatesRequested?.Invoke();

    private void OpenLogs_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(Log.LogFolder);
        Process.Start(new ProcessStartInfo(Log.LogFolder) { UseShellExecute = true });
    }

    private void RepoLink_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo(UpdateChecker.RepoUrl) { UseShellExecute = true });
}

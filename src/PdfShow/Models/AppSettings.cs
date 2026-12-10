using System.Text.Json;
using System.Text.Json.Serialization;

namespace PdfShow.Models;

/// <summary>All user settings, persisted as JSON in %AppData%\PDFSHOW\settings.json.</summary>
public sealed class AppSettings
{
    // Output
    public string OutputDevice { get; set; } = "";          // e.g. \\.\DISPLAY2 (empty = first non-primary screen)
    public bool OpenOutputOnStart { get; set; } = true;
    public int FadeMs { get; set; } = 0;                    // 0 = cut
    public string LogoPath { get; set; } = "";

    // Timer
    public bool ResetTimerOnFileLoad { get; set; } = true;
    public bool AutoStartTimerOnFirstAdvance { get; set; } = true;
    public int WarnMinutes { get; set; } = 2;
    public int DefaultDurationMinutes { get; set; } = 0;    // 0 = no countdown

    // Navigation
    public bool NextAtEndGoesToNextFile { get; set; } = false;
    public bool GlobalClickerCapture { get; set; } = false; // PageUp/PageDown even when PDFSHOW is not focused

    // Remote control
    public bool OscEnabled { get; set; } = true;
    public int OscPort { get; set; } = 8000;
    public bool HttpEnabled { get; set; } = true;
    public int HttpPort { get; set; } = 8090;
    public bool MidiEnabled { get; set; } = false;
    public string MidiDevice { get; set; } = "";
    public int MidiChannel { get; set; } = 0;               // 0 = omni, 1-16
    public int MidiNoteNext { get; set; } = 60;
    public int MidiNotePrev { get; set; } = 59;
    public int MidiNoteBlack { get; set; } = 61;
    public int MidiNoteLogo { get; set; } = 62;
    public int MidiNoteNextFile { get; set; } = 64;
    public int MidiNotePrevFile { get; set; } = 63;

    // NDI
    public bool NdiEnabled { get; set; } = false;
    public string NdiName { get; set; } = "PDFSHOW";
    public int NdiWidth { get; set; } = 1920;
    public int NdiHeight { get; set; } = 1080;

    // Presenter
    public double NotesFontSize { get; set; } = 22;
    public string LastPlaylistPath { get; set; } = "";
    public bool CheckUpdatesOnStart { get; set; } = true;

    [JsonIgnore]
    public static string Folder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PDFSHOW");

    [JsonIgnore]
    private static string FilePath => Path.Combine(Folder, "settings.json");

    internal static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), JsonOpts) ?? new AppSettings();
        }
        catch (Exception ex) { Log.Error("Settings load failed", ex); }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOpts));
            File.Move(tmp, FilePath, true);
        }
        catch (Exception ex) { Log.Error("Settings save failed", ex); }
    }

    public AppSettings Clone() =>
        JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(this, JsonOpts), JsonOpts)!;
}

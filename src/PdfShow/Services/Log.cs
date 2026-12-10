namespace PdfShow;

/// <summary>Tiny file logger: %AppData%\PDFSHOW\logs\pdfshow-YYYYMMDD.log. Never throws.</summary>
public static class Log
{
    private static readonly object Gate = new();

    private static string FilePath => Path.Combine(Models.AppSettings.Folder, "logs", $"pdfshow-{DateTime.Now:yyyyMMdd}.log");

    public static string LogFolder => Path.Combine(Models.AppSettings.Folder, "logs");

    public static void Info(string msg) => Write("INFO", msg);
    public static void Warn(string msg) => Write("WARN", msg);
    public static void Error(string msg, Exception? ex = null) => Write("ERROR", ex == null ? msg : $"{msg}: {ex}");

    private static void Write(string level, string msg)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(LogFolder);
                File.AppendAllText(FilePath, $"{DateTime.Now:HH:mm:ss.fff} [{level}] {msg}{Environment.NewLine}");
            }
        }
        catch { /* logging must never crash the show */ }
    }
}

namespace PdfShow.Services;

/// <summary>Commands any remote source (keyboard hook, OSC, HTTP, MIDI) can send.</summary>
public enum RemoteCommand
{
    Next, Prev, First, Last, GoTo,
    NextFile, PrevFile, LoadFile,
    Black, BlackOn, BlackOff,
    Logo, LogoOn, LogoOff,
    Clear,
    TimerStart, TimerStop, TimerReset
}

/// <summary>Implemented by the presentation controller. Calls may arrive on any thread.</summary>
public interface IRemoteTarget
{
    /// <param name="arg">1-based page / file number for GoTo and LoadFile.</param>
    void Execute(RemoteCommand cmd, int arg = 0);

    /// <summary>Snapshot of the state as JSON (for Companion feedback / web remote).</summary>
    string StateJson();
}

public static class RemoteCommandParser
{
    /// <summary>Maps a path like "next", "file/next", "goto", "black/on" to a command.</summary>
    public static bool TryParse(string path, out RemoteCommand cmd)
    {
        var p = path.Trim('/').ToLowerInvariant();
        if (p.StartsWith("pdfshow/")) p = p["pdfshow/".Length..];
        if (p.StartsWith("api/")) p = p["api/".Length..];
        cmd = p switch
        {
            "next" or "go" => RemoteCommand.Next,
            "prev" or "previous" or "back" => RemoteCommand.Prev,
            "first" => RemoteCommand.First,
            "last" => RemoteCommand.Last,
            "goto" or "page" => RemoteCommand.GoTo,
            "file/next" or "nextfile" => RemoteCommand.NextFile,
            "file/prev" or "prevfile" => RemoteCommand.PrevFile,
            "file/load" or "file" or "load" => RemoteCommand.LoadFile,
            "black" or "black/toggle" => RemoteCommand.Black,
            "black/on" => RemoteCommand.BlackOn,
            "black/off" => RemoteCommand.BlackOff,
            "logo" or "logo/toggle" => RemoteCommand.Logo,
            "logo/on" => RemoteCommand.LogoOn,
            "logo/off" => RemoteCommand.LogoOff,
            "clear" => RemoteCommand.Clear,
            "timer/start" => RemoteCommand.TimerStart,
            "timer/stop" or "timer/pause" => RemoteCommand.TimerStop,
            "timer/reset" => RemoteCommand.TimerReset,
            _ => (RemoteCommand)(-1)
        };
        return (int)cmd >= 0;
    }
}

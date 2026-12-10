<p align="center"><img src="logo.png" width="128" alt="PDFSHOW"></p>

# PDFSHOW

**PDF presentation player with a real presenter view, built for live events.** Part of **ShowKit**.

Clients often send PDFs instead of PowerPoint files, and a PDF viewer gives the operator no presenter view: you can't see what comes next or how much is left. PDFSHOW works like PowerPoint's presenter view, but for PDFs:

- **Output screen** (projector / LED / switcher input): the current page, fullscreen, nothing else.
- **Presenter screen** (laptop): current slide, **next slide**, page X / Y, progress bar, **notes**, elapsed and remaining time, clock, thumbnails, and the event playlist.

## Features

| | |
|---|---|
| **Presenter view** | Current + next slide, NEXT on the last slide does nothing (the show never ends by itself), "LAST SLIDE → next file" warning, page X / Y, progress, thumbnails strip, clock |
| **Notes per page** | PDFs carry no speaker notes, so PDFSHOW stores them in `deck.pdf.notes.json` next to the PDF (or in `%AppData%\PDFSHOW\notes` when the folder is read-only). Import from a `.txt` with `--- 3` / `## Slide 3` separators |
| **Playlist** | Several PDFs (one per speaker), slot time per file, save/load as `.pdfshow`, drag & drop, change files without the desktop ever showing |
| **Timers** | Elapsed, countdown per speaker slot (orange near the end, red overtime), auto-start on the first slide change |
| **Black / Logo** | One key to black the screen or show the client's logo, with optional fade |
| **Remote control** | Presentation clickers (PageUp/PageDown, `.`/B), optional global clicker capture, **OSC**, **HTTP** for Bitfocus Companion, a phone **web remote**, **MIDI** notes |
| **NDI output** | Sends the output as an NDI source (needs the NDI Runtime / NDI Tools) |
| **Stability** | Never closes the output on Esc, asks before quitting, logs everything to `%AppData%\PDFSHOW\logs`, re-fits the output when a projector is re-plugged |
| **Updates** | Checks GitHub Releases and installs new versions (never pops up while the output is on) |

PDF rendering uses the Windows built-in PDF engine (`Windows.Data.Pdf`), so there are no extra native DLLs to ship.

## Keyboard

| Action | Keys |
|---|---|
| Next | → ↓ Space Enter N **PageDown** |
| Previous | ← ↑ Backspace P **PageUp** |
| Go to page | type the number, then Enter |
| First / last | Home / End |
| Black / Logo / Clear | B or `.` / L or `,` / C |
| Next / previous file | Ctrl+→ / Ctrl+← |
| Timer start/pause | T |
| Output on | F5 |

## Remote control

**OSC** (UDP, default port 8000) — the `/pdfshow` prefix is optional:

```
/pdfshow/next            /pdfshow/prev            /pdfshow/first   /pdfshow/last
/pdfshow/goto 5          /pdfshow/file/next       /pdfshow/file/prev
/pdfshow/file/load 2     /pdfshow/black  (toggle)  /pdfshow/black 1|0
/pdfshow/logo (toggle)   /pdfshow/logo 1|0        /pdfshow/clear
/pdfshow/timer/start     /pdfshow/timer/stop      /pdfshow/timer/reset
```

For momentary buttons that send `1` on press and `0` on release, only the press triggers navigation.

**HTTP** (default port 8090), GET or POST — for the Companion *Generic HTTP* module:

```
/api/next  /api/prev  /api/goto/5  /api/file/next  /api/file/load/2
/api/black  /api/black/on  /api/logo/off  /api/clear  /api/timer/start
/api/state   → JSON: file, page, pages, black, logo, elapsedSeconds, remainingSeconds …
```

Open `http://<presenter-pc-ip>:8090/` on a phone or tablet for a web remote.

**MIDI**: note-on messages, mapping set in Settings (default: 60 next, 59 prev, 61 black, 62 logo, 63 prev file, 64 next file).

## Build

Requirements: Windows 10/11, .NET 8 SDK.

```
dotnet build src/PdfShow/PdfShow.csproj -c Release
```

Releases: push a tag like `v0.1.0`. GitHub Actions builds a self-contained app, packages it with Inno Setup (`PDFSHOW-Setup-0.1.0.exe`) and attaches it to the release, which is where the in-app updater looks.

## Credits

Made by **Daniel Nunes** · [github.com/NunesDanielPT](https://github.com/NunesDanielPT)

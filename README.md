# Spotify Live Lyrics Overlay, version 3(internally developed)

A background Windows program that shows synced Spotify lyrics as plain text over your wallpaper.
It starts with Windows, watches Spotify on its own, remembers where you put the lyrics and how they look,
and never needs a terminal.

## 1. Build and install (one time)

This source package does not contain a compiled program: it has to be built on Windows. You already have the .NET SDK.

1. Unzip this package, open the folder, and double-click **`build-release.cmd`**
   (or run `.\build-release.ps1` in PowerShell).
   It runs the self-test, then builds `release\SpotifyLyricsOverlay\SpotifyLyricsOverlay.exe` and a release zip.
   Add `-SelfContained` if you want an exe that needs no .NET runtime installed (much larger).
2. Run **`install.ps1`** from `release\SpotifyLyricsOverlay` (right-click, Run with PowerShell).
   It copies the program to `%LOCALAPPDATA%\Programs\SpotifyLyricsOverlay`, adds a Start menu shortcut and starts it.
3. In **Settings, General**, turn on **Start with Windows**.

To remove everything later, run `uninstall.ps1` (add `-RemoveSettings` to delete your settings too).

## 2. Everyday use

You do not launch anything. After sign-in the program sits in the tray (near the clock). Open Spotify, press play:
the lyrics fade in where you left them. Pause: they fade out. Resume: they return. Skip: the new lyrics load.

Right-click the tray icon for: Show lyrics, Hide lyrics, Lock position, Unlock position, Settings, Restart application, Exit application.
Double-click it, or start the program again from the Start menu, to open Settings. Closing Settings never stops the program;
only **Exit application** does.

## 3. Moving the lyrics

1. Unlock: tray menu, Settings, Position, or **Ctrl+Alt+L**. Sample lyrics appear inside a faint outline and float above your windows.
2. Drag them anywhere, including another monitor.
3. Lock again (same ways). The position is saved to disk straight away and restored after every restart.

While locked the lyrics ignore the mouse, never take focus, and sit behind your apps.
*Restore last saved position* (Settings, Position) undoes drags made during an unlock session.

## 4. Settings (all saved automatically, applied immediately)

| Page | What it controls |
|---|---|
| General | Start with Windows; also start when Spotify is detected; auto-show lyrics; minimize Settings to tray; reset everything |
| Position | Lock / unlock; monitor; exact horizontal and vertical position (px); Right / Left / Centre; restore last saved position; window layer |
| Layout | Width (px) and Height (px), independent; visible lines (1 to 5); line spacing; horizontal and vertical alignment |
| Typography | Font family, weight, size (14 to 48), colour; text, shadow, previous-line and upcoming-line opacity |
| Animations | Fade-in, fade-out and line-transition durations. Word highlighting is shown disabled (see Limits) |
| Playback | Spotify connection, current song, lyrics status; automatic visibility; paused behaviour; sync offset |

The **live preview** at the bottom uses the same renderer as the real overlay.

Width is how far a line runs before it wraps. Height is the room for previous / current / upcoming lines; if it is short, outer
lines are dropped and wrapping is limited, so text never leaves the area. Sizes are in pixels at 100% display zoom and scale with it.

## 5. Keyboard shortcuts (work from anywhere)

| Shortcut | Action |
|---|---|
| Ctrl+Alt+L | Lock / unlock position |
| Ctrl+Alt+H | Show / hide lyrics |
| Ctrl+Alt+T | Test mode (sample lyrics) |
| Ctrl+Alt+S | Open Settings |
| Ctrl+Alt+. and Ctrl+Alt+, | Lyrics earlier / later by 100 ms |

The old console key controls are gone because there is no console any more; the tray menu, Settings and these shortcuts replace them.

## 6. How automatic startup works

* **No terminal.** The program is built as a Windows GUI application. It has no console window and is not a child of
  any terminal, so closing Command Prompt or PowerShell cannot affect it.
* **Start with Windows** writes one value, `SpotifyLyricsOverlay`, under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`
  (the standard per-user mechanism, no administrator rights). Windows runs it at sign-in with `--startup`, which starts
  quietly in the tray. Turning the option off deletes that value. If you move the program, it re-registers itself.
* **Spotify watching** is event-driven (Windows media-session events), so it uses almost no CPU while idle.
* **Also start when Spotify is detected** adds a per-user scheduled task, "SpotifyLyricsOverlay Launcher", that runs
  `SpotifyLyricsOverlay.exe --if-spotify` once a minute while you are signed in. That run exits immediately unless Spotify is
  running and the program is not. It exists because a program that is not running cannot notice Spotify starting.
  If you choose **Exit** while Spotify is open, it stays off until Spotify is restarted, instead of coming back after a minute.
* **No duplicates.** A second launch signals the running copy to open Settings and exits.

## 7. Where things are stored

`%LOCALAPPDATA%\SpotifyLyricsOverlay\`: `settings.json` (+ `settings.json.bak`), `logs\app.log`, `cache\` (lyrics already fetched).

Settings are written atomically (temp file, flushed, swapped in), so a crash or shutdown cannot leave a half-written file.
Each value is validated on load. If the file is damaged it is kept as `settings.corrupt-<time>.json`, the last good backup is used,
and a tray notice tells you. Defaults are only ever used when nothing valid exists, and Reset only happens when you ask.

## 8. Limits and decisions

* **Word highlighting is not available**: the lyrics source (LRCLIB) has timing per line, not per word.
* **Layer mode defaults to "Bottom"** (over the wallpaper, behind apps). "Auto" attaches to the desktop layer, which did not
  draw on at least one Windows 11 build; it is still selectable in Settings, Position, Window layer.
* Unlocking floats the lyrics above your windows (the desktop layer cannot receive mouse input); locking returns them.
* If Windows Explorer restarts, restart this program from the tray.
* Lyrics come from LRCLIB and are cached locally for personal use only.

## 9. What was and was not tested

**Verified automatically (110 checks, `dotnet run --project tests/CoreSelfTest`)**: settings save/load round trip for every setting
including position and monitor; debounce and flush on exit; damaged file set aside and backup restored; invalid fields falling
back individually; validation ranges; width and height independence and anchor stability; no text overflow across 525
height / font / line-count combinations; exact position restore, resolution change, monitor re-ordering and unplugged monitor;
visibility rules for play / pause / close; lyric parsing and sync timing; Spotify track-change handling; Run-key command,
scheduled-task XML and launcher decision logic.

**Written but NOT run on Windows by the author** (needs your PC; steps below): the tray icon, settings window, overlay window,
desktop layering, dragging, Run-key and scheduled-task registration, single-instance handling, global shortcuts, and the exe build.

### Acceptance checklist (please run these)
1. Start the app from PowerShell with `Start-Process`, then close PowerShell: the tray icon stays and lyrics keep working.
2. Task Manager shows `SpotifyLyricsOverlay.exe` with no console window.
3. Play a song with the app already running: lyrics appear on their own.
4. Pause, wait a second: they fade out. Resume: they return.
5. Skip a song: the new lyrics load.
6. Unlock, drag, lock, Exit from the tray, start again: same position.
7. Sign out and in, or restart Windows (with Start with Windows on): it starts in the tray, same position.
8. Change font, size, colour, opacity, shadow, alignment: quit and start again: all kept.
9. Change Width only: Height stays. Change Height only: Width stays. The top-left corner does not move (after a drag).
10. Set a narrow width and play a song with long lines: lines wrap inside the area.
11. Close Settings: the overlay keeps running. Tray, Exit application: everything stops.
12. Tray menu: each item works.
13. Turn Start with Windows off and on: check `Settings > Apps > Startup`, or the Run key.
14. Start the exe a second time: no second tray icon; Settings opens.
15. Open another app: it covers the lyrics (they do not float over it).
16. Unplug or rearrange a monitor: the lyrics stay on screen.

If something fails, send me the last lines of `%LOCALAPPDATA%\SpotifyLyricsOverlay\logs\app.log` and which step.

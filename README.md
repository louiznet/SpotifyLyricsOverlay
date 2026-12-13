# Spotify Lyrics Overlay

**Synchronized lyrics. Right on your Windows desktop.**

Spotify Lyrics Overlay is a lightweight Windows desktop application that displays synchronized song lyrics in a transparent, customizable overlay on your desktop.

It detects currently playing media through Windows Media Session (SMTC), retrieves matching synchronized lyrics from [LRCLIB](https://lrclib.net/), and displays them without requiring a terminal or a browser.

Designed to run quietly in the background, the application remembers your layout, appearance and position, allowing your lyrics to remain exactly where you want them.

> An independent community project. Not affiliated with or endorsed by Spotify AB.

---

## Features

- **Automatic track detection** – Detects currently playing media through Windows Media Session.
- **Synchronized lyrics** – Retrieves line-timed lyrics from LRCLIB.
- **Transparent desktop overlay** – Displays lyrics directly over your desktop wallpaper.
- **Custom positioning** – Drag lyrics anywhere, including across multiple monitors.
- **Position locking** – Lock the overlay in place so it ignores mouse input.
- **Custom appearance** – Configure fonts, sizes, colours, opacity, shadows and alignment.
- **Playback awareness** – Automatically show and hide lyrics based on playback state.
- **Background operation** – Runs quietly in the Windows system tray without a console window.
- **Persistent settings** – Automatically saves your preferences and restores them after restarting.
- **Keyboard shortcuts** – Control visibility, positioning, testing and synchronization from anywhere.
- **Windows startup integration** – Optionally launch automatically when you sign in.

## Installation

### Download a release

Visit the [Releases page](../../releases) to download the latest compiled Windows version.

1. Download the Windows x64 ZIP.
2. Extract the archive.
3. Run the included `install.ps1` script from the release folder using PowerShell.
4. The installer copies the application to:

   `%LOCALAPPDATA%\Programs\SpotifyLyricsOverlay`

5. A Start menu shortcut is created and the application starts.

Alternatively, launch `SpotifyLyricsOverlay.exe` directly from the extracted release folder.

### Build from source

The source repository does not include a compiled application. You need a compatible Windows environment and the .NET SDK.

1. Clone or download this repository.
2. Open the project folder.
3. Double-click `build-release.cmd`, or run `.\build-release.ps1` in PowerShell.
4. The script runs the core self-tests, builds the Windows application and generates the release ZIP.
5. Find the generated application in:

   `release\SpotifyLyricsOverlay\SpotifyLyricsOverlay.exe`

The build script also supports `-SelfContained` for publishing an executable that does not require a separately installed .NET runtime. This produces a larger package.

### Uninstallation

Run `uninstall.ps1` to remove the installed application and its startup integration.

Use the `-RemoveSettings` option if you also want to delete saved application settings.

---

## Everyday use

Once installed, the application runs in the system tray near the Windows clock.

1. Open Spotify and start playing music.
2. The application detects the active media session.
3. Matching lyrics are retrieved from LRCLIB.
4. The lyrics appear in your configured desktop position.
5. Pausing playback hides the lyrics; resuming brings them back.
6. Skipping tracks triggers a new lyrics lookup.

You do not need to launch the application every time you play music.

### System tray controls

Right-click the tray icon to access:

- Show lyrics
- Hide lyrics
- Lock position
- Unlock position
- Settings
- Restart application
- Exit application

Double-clicking the tray icon, or launching the application again from the Start menu, opens Settings.

Closing the Settings window does not stop the background application. Use **Exit application** to shut it down completely.

---

## Moving and positioning lyrics

You can position the overlay anywhere on your desktop.

1. Unlock the overlay using the tray menu, Settings or `Ctrl + Alt + L`.
2. Sample lyrics appear inside a faint outline.
3. Drag the lyrics to your preferred position, including another monitor.
4. Lock the position again.

The application saves the position automatically and restores it after restarting.

When locked, the overlay ignores mouse input, does not take focus and sits behind your other applications.

The **Restore last saved position** option in Settings → Position can undo changes made during an unlocked session.

---

## Customization and settings

All settings are saved automatically and applied immediately.

| Settings page | Available controls |
|---|---|
| General | Start with Windows, start when Spotify is detected, automatic lyrics visibility, minimize Settings to tray, reset settings |
| Position | Lock/unlock, monitor selection, exact horizontal and vertical position, left/right/centre positioning, restore saved position, window layer |
| Layout | Independent width and height, visible lines (1–5), line spacing, horizontal and vertical alignment |
| Typography | Font family, weight, size (14–48), colour, text opacity, shadow, previous-line and upcoming-line opacity |
| Animations | Fade-in, fade-out and line-transition durations |
| Playback | Spotify connection, current song, lyrics status, automatic visibility, paused behaviour and synchronization offset |

### Live preview

The Settings window includes a live preview that uses the same renderer as the actual overlay.

### Layout behaviour

- Width determines how far a lyric line can extend before wrapping.
- Height determines the available space for previous, current and upcoming lines.
- When the available height is limited, outer lines are dropped.
- Wrapping is constrained so text remains within the overlay.
- Dimensions are specified in pixels at 100% display scaling and scale with Windows display settings.

---

## Keyboard shortcuts

The following shortcuts work globally, including when another application is active.

| Shortcut | Action |
|---|---|
| `Ctrl + Alt + L` | Lock / unlock position |
| `Ctrl + Alt + H` | Show / hide lyrics |
| `Ctrl + Alt + T` | Toggle test mode with sample lyrics |
| `Ctrl + Alt + S` | Open Settings |
| `Ctrl + Alt + .` | Adjust lyrics synchronization earlier |
| `Ctrl + Alt + ,` | Adjust lyrics synchronization later |

Synchronization shortcuts adjust the offset by 100 milliseconds.

---

## Windows startup and background operation

Spotify Lyrics Overlay is designed to operate independently of Command Prompt and PowerShell.

### Start with Windows

Enabling **Start with Windows** adds a per-user startup entry under:

`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`

Windows launches the application quietly at sign-in using the `--startup` argument.

This does not require administrator privileges.

Disabling the option removes the startup entry. If the application is moved, it re-registers its startup location.

### Also start when Spotify is detected

This option creates a per-user scheduled task called:

`SpotifyLyricsOverlay Launcher`

The task checks once per minute while you are signed in and launches the application with `--if-spotify` when Spotify is running and the application is not.

This allows the application to start when Spotify is detected, even if the overlay was not already running.

If you explicitly exit the application while Spotify is open, it remains closed until Spotify is restarted.

### Single-instance behaviour

Only one application instance runs at a time.

Launching a second instance signals the existing instance to open Settings and then exits.

### Media monitoring

Playback monitoring uses Windows media-session events rather than continuously polling for track changes. This is designed to keep idle resource usage low.

---

## Data and storage

Application data is stored locally under:

`%LOCALAPPDATA%\SpotifyLyricsOverlay\`

| File or folder | Purpose |
|---|---|
| `settings.json` | Saved application preferences |
| `settings.json.bak` | Previous valid settings backup |
| `logs\app.log` | Application logs |
| `cache\` | Previously retrieved lyrics |

### Settings reliability

Settings are written atomically using a temporary file, flushed and then swapped into place.

Each setting is validated when loaded.

If the settings file is damaged:

1. The damaged file is preserved as `settings.corrupt-<time>.json`.
2. The last valid backup is restored when available.
3. A tray notification informs the user.

Defaults are used when no valid settings are available. Resetting settings only happens when explicitly requested.

Lyrics retrieved from LRCLIB are cached locally.

---

## Limitations and design decisions

- **No word-by-word highlighting:** LRCLIB provides line-level timing rather than individual word timestamps.
- **Window layer:** The default layer mode is `Bottom`, placing lyrics over the wallpaper and behind other applications.
- **Auto layer:** This option is available, but did not render correctly on at least one tested Windows 11 build.
- **Unlocking:** The overlay temporarily moves above other windows so it can receive mouse input.
- **Explorer restarts:** If Windows Explorer restarts, restart the application from the system tray.
- **Lyrics availability:** Matching synchronized lyrics depend on LRCLIB having suitable track data.

---

## Testing and verification

The platform-independent core includes an automated self-test suite.

**110 automated checks passed** in the reported core self-test.

These checks cover:

- Settings save/load and recovery.
- Backup restoration and corrupted settings.
- Individual setting validation.
- Position and monitor persistence.
- Display dimensions and layout behaviour.
- Text wrapping and overflow.
- Playback visibility rules.
- Lyrics parsing and synchronization.
- Track-change handling.
- Startup command and scheduled-task logic.
- Launcher decision logic.

### Windows acceptance testing

The following behaviours require testing in a real Windows environment:

1. Start the application using `Start-Process` and close PowerShell. Verify that the application continues running.
2. Confirm that Task Manager shows `SpotifyLyricsOverlay.exe` without a console window.
3. Start playback and verify that lyrics appear automatically.
4. Pause playback and verify that lyrics fade out.
5. Resume playback and verify that lyrics return.
6. Skip tracks and verify that new lyrics load.
7. Unlock, drag, lock, exit and restart. Verify that the position is restored.
8. Enable Windows startup and verify that the application starts after signing in.
9. Change typography and appearance settings, restart and verify persistence.
10. Change width and height independently and verify that they do not affect each other.
11. Play songs with long lyric lines and verify that wrapping remains within the overlay.
12. Close Settings and verify that the overlay continues running.
13. Test every tray menu option.
14. Toggle Start with Windows and verify the startup registration.
15. Launch a second instance and verify that no duplicate tray icon appears.
16. Open another application and verify that it covers the locked lyrics overlay.
17. Disconnect or rearrange a monitor and verify that the overlay remains correctly positioned.

Automated core tests do not replace Windows integration testing.

---

## Troubleshooting

If something does not work as expected:

1. Check that the media player exposes playback information through Windows Media Session.
2. Confirm that an internet connection is available for lyrics retrieval.
3. Check whether synchronized lyrics are available for the current track.
4. Restart the application from its system tray menu.
5. Inspect the application log:

   `%LOCALAPPDATA%\SpotifyLyricsOverlay\logs\app.log`

When reporting a bug, include:

- Your Windows version.
- The application version.
- What you were doing when the problem occurred.
- What you expected to happen.
- What actually happened.
- Relevant log entries.

Use the [Issues page](../../issues) to report problems or request features.

---

## Technology

- C#
- .NET
- Windows Media Session (SMTC)
- LRCLIB API
- Windows desktop application integration

## Credits

- [LRCLIB](https://lrclib.net/) — Lyrics data and API.
- Microsoft Windows — Media Session integration.

## Contributing

Suggestions, bug reports and contributions are welcome.

Before submitting changes, please:

1. Describe the problem or improvement.
2. Keep changes focused and documented.
3. Run the available core self-tests.
4. Include reproduction steps for bug fixes.

Open an [Issue](../../issues) or submit a [Pull Request](../../pulls).

## Disclaimer

Spotify Lyrics Overlay is an independent third-party application. It is not affiliated with, endorsed by, or sponsored by Spotify AB.

Spotify is a trademark of Spotify AB.

Lyrics are retrieved from third-party services. This project does not claim ownership of the lyrics or grant rights to redistribute them.

---

**Built as an independent Windows desktop project.**

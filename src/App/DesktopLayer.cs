using System.Runtime.InteropServices;
using System.Text;
using LyricsOverlay.Core;
using static LyricsOverlay.App.NativeMethods;

namespace LyricsOverlay.App;

/// <summary>Finds the window that hosts the wallpaper, across the different desktop layouts of Windows 10 and 11.</summary>
internal static class DesktopHost
{
    /// <param name="host">Window to make our parent.</param>
    /// <param name="defView">Desktop-icons window inside <paramref name="host"/> (we sit just behind it), or zero.</param>
    /// <param name="wallpaper">Wallpaper window inside <paramref name="host"/> (we must stay above it), or zero.</param>
    public static bool TryFind(out IntPtr host, out IntPtr defView, out IntPtr wallpaper, out string info)
    {
        host = defView = wallpaper = IntPtr.Zero;

        var progman = FindWindow("Progman", null);
        if (progman == IntPtr.Zero) { info = "Progman window not found"; return false; }

        // Ask the shell to create the wallpaper host (WorkerW) that sits behind the desktop icons.
        SendMessageTimeout(progman, 0x052C, new IntPtr(0xD), new IntPtr(1), 0, 1000, out _);

        var childWorker = FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
        var childDefView = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (childWorker != IntPtr.Zero && childDefView != IntPtr.Zero)
        {
            host = progman; defView = childDefView; wallpaper = childWorker;
            info = "WorkerW lives inside Progman (Windows 11 24H2 and later layout)";
            return true;
        }

        // Earlier layout: the wallpaper WorkerW is a top-level window right after the one that holds the icons.
        var found = IntPtr.Zero;
        EnumWindows((top, _) =>
        {
            if (FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
                found = FindWindowEx(IntPtr.Zero, top, "WorkerW", null);
            return true;
        }, IntPtr.Zero);
        if (found != IntPtr.Zero)
        {
            host = found;
            info = "classic layout: top-level WorkerW behind the icons";
            return true;
        }

        info = $"desktop layout not recognised; Progman children: [{ChildClasses(progman)}]";
        return false;
    }

    private static string ChildClasses(IntPtr parent)
    {
        var names = new List<string>();
        var text = new StringBuilder(256);
        var child = FindWindowEx(parent, IntPtr.Zero, null, null);
        for (var i = 0; i < 50 && child != IntPtr.Zero; i++)
        {
            text.Clear();
            GetClassName(child, text, text.Capacity);
            names.Add(text.ToString());
            child = FindWindowEx(parent, child, null, null);
        }
        return string.Join(", ", names);
    }
}

internal enum LayerState { Floating, Attached, Bottom }

/// <summary>
/// Moves the one overlay window between "floating on top" (needed while you drag it),
/// "inside the desktop layer" (behind every app, over the wallpaper), and a fallback
/// "bottom of the window stack". The window is never recreated, so nothing flickers.
/// </summary>
internal sealed class DesktopLayerController
{
    private readonly IntPtr _hwnd;
    private IntPtr _host;

    public LayerState State { get; private set; } = LayerState.Floating;

    public DesktopLayerController(IntPtr hwnd) => _hwnd = hwnd;

    /// <summary>Moves/resizes to a rectangle given in screen pixels, whatever the current layer.</summary>
    public void Move(PixelRect r)
    {
        int x = r.Left, y = r.Top;
        if (State == LayerState.Attached)
        {
            var p = new POINT { X = x, Y = y };
            ScreenToClient(_host, ref p);   // children are positioned relative to their parent
            x = p.X; y = p.Y;
        }
        SetWindowPos(_hwnd, IntPtr.Zero, x, y, r.Width, r.Height, SWP_NOZORDER | SWP_NOACTIVATE);
    }

    /// <summary>Normal top-level window above everything. Used while unlocked (so it can be dragged) or in AboveApps mode.</summary>
    public void Float(PixelRect r)
    {
        Detach();
        SetWindowPos(_hwnd, HWND_TOPMOST, r.Left, r.Top, r.Width, r.Height,
            SWP_NOACTIVATE | SWP_FRAMECHANGED | SWP_SHOWWINDOW);
        State = LayerState.Floating;
    }

    /// <summary>Top-level window at the very bottom of the stack, directly above the wallpaper window.</summary>
    public void PlaceBottom(PixelRect r)
    {
        Detach();
        SetWindowPos(_hwnd, HWND_BOTTOM, r.Left, r.Top, r.Width, r.Height,
            SWP_NOACTIVATE | SWP_FRAMECHANGED | SWP_SHOWWINDOW);
        LowerDesktopWindow();
        State = LayerState.Bottom;
    }

    /// <summary>Makes the overlay a child of the desktop's wallpaper layer, so Windows itself keeps it behind every app.</summary>
    public bool TryAttach(PixelRect r, out string info)
    {
        if (!DesktopHost.TryFind(out var host, out var defView, out var wallpaper, out info)) return false;

        Detach();
        SetWindowPos(_hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

        var originalStyle = GetWindowLong(_hwnd, GWL_STYLE);
        // Documented order: switch popup -> child *before* giving the window a parent.
        SetWindowLong(_hwnd, GWL_STYLE, (originalStyle & ~WS_POPUP) | WS_CHILD);
        SetParent(_hwnd, host);

        if (GetParent(_hwnd) != host)
        {
            info += $" | SetParent failed (Win32 error {Marshal.GetLastWin32Error()})";
            SetParent(_hwnd, IntPtr.Zero);
            SetWindowLong(_hwnd, GWL_STYLE, originalStyle);
            SetWindowPos(_hwnd, IntPtr.Zero, 0, 0, 0, 0,
                SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
            return false;
        }

        _host = host;
        State = LayerState.Attached;
        SetWindowPos(_hwnd, IntPtr.Zero, 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
        Move(r);

        // Sit just behind the desktop icons, but make sure we did not end up behind the wallpaper itself.
        if (defView != IntPtr.Zero)
            SetWindowPos(_hwnd, defView, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        if (wallpaper != IntPtr.Zero && !IsAbove(_hwnd, wallpaper))
        {
            SetWindowPos(_hwnd, HWND_TOP, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            info += " | placed above the icons (could not sit behind them)";
        }
        ShowWindow(_hwnd, SW_SHOWNA);
        return true;
    }

    /// <summary>Called on a timer: in Bottom mode, keep ourselves above the wallpaper window if the shell reshuffles it.</summary>
    public void Maintain()
    {
        if (State != LayerState.Bottom) return;
        var progman = FindWindow("Progman", null);
        if (progman != IntPtr.Zero && !IsAbove(_hwnd, progman))
        {
            SetWindowPos(_hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            LowerDesktopWindow();
        }
    }

    private void Detach()
    {
        if (State != LayerState.Attached) return;
        SetParent(_hwnd, IntPtr.Zero);
        var style = GetWindowLong(_hwnd, GWL_STYLE);
        SetWindowLong(_hwnd, GWL_STYLE, (style & ~WS_CHILD) | WS_POPUP);
        _host = IntPtr.Zero;
        State = LayerState.Floating;
    }

    private static void LowerDesktopWindow()
    {
        var progman = FindWindow("Progman", null);
        if (progman != IntPtr.Zero)
            SetWindowPos(progman, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    /// <summary>True if <paramref name="a"/> is above <paramref name="b"/> among their sibling windows.</summary>
    private static bool IsAbove(IntPtr a, IntPtr b)
    {
        var w = GetWindow(a, GW_HWNDNEXT);
        for (var i = 0; i < 1000 && w != IntPtr.Zero; i++)
        {
            if (w == b) return true;
            w = GetWindow(w, GW_HWNDNEXT);
        }
        return false;
    }
}

using System.Windows.Interop;
using LyricsOverlay.Core;

namespace LyricsOverlay.App;

/// <summary>A system-wide shortcut. Register on the UI thread before the message loop starts.</summary>
internal sealed class GlobalHotkey : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    public const uint MOD_ALT = 0x0001, MOD_CONTROL = 0x0002, MOD_NOREPEAT = 0x4000;

    private readonly int _id;
    private readonly Action _callback;
    private readonly bool _registered;

    public GlobalHotkey(int id, uint modifiers, uint virtualKey, Action callback, string description)
    {
        _id = id;
        _callback = callback;
        ComponentDispatcher.ThreadPreprocessMessage += OnMessage;
        _registered = NativeMethods.RegisterHotKey(IntPtr.Zero, id, modifiers | MOD_NOREPEAT, virtualKey);
        if (!_registered) AppLog.Info($"Could not register {description} (another program may already use it)");
    }

    private void OnMessage(ref MSG msg, ref bool handled)
    {
        if (msg.message == WM_HOTKEY && (int)msg.wParam == _id)
        {
            handled = true;
            _callback();
        }
    }

    public void Dispose()
    {
        ComponentDispatcher.ThreadPreprocessMessage -= OnMessage;
        if (_registered) NativeMethods.UnregisterHotKey(IntPtr.Zero, _id);
    }
}

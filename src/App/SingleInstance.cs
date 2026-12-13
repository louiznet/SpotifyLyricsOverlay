namespace LyricsOverlay.App;

/// <summary>
/// Makes sure only one copy runs. Starting the program a second time does not create a duplicate:
/// it asks the running copy to open its settings window and exits.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    private const string MutexName = @"Local\SpotifyLyricsOverlay.Instance";
    private const string EventName = @"Local\SpotifyLyricsOverlay.Activate";

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _activate;
    private Thread? _listener;
    private volatile bool _stopping;

    public bool IsPrimary { get; }

    /// <summary>Raised (on a background thread) when another launch asked this copy to show itself.</summary>
    public event Action? ActivationRequested;

    private SingleInstance(Mutex mutex, EventWaitHandle activate, bool primary)
    {
        _mutex = mutex;
        _activate = activate;
        IsPrimary = primary;
        if (primary)
        {
            _listener = new Thread(Listen) { IsBackground = true, Name = "single-instance" };
            _listener.Start();
        }
    }

    /// <param name="waitForPrevious">After "Restart application" the old copy is still shutting down; wait for it.</param>
    public static SingleInstance Create(bool waitForPrevious)
    {
        var mutex = new Mutex(true, MutexName, out var createdNew);
        var owned = createdNew;
        if (!owned && waitForPrevious)
        {
            try { owned = mutex.WaitOne(TimeSpan.FromSeconds(10)); }
            catch (AbandonedMutexException) { owned = true; }   // previous copy crashed: we now own it
        }
        var activate = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);
        return new SingleInstance(mutex, activate, owned);
    }

    public void SignalExisting()
    {
        try { _activate.Set(); } catch { /* nothing to signal */ }
    }

    private void Listen()
    {
        while (!_stopping)
        {
            try { _activate.WaitOne(); } catch { return; }
            if (_stopping) return;
            ActivationRequested?.Invoke();
        }
    }

    public void Dispose()
    {
        _stopping = true;
        try { _activate.Set(); } catch { }
        _listener?.Join(500);
        if (IsPrimary) { try { _mutex.ReleaseMutex(); } catch { } }
        _mutex.Dispose();
        _activate.Dispose();
    }
}

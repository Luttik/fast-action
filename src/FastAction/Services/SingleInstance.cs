namespace FastAction.Services;

/// <summary>
/// Keeps one copy per Windows session. A second launch signals the first to open
/// its overlay, then exits.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private const string EventName = @"Local\FastAction.ShowOverlay";

    private readonly EventWaitHandle _showRequested;
    private RegisteredWaitHandle? _registration;

    private SingleInstance(EventWaitHandle showRequested) => _showRequested = showRequested;

    /// <summary>Returns null when another copy is already running (and has been signalled).</summary>
    public static SingleInstance? TryAcquire()
    {
        try
        {
            var handle = new EventWaitHandle(false, EventResetMode.AutoReset, EventName, out var createdNew);
            if (createdNew)
            {
                return new SingleInstance(handle);
            }

            handle.Set();
            handle.Dispose();
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            // The running copy is elevated, so it can't be signalled from here.
            return null;
        }
    }

    /// <summary>The callback runs on a thread-pool thread.</summary>
    public void OnShowRequested(Action callback) =>
        _registration = ThreadPool.RegisterWaitForSingleObject(
            _showRequested,
            (_, _) => callback(),
            state: null,
            Timeout.Infinite,
            executeOnlyOnce: false);

    public void Dispose()
    {
        _registration?.Unregister(null);
        _showRequested.Dispose();
    }
}

namespace SimpleIPScan.App;

/// <summary>Makes sure that only one copy of the app runs for each user.</summary>
public sealed class SingleInstance : IDisposable
{
    private readonly EventWaitHandle _show;
    private readonly RegisteredWaitHandle? _registration;

    /// <param name="onShow">Called on another thread when the user starts the app again.</param>
    public SingleInstance(string name, Action onShow)
    {
        _show = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\{name}", out var isFirst);
        IsFirst = isFirst;
        if (isFirst)
        {
            _registration = ThreadPool.RegisterWaitForSingleObject(
                _show, (_, _) => onShow(), null, Timeout.Infinite, executeOnlyOnce: false);
        }
    }

    public bool IsFirst { get; }

    /// <summary>Asks the copy that is already running to show its window.</summary>
    public void ShowFirst() => _show.Set();

    public void Dispose()
    {
        _registration?.Unregister(null);
        _show.Dispose();
    }
}

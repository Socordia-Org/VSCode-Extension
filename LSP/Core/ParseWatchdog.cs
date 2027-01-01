namespace Socordia.LSP.Core;

// A parse that ignores its cancellation can not be stopped, because .NET can not abort a thread. The watchdog records
// the text and ends the process; the editor starts a new server.
public sealed class ParseWatchdog(HungFiles hungFiles, TimeSpan limit, Action end) : IDisposable
{
    private Timer? _timer;

    public static ParseWatchdog Start(string name, string text) =>
        new ParseWatchdog(HungFiles.Default, TimeSpan.FromSeconds(30), () => Environment.FailFast(
            $"Socordia: parsing '{name}' did not end, the language server restarts.")).Watch(text);

    public ParseWatchdog Watch(string text)
    {
        _timer = new Timer(_ =>
        {
            hungFiles.Add(text);
            end();
        }, null, limit, Timeout.InfiniteTimeSpan);

        return this;
    }

    public void Dispose() => _timer?.Dispose();
}

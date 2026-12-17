namespace Socordia.DebugAdapter;

// State the adapter shares between the editor loop and the thread that reads netcoredbg's messages.
public sealed class SessionState
{
    private long _launchRequestSequence;

    // True while the program is stopped at a breakpoint or a step, so the debug console evaluates expressions.
    public volatile bool Stopped;

    // The sequence number of the `launch` request that the adapter forwarded to netcoredbg as `attach`.
    public long LaunchRequestSequence
    {
        get => Interlocked.Read(ref _launchRequestSequence);
        set => Interlocked.Exchange(ref _launchRequestSequence, value);
    }
}

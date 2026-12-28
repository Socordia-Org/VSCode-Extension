namespace Socordia.LSP.Testing;

// The outcome of the last run of each test filter, so the test lens can show whether its test passed. The filter is the
// key, the same text the lens sends to run the test.
public static class TestResults
{
    private static readonly Dictionary<string, bool> Outcomes = new(StringComparer.Ordinal);
    private static readonly object Gate = new();

    public static void Record(string filter, bool passed)
    {
        lock (Gate)
            Outcomes[filter] = passed;
    }

    // True when the last run passed, false when it failed, or null when the test has not run in this session.
    public static bool? LastOutcome(string filter)
    {
        lock (Gate)
            return Outcomes.TryGetValue(filter, out var passed) ? passed : null;
    }
}

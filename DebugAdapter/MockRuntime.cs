namespace Socordia.DebugAdapter;

// Steps through the lines of a Socordia source file without executing them, because the language has no runtime yet.
// Breakpoints are line numbers. Variables are the let bindings that appear on the lines already passed.
public sealed class MockRuntime
{
    private readonly string[] _lines;
    private readonly HashSet<int> _breakpoints = [];
    private int _current;

    public MockRuntime(string source)
    {
        _lines = source.Split('\n');
    }

    // The 1-based line the step is on.
    public int CurrentLine => _current + 1;

    public bool Finished => _current >= _lines.Length;

    public IReadOnlyList<string> Lines => _lines;

    public void SetBreakpoints(IEnumerable<int> lines)
    {
        _breakpoints.Clear();
        foreach (var line in lines)
            _breakpoints.Add(line);
    }

    // Advances one line. Returns false when the file has ended.
    public bool Step()
    {
        if (Finished)
            return false;

        _current++;
        return true;
    }

    // Runs until a breakpoint or the end of the file. Returns true when a breakpoint stopped the run.
    public bool Continue()
    {
        while (Step())
        {
            if (_breakpoints.Contains(CurrentLine))
                return true;
        }

        return false;
    }

    // The let bindings declared on the lines up to the current one, in order.
    public IReadOnlyDictionary<string, string> Variables()
    {
        var variables = new Dictionary<string, string>();
        for (var i = 0; i < _current && i < _lines.Length; i++)
        {
            var line = _lines[i].Trim();
            if (!line.StartsWith("let ", StringComparison.Ordinal))
                continue;

            var rest = line[4..];
            var equals = rest.IndexOf('=');
            if (equals < 0)
                continue;

            var name = rest[..equals].Split(':')[0].Trim();
            variables[name] = rest[(equals + 1)..].TrimEnd(';').Trim();
        }
        return variables;
    }
}
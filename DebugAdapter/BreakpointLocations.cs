using System.Text.Json.Nodes;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;

namespace Socordia.DebugAdapter;

// Breakpoints in a `.scs` file are only allowed on the lines of function bodies. The editor asks for those lines with
// `breakpointLocations`, and `setBreakpoints` removes the other lines before they reach the debugger.
public static class BreakpointLocations
{
    private const string OutsideBodyMessage = "Breakpoints can only be set inside function bodies.";

    // The lines a breakpoint may use in a `.scs` file, or null when the file cannot be read or parsed, so the request is
    // not restricted.
    public static HashSet<int>? ForFile(string path)
    {
        if (!path.EndsWith(".scs", StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
            return null;

        try
        {
            return ForText(File.ReadAllText(path), Path.GetFileName(path));
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static HashSet<int> ForText(string text, string documentName)
    {
        var lines = new HashSet<int>();
        var unit = CompilationUnit.FromText(documentName, text);

        foreach (var function in FunctionsOf(unit.Declarations))
        {
            var span = function.BodySpan;
            if (span is null)
                continue;

            var (start, end) = span.Value;
            for (var line = LineOf(text, start); line <= LineOf(text, end - 1); line++)
                lines.Add(line);
        }

        return lines;
    }

    // Answers `breakpointLocations` with the requested lines that may hold a breakpoint.
    public static JsonObject Answer(JsonObject request)
    {
        var arguments = request["arguments"] as JsonObject;
        var path = arguments?["source"]?["path"]?.GetValue<string>();
        var line = arguments?["line"]?.GetValue<int>() ?? 0;
        var endLine = arguments?["endLine"]?.GetValue<int>() ?? line;
        var valid = path is null ? null : ForFile(path);

        var result = new JsonArray();
        for (var current = line; current <= endLine; current++)
        {
            if (valid is null || valid.Contains(current))
                result.Add(new JsonObject { ["line"] = current });
        }

        return new JsonObject { ["breakpoints"] = result };
    }

    // Removes the lines outside function bodies from a `setBreakpoints` request. Returns what was requested, in order, so
    // the response can be restored. Returns null when the request is not restricted.
    public static BreakpointRequest? Restrict(JsonObject request)
    {
        var arguments = request["arguments"] as JsonObject;
        var path = arguments?["source"]?["path"]?.GetValue<string>();
        if (arguments is null || path is null)
            return null;

        var valid = ForFile(path);
        if (valid is null)
            return null;

        if (arguments["lines"] is JsonArray lines)
        {
            var kept = new JsonArray();
            foreach (var node in lines)
            {
                if (valid.Contains(node?.GetValue<int>() ?? 0))
                    kept.Add(node!.DeepClone());
            }

            arguments["lines"] = kept;
        }

        if (arguments["breakpoints"] is not JsonArray entries)
            return null;

        var requested = new List<int>();
        var allowed = new List<bool>();
        var filtered = new JsonArray();
        foreach (var entry in entries)
        {
            var line = entry?["line"]?.GetValue<int>() ?? 0;
            requested.Add(line);
            allowed.Add(valid.Contains(line));
            if (valid.Contains(line))
                filtered.Add(entry!.DeepClone());
        }

        arguments["breakpoints"] = filtered;

        return new BreakpointRequest(requested, allowed);
    }

    // Puts the debugger's breakpoints back in request order. Lines outside function bodies come back as unverified.
    public static void Restore(JsonObject response, BreakpointRequest request)
    {
        if (response["body"] is not JsonObject body)
            return;

        var actual = body["breakpoints"] as JsonArray;
        var result = new JsonArray();
        var next = 0;

        for (var index = 0; index < request.Lines.Count; index++)
        {
            if (!request.Allowed[index])
            {
                result.Add(new JsonObject
                {
                    ["verified"] = false,
                    ["line"] = request.Lines[index],
                    ["message"] = OutsideBodyMessage
                });
                continue;
            }

            if (actual is not null && next < actual.Count && actual[next] is { } breakpoint)
                result.Add(breakpoint.DeepClone());
            else
                result.Add(new JsonObject { ["verified"] = false, ["line"] = request.Lines[index] });

            next++;
        }

        body["breakpoints"] = result;
    }

    private static IEnumerable<FunctionDefinition> FunctionsOf(AstNode node)
    {
        if (node is FunctionDefinition function)
            yield return function;

        foreach (var child in node.Children)
        {
            foreach (var inner in FunctionsOf(child))
                yield return inner;
        }
    }

    // Lines are 1-based, as the debug protocol counts them.
    private static int LineOf(string text, int offset)
    {
        var line = 1;
        for (var index = 0; index < offset && index < text.Length; index++)
        {
            if (text[index] == '\n')
                line++;
        }

        return line;
    }
}

// The lines of one `setBreakpoints` request in the order the editor sent them, and whether each may hold a breakpoint.
public sealed record BreakpointRequest(IReadOnlyList<int> Lines, IReadOnlyList<bool> Allowed);

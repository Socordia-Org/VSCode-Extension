using System.Text.Json.Nodes;

namespace Socordia.DebugAdapter;

// A line typed into the debug console arrives as an `evaluate` request in the `repl` context. While the program runs
// it is input for the program, for example for `Console.ReadLine`. While the program is stopped it stays an expression.
public static class ConsoleInputRouting
{
    public static bool TryGetProgramInput(JsonObject request, bool stopped, out string text)
    {
        text = string.Empty;
        if (stopped)
            return false;

        var arguments = request["arguments"] as JsonObject;
        if (arguments?["context"]?.GetValue<string>() != "repl")
            return false;

        var expression = arguments["expression"]?.GetValue<string>();
        if (expression is null)
            return false;

        text = expression;
        return true;
    }
}

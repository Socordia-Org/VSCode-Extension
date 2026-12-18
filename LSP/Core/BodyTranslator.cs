using System.Text.RegularExpressions;

namespace Socordia.LSP.Core;

// Translates the statements of a decompiled C# method body into Socordia. Only a subset is mapped: a return, an
// if/else, a while loop, a local declaration and an assignment. Any other line stays as a comment of the C# it came
// from, so nothing of the body is silently dropped.
public static class BodyTranslator
{
    private static readonly Regex Return = new(@"^return\s+(?<value>.+);$");
    private static readonly Regex ReturnDefault = new(@"^return\s+default;$");
    private static readonly Regex If = new(@"^if\s*\((?<cond>.+)\)$");
    private static readonly Regex ElseIf = new(@"^else\s+if\s*\((?<cond>.+)\)$");
    private static readonly Regex While = new(@"^while\s*\((?<cond>.+)\)$");
    private static readonly Regex Local = new(@"^(?:var|int|long|bool|string|double|float|object)\s+(?<name>\w+)\s*=\s*(?<value>.+);$");
    private static readonly Regex Assign = new(@"^(?<target>[\w.]+)\s*=\s*(?<value>.+);$");

    // The Socordia body of a method, with the braces the statements sit in. The lines are the decompiled body without
    // its outer braces.
    public static string Translate(IEnumerable<string> lines, string indent)
    {
        var output = new List<string>();

        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line == "{" || line == "}")
                continue;

            output.Add(indent + TranslateStatement(line));
        }

        return string.Join("\n", output);
    }

    // One statement, mapped to Socordia; a statement that has no Socordia form is kept as a C# comment.
    private static string TranslateStatement(string line)
    {
        if (ReturnDefault.IsMatch(line))
            return "return none;";

        if (Return.Match(line) is { Success: true } ret)
            return $"return {ret.Groups["value"].Value.Trim()};";

        if (ElseIf.Match(line) is { Success: true } elseIf)
            return $"}} else if ({elseIf.Groups["cond"].Value}) {{";

        if (If.Match(line) is { Success: true } ifStatement)
            return $"if ({ifStatement.Groups["cond"].Value}) {{";

        if (While.Match(line) is { Success: true } loop)
            return $"while ({loop.Groups["cond"].Value}) {{";

        if (Local.Match(line) is { Success: true } local)
            return $"let {local.Groups["name"].Value} = {local.Groups["value"].Value.Trim()};";

        if (Assign.Match(line) is { Success: true } assign)
            return $"{assign.Groups["target"].Value} = {assign.Groups["value"].Value.Trim()};";

        return $"// C#: {line}";
    }
}

using System.Text;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;

namespace Socordia.LSP.Analysis;

// Writes the member bodies and edits shared by the interface implementation and base class override fixes.
internal static class ImplementMembersWriter
{
    public static IEnumerable<CodeFix> Create(Finding finding, string documentText, string titlePrefix)
    {
        if (finding.Payload is not ImplementMembersPayload plan || plan.Members.Count == 0)
            yield break;

        if (finding.Node is not ClassDeclaration type)
            yield break;

        var nl = documentText.Contains("\r\n") ? "\r\n" : "\n";
        var indentUnit = documentText.Contains("\n\t") || documentText.StartsWith('\t') ? "\t" : "    ";
        var title = $"{titlePrefix} '{plan.ContractName}'";
        var root = type.Root;
        var implementation = root.Children.OfType<ImplementationDeclaration>()
            .LastOrDefault(block => TypeNameText.SimpleNameOrText(block.Target) == plan.TargetType);

        if (implementation?.Span is { } implementationSpan
            && BraceEdit(documentText, implementationSpan, plan, nl, indentUnit) is { } implementationEdit)
        {
            yield return new CodeFix(title, [implementationEdit]);
            yield break;
        }

        if (type.Span is { } typeSpan)
        {
            if (BraceEdit(documentText, typeSpan, plan, nl, indentUnit) is { } classEdit)
            {
                yield return new CodeFix(title, [classEdit]);
                yield break;
            }

            yield return new CodeFix(title, [AppendImplementation(documentText, plan, nl, indentUnit)]);
        }
    }

    private static TextChange? BraceEdit(string text, (int Start, int End) span, ImplementMembersPayload plan,
        string nl, string indentUnit)
    {
        var end = Math.Clamp(span.End, 0, text.Length);
        var start = Math.Clamp(span.Start, 0, end);
        var brace = -1;
        for (var index = end - 1; index >= start; index--)
        {
            if (char.IsWhiteSpace(text[index]))
                continue;

            if (text[index] == '}')
                brace = index;

            break;
        }

        if (brace < 0)
            return null;

        var lineStart = RuleSupport.LineStart(text, brace);
        var linePrefix = text[lineStart..brace];
        var blockIndent = LeadingWhitespaceOfLine(text, start);

        if (linePrefix.Trim().Length == 0)
        {
            var memberIndent = linePrefix + indentUnit;
            var members = string.Join(nl, plan.Members.Select(member => MemberText(member, memberIndent, indentUnit, nl)));
            return new TextChange(lineStart, lineStart, members + nl);
        }
        else
        {
            var memberIndent = blockIndent + indentUnit;
            var members = string.Join(nl, plan.Members.Select(member => MemberText(member, memberIndent, indentUnit, nl)));
            return new TextChange(brace, brace, nl + members + nl + blockIndent);
        }
    }

    private static TextChange AppendImplementation(string text, ImplementMembersPayload plan, string nl, string indentUnit)
    {
        var target = plan.TargetType;
        var members = string.Join(nl, plan.Members.Select(member =>
            MemberText(member, indentUnit, indentUnit, nl)));
        var block = $"implement {target}{nl}{{{nl}{members}{nl}}}";
        var separator = text.Length == 0 ? string.Empty
            : text.EndsWith('\n') ? nl
            : nl + nl;

        return new TextChange(text.Length, text.Length, separator + block + nl);
    }

    private static string MemberText(ImplementMember member, string indent, string indentUnit, string nl)
    {
        var builder = new StringBuilder();
        var modifiers = new List<string>();
        if (member.Access == "protected")
            modifiers.Add("protected");
        else if (member.Access == "internal")
            modifiers.Add("internal");
        else if (member.Access == "private")
            modifiers.Add("private");

        if (member.RequiresOverride)
            modifiers.Add("override");

        var modifierText = modifiers.Count == 0 ? string.Empty : string.Join(" ", modifiers) + " ";
        var parameters = string.Join(", ", member.Parameters.Select(ParameterText));
        var returnText = member.ReturnType == "none" ? string.Empty : $" -> {member.ReturnType}";

        builder.Append(indent).Append(modifierText).Append("func ").Append(member.Name)
            .Append('(').Append(parameters).Append(')').Append(returnText);

        if (member.ReturnType == "none")
        {
            builder.Append(nl).Append(indent).Append('{').Append(nl).Append(indent).Append('}');
        }
        else
        {
            builder.Append(nl).Append(indent).Append('{').Append(nl)
                .Append(indent).Append(indentUnit).Append("return default(").Append(member.ReturnType).Append(");")
                .Append(nl).Append(indent).Append('}');
        }

        return builder.ToString();
    }

    private static string ParameterText(ContractParameter parameter)
    {
        var name = string.IsNullOrEmpty(parameter.Name) ? "arg" : parameter.Name;
        if (parameter.IsParams)
        {
            var type = parameter.Type.EndsWith("[]", StringComparison.Ordinal)
                ? parameter.Type[..^2]
                : parameter.Type;
            return $"...{name}: {type}";
        }

        return (parameter.IsOut ? "out " : string.Empty) + $"{name}: {parameter.Type}";
    }

    private static string LeadingWhitespaceOfLine(string text, int offset)
    {
        var start = RuleSupport.LineStart(text, Math.Clamp(offset, 0, text.Length));
        var end = start;
        while (end < text.Length && (text[end] == ' ' || text[end] == '\t'))
            end++;
        return text[start..end];
    }
}

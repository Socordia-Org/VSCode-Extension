using System.Text.RegularExpressions;
using System.Reflection;
using System.Reflection.Emit;
using Cilica.AsmIO;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.Semantics;
using Socordia.Semantics.Symbols;
using SymbolKind = Socordia.Semantics.Symbols.SymbolKind;

namespace Socordia.LSP.Core;

public static partial class IlCompletion
{
    public enum Position
    {
        None,
        Opcode,
        Operand
    }

    public sealed record LineContext(Position Kind, IReadOnlyList<string> Labels, string? Opcode,
        int BlockStart = 0, int TokenStart = 0, string Prefix = "");

    [GeneratedRegex("""//[^\r\n]*|/\*[\s\S]*?(?:\*/|\z)|"(?:\\.|[^"\\\r\n])*"|'(?:\\.|[^'\\\r\n])*'|(?<![\w$])il\b\s*(?:->\s*[^{};]+?)?\{|[{}]""")]
    private static partial Regex BlockTokens();

    [GeneratedRegex("""//.*|"(?:\\.|[^"\\])*"|;""")]
    private static partial Regex InstructionSeparators();

    [GeneratedRegex(@"^\s*(?<label>[A-Za-z_]\w*):(?!:)")]
    private static partial Regex LabelStart();

    [GeneratedRegex(@"^\s*(?<opcode>[A-Za-z0-9_.]+)")]
    private static partial Regex IlLine();

    [GeneratedRegex(@"\bfunc\s+[A-Za-z_]\w*\s*\((?<params>[^)]*)\)")]
    private static partial Regex FunctionHeader();

    [GeneratedRegex(@"\blet\s+(?:mut\s+)?(?<name>[A-Za-z_]\w*)")]
    private static partial Regex LocalDeclaration();

    public static LineContext At(string text, int offset)
    {
        if (BlockSpanAt(text, offset) is not { } block)
            return new LineContext(Position.None, [], null);

        var labels = LabelsIn(text[(block.Open + 1)..block.End]);
        var start = Math.Max(block.Open + 1, text.LastIndexOf('\n', offset - 1) + 1);
        var segment = text[start..offset];
        var lineStart = start;
        foreach (Match match in InstructionSeparators().Matches(segment))
        {
            if (match.Value.StartsWith("//", StringComparison.Ordinal))
                return new LineContext(Position.None, [], null);
            if (match.Value == ";")
                start = lineStart + match.Index + 1;
        }

        segment = text[start..offset];
        var label = LabelStart().Match(segment);
        if (label.Success)
        {
            start += label.Length;
            segment = text[start..offset];
        }

        var matchOpcode = IlLine().Match(segment);
        var opcode = matchOpcode.Groups["opcode"];
        if (opcode.Success && opcode.Index + opcode.Length < segment.Length
            && char.IsWhiteSpace(segment[opcode.Index + opcode.Length]))
        {
            var operand = segment[(opcode.Index + opcode.Length)..].TrimStart();
            if (opcode.Value is "tail." or "volatile." or "readonly.")
                return new LineContext(Position.Opcode, labels, null, block.Start, offset - operand.Length, operand);
            if (opcode.Value is "constrained." or "unaligned.")
            {
                var space = operand.IndexOfAny([' ', '\t']);
                if (space >= 0)
                {
                    start = offset - operand.Length + space + 1;
                    var instruction = text[start..offset];
                    opcode = IlLine().Match(instruction).Groups["opcode"];
                    if (!opcode.Success || opcode.Index + opcode.Length == instruction.Length)
                        return new LineContext(Position.Opcode, labels, null, block.Start,
                            opcode.Success ? start + opcode.Index : offset, opcode.Value);
                }
            }
            return new LineContext(Position.Operand, labels, opcode.Value, block.Start);
        }

        return new LineContext(Position.Opcode, labels, null, block.Start,
            opcode.Success ? start + opcode.Index : offset, opcode.Value);
    }

    // All CIL mnemonics in CIL spelling, plus the inline prefix forms.
    public static IEnumerable<CompletionItem> OpcodeItems(string typedWord)
    {
        foreach (var opcode in Enum.GetValues<ILCode>())
        {
            var mnemonic = IlOpcodeNames.MnemonicOf(opcode);
            if (mnemonic.Length == 0 || mnemonic.EndsWith('.') || (typedWord.Length > 0
                    && !mnemonic.StartsWith(typedWord, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            yield return new CompletionItem
            {
                Label = mnemonic,
                Kind = CompletionItemKind.Keyword,
                Detail = "IL opcode",
                Documentation = $"CIL instruction `{mnemonic}`."
            };
        }

        foreach (var prefix in new[] { "tail.", "volatile.", "unaligned.", "constrained.", "readonly." })
        {
            if (typedWord.Length > 0 && !prefix.StartsWith(typedWord, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            yield return new CompletionItem
            {
                Label = prefix,
                Kind = CompletionItemKind.Keyword,
                Detail = "IL prefix",
                Documentation = $"Instruction prefix `{prefix}` written before the opcode."
            };
        }
    }

    // Operands for the opcode on the caret line. `parameters` and `locals` come from the enclosing method.
    public static IEnumerable<CompletionItem> OperandItems(string opcode, IReadOnlyList<string> labels,
        IReadOnlyList<string> parameters, IReadOnlyList<string> locals)
    {
        var name = opcode.ToLowerInvariant();
        IEnumerable<string> names = name switch
        {
            "ldarg" or "ldarg.s" or "ldarga" or "ldarga.s" or "starg" or "starg.s" => parameters,
            "ldloc" or "ldloc.s" or "ldloca" or "ldloca.s" => locals,
            "stloc" or "stloc.s" => locals,
            _ when IsBranchOpcode(name) || name == "switch" => labels,
            _ => []
        };

        foreach (var item in names)
        {
            yield return new CompletionItem
            {
                Label = item,
                Kind = name is "ldarg" or "ldarg.s" or "ldarga" or "ldarga.s" or "starg" or "starg.s"
                    ? CompletionItemKind.Variable
                    : CompletionItemKind.Reference,
                Detail = "IL operand"
            };
        }
    }

    public static bool IsBranchOpcode(string mnemonic)
    {
        var name = mnemonic.ToLowerInvariant();
        return name is "br" or "br.s" or "brtrue" or "brtrue.s" or "brfalse" or "brfalse.s"
               || name is "beq" or "beq.s" or "bge" or "bge.s" or "bgt" or "bgt.s" or "ble" or "ble.s"
               || name is "blt" or "blt.s" or "bne.un" or "bne.un.s" or "bge.un" or "bge.un.s"
               || name is "bgt.un" or "bgt.un.s" or "ble.un" or "ble.un.s" or "blt.un" or "blt.un.s"
               || name is "leave" or "leave.s";
    }

    public static IReadOnlyList<string> LabelsIn(string blockText)
    {
        var labels = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in blockText.Split('\n'))
        {
            var start = 0;
            foreach (Match separator in InstructionSeparators().Matches(line))
            {
                if (separator.Value[0] == '"')
                    continue;
                AddLabel(line[start..separator.Index]);
                start = separator.Value == ";" ? separator.Index + 1 : line.Length;
            }
            AddLabel(line[start..]);
        }
        return labels.ToList();

        void AddLabel(string segment)
        {
            var label = LabelStart().Match(segment);
            if (label.Success)
                labels.Add(label.Groups["label"].Value);
        }
    }

    // Parameter names of the enclosing function, read from its header before the block.
    public static IReadOnlyList<string> ParametersBefore(string text, int blockOpen)
    {
        var headerStart = text.LastIndexOf("func ", blockOpen, StringComparison.Ordinal);
        if (headerStart < 0)
        {
            return [];
        }

        var header = text[headerStart..blockOpen];
        var match = FunctionHeader().Match(header);
        if (!match.Success)
        {
            return [];
        }

        var parameters = new List<string>();
        foreach (var part in match.Groups["params"].Value.Split(','))
        {
            var name = part.Split(':')[0].Trim().Split(' ').LastOrDefault()?.Trim();
            if (!string.IsNullOrEmpty(name) && name != "self")
            {
                parameters.Add(name);
            }
        }

        return parameters;
    }

    // Local variable names declared before the block in the enclosing function.
    public static IReadOnlyList<string> LocalsBefore(string text, int blockOpen)
    {
        var headerStart = text.LastIndexOf("func ", blockOpen, StringComparison.Ordinal);
        var from = headerStart >= 0 ? headerStart : 0;
        var locals = new List<string>();
        foreach (Match match in LocalDeclaration().Matches(text[from..blockOpen]))
        {
            locals.Add(match.Groups["name"].Value);
        }

        return locals;
    }

    private static (int Start, int Open, int End)? BlockSpanAt(string text, int offset)
    {
        if (!text.AsSpan(0, Math.Clamp(offset, 0, text.Length)).Contains("il", StringComparison.Ordinal))
            return null;

        var start = -1;
        var open = -1;
        foreach (Match token in BlockTokens().Matches(text))
        {
            if (open < 0 && token.Index >= offset)
                return null;
            if (open < 0 && token.Value.StartsWith("il", StringComparison.Ordinal) && token.Index + token.Length <= offset)
            {
                start = token.Index;
                open = token.Index + token.Length - 1;
            }
            else if (open >= 0 && token.Value == "}")
            {
                if (token.Index >= offset)
                    return (start, open, token.Index);
                open = -1;
            }
        }
        return open >= 0 ? (start, open, text.Length) : null;
    }

    public enum TokenKind { Opcode, Label, Variable, Type, Method, Field }

    public sealed record SourceToken((int Start, int End) Span, TokenKind Kind, string? Description = null);

    private static readonly IReadOnlyDictionary<string, OpCode> RuntimeOpcodes = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(field => field.FieldType == typeof(OpCode))
        .Select(field => (OpCode)field.GetValue(null)!)
        .Where(opcode => opcode.Name is not null)
        .ToDictionary(opcode => opcode.Name!, StringComparer.OrdinalIgnoreCase);

    public static IEnumerable<SourceToken> SourceTokens(IlStatement block, string text)
    {
        foreach (var instruction in block.Instructions)
        {
            if (instruction.Label is not null)
            {
                yield return new SourceToken((instruction.Offset, instruction.End), TokenKind.Label);
                continue;
            }

            if (instruction.PrefixSpan is { } prefix)
                yield return new SourceToken(prefix, TokenKind.Opcode);
            if (instruction.Opcode is null || instruction.OpcodeSpan is not { } opcode)
                continue;

            var mnemonic = instruction.Mnemonic;
            var kind = OperandKind(mnemonic);
            yield return new SourceToken(opcode, TokenKind.Opcode, kind?.Description);
            if (instruction.Prefix == ILCode.Constrained_ && instruction.PrefixOperandSpan is { } type)
                yield return new SourceToken(type, TokenKind.Type);
            if (instruction.OperandSpan is not { } operand || kind is not { } spec)
                continue;

            var value = text[operand.Start..operand.End];
            var separator = value.IndexOf("::", StringComparison.Ordinal);
            if (separator > 0 && spec.Kind is TokenKind.Method or TokenKind.Field)
            {
                var typeLength = value[..separator].TrimEnd().Length;
                yield return new SourceToken((operand.Start, operand.Start + typeLength), TokenKind.Type);
                var start = operand.Start + separator + 2;
                while (start < operand.End && char.IsWhiteSpace(text[start]))
                    start++;
                var end = start;
                while (end < operand.End && !char.IsWhiteSpace(text[end]) && text[end] != '(')
                    end++;
                if (start < end)
                    yield return new SourceToken((start, end), spec.Kind, spec.Description);
                continue;
            }

            if (spec.Kind is TokenKind.Label or TokenKind.Variable)
            {
                foreach (Match name in Regex.Matches(value, @"\b[A-Za-z_]\w*\b"))
                    yield return new SourceToken((operand.Start + name.Index, operand.Start + name.Index + name.Length),
                        spec.Kind, spec.Description);
                continue;
            }

            yield return new SourceToken(operand, spec.Kind, spec.Description);
        }
    }

    private static (TokenKind Kind, string Description)? OperandKind(string opcode) => opcode switch
    {
        "ldarg" or "ldarg.s" or "ldarga" or "ldarga.s" or "starg" or "starg.s" =>
            (TokenKind.Variable, "Parameter name or index"),
        "ldloc" or "ldloc.s" or "ldloca" or "ldloca.s" or "stloc" or "stloc.s" =>
            (TokenKind.Variable, "Local variable name or index"),
        "box" or "unbox.any" or "castclass" or "isinst" or "initobj" or "sizeof" or "newarr" =>
            (TokenKind.Type, "Type name"),
        "ldfld" or "ldflda" or "stfld" or "ldsfld" or "ldsflda" or "stsfld" => (TokenKind.Field, "Field reference"),
        "call" or "callvirt" or "newobj" => (TokenKind.Method, "Method or constructor reference"),
        _ when opcode == "switch" || IsBranchOpcode(opcode) => (TokenKind.Label, "Label in this IL block"),
        _ => null
    };

    public static (string Documentation, (int Start, int End) Span)? DocumentationAt(
        IlStatement block, string text, int offset, SemanticModel? model = null)
    {
        var token = SourceTokens(block, text).FirstOrDefault(token => offset >= token.Span.Start && offset < token.Span.End);
        if (token is null)
            return null;

        var name = text[token.Span.Start..token.Span.End];
        var header = $"`{name}`";
        if (token.Kind == TokenKind.Opcode && RuntimeOpcodes.TryGetValue(name, out var opcode))
        {
            return ($"{header} — CIL instruction\n\nStack: `{opcode.StackBehaviourPop}` → `{opcode.StackBehaviourPush}`.  \n"
                + $"Operand: {token.Description ?? opcode.OperandType.ToString()}.", token.Span);
        }

        if (token.Kind == TokenKind.Variable && model?.ResolveName(block, name).Symbol is
            { Kind: SymbolKind.Parameter or SymbolKind.Local, Type: { } type })
        {
            return ($"{header}: `{type.Display}` — {token.Description}", token.Span);
        }

        var description = token.Description ?? $"IL {token.Kind.ToString().ToLowerInvariant()}";
        return ($"{header} — {description}", token.Span);
    }

    public static IEnumerable<CompletionItem> GetItems(string text, int offset, CompilationUnit? current,
        IEnumerable<CompilationUnit> units, IReadOnlyList<string> assemblies, SemanticModel? model = null)
    {
        var line = At(text, offset);
        if (line.Kind == Position.None)
            return [];
        if (line.Kind == Position.Opcode)
        {
            var before = text[..line.TokenStart];
            var end = offset;
            while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] is '_' or '.'))
                end++;
            var start = new OmniSharp.Extensions.LanguageServer.Protocol.Models.Position(
                before.Count(c => c == '\n'), line.TokenStart - before.LastIndexOf('\n') - 1);
            var range = new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range(start,
                new OmniSharp.Extensions.LanguageServer.Protocol.Models.Position(start.Line, start.Character + end - line.TokenStart));
            return OpcodeItems(line.Prefix).Select(item => item with
            {
                TextEdit = new TextEdit { Range = range, NewText = item.Label + (end < text.Length && char.IsWhiteSpace(text[end]) && text[end] is not '\r' and not '\n' ? "" : " ") }
            });
        }

        var opcode = line.Opcode!.ToLowerInvariant();
        var memberKind = opcode switch
        {
            "call" or "callvirt" => CompletionItemKind.Method,
            "newobj" => CompletionItemKind.Constructor,
            "ldfld" or "ldflda" or "stfld" or "ldsfld" or "ldsflda" or "stsfld" => CompletionItemKind.Field,
            _ => (CompletionItemKind?)null
        };
        if (memberKind is { } kind && StaticMemberCompletion.TryGetTypeName(text, offset, out var typeName))
        {
            if (model is null)
                return [];
            var type = model.ResolveName(null, NameText.LastSegment(typeName)).Symbol?.Type;
            if (type is null)
                return [];
            var access = opcode switch
            {
                "callvirt" or "ldfld" or "ldflda" or "stfld" => MemberAccessKind.Instance,
                "ldsfld" or "ldsflda" or "stsfld" => MemberAccessKind.Static,
                _ => MemberAccessKind.All
            };
            return model.GetMembers(type, access).Members.Where(member => !member.IsExtension && member.Kind == (kind switch
                {
                    CompletionItemKind.Field => SymbolKind.Field,
                    CompletionItemKind.Constructor => SymbolKind.Constructor,
                    _ => SymbolKind.Method
                }))
                .Select(member => kind == CompletionItemKind.Constructor ? ".ctor" : member.Name)
                .Distinct(StringComparer.Ordinal)
                .Select(name => new CompletionItem { Label = name, Kind = kind, Detail = "IL member operand" });
        }

        if (memberKind is not null || opcode is "box" or "unbox.any" or "castclass" or "isinst"
                or "initobj" or "sizeof" or "newarr" or "constrained.")
        {
            return GenericTypeCompletion.VisibleTypeItems(current, units, assemblies).Select(item => memberKind is null
                ? item
                : item with { InsertText = item.Label + "::", Detail = "IL member declaring type" });
        }

        return OperandItems(opcode, line.Labels, ParametersBefore(text, line.BlockStart), LocalsBefore(text, line.BlockStart));
    }
}

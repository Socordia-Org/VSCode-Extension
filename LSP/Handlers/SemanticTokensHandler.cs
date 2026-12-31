using System.Collections.Immutable;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Expressions;
using Socordia.CodeAnalysis.AST.Patterns;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.CodeAnalysis.AST.TypeNames;
using Socordia.LSP.Core;
using Socordia.Semantics;
using Socordia.Semantics.Library;
using Socordia.Semantics.Symbols;
using SymbolKind = Socordia.Semantics.Symbols.SymbolKind;

namespace Socordia.LSP.Handlers;

public class SemanticTokensHandler(BufferManager bufferManager, Workspace workspace) : SemanticTokensFullHandlerBase
{
    // The token types the server reports. Their order is part of the legend, so the indexes below must match it.
    public static readonly string[] TokenTypes = ["function", "class", "macro", "type", "keyword", "property", "variable", "label"];

    private const int FunctionToken = 0;
    private const int ClassToken = 1;
    private const int MacroToken = 2;
    private const int TypeToken = 3;
    private const int KeywordToken = 4;
    private const int PropertyToken = 5;
    private const int VariableToken = 6;
    private const int LabelToken = 7;

    // The primitive types of the language. The grammar already gives them their color, so a library type of the same
    // name must not take it away.
    private static readonly HashSet<string> LanguageTypes = new(StringComparer.Ordinal)
    {
        "i8", "u8", "i16", "u16", "i32", "u32", "i64", "u64", "f16", "f32", "f64", "char", "string", "bool", "obj",
        "none", "decimal", "SELF"
    };

    public override Task<SemanticTokens?> Handle(SemanticTokensParams request, CancellationToken cancellationToken)
    {
        var uri = request.TextDocument.Uri;
        var buffer = bufferManager.GetBuffer(uri);

        if (buffer is null)
            return Task.FromResult<SemanticTokens?>(null);

        var model = workspace.Semantics.ModelFor(buffer, cancellationToken: cancellationToken);
        var text = buffer.Document.Text;
        var tokens = new List<(int Line, int Character, int Length, int Type)>();

        // The same name can be reached twice, for example through a macro that expands its own template.
        var painted = new HashSet<(int Offset, int Length)>();

        var ilBlocks = AstTraversal.Descendants(buffer.Declarations).OfType<IlStatement>().ToArray();
        var ilSpans = ilBlocks.SelectMany(block => block.Instructions)
            .Select(instruction => (instruction.Offset, instruction.End)).ToArray();

        void Add(int offset, int length, int type, bool inlineIl = false)
        {
            if (offset < 0 || length <= 0 || offset + length > text.Length)
                return;

            if ((!inlineIl && ilSpans.Any(span => span.Offset < offset + length && span.End > offset))
                || !painted.Add((offset, length)))
                return;

            var start = workspace.RangeOf(buffer, (offset, offset + length)).Start;
            tokens.Add((start.Line, start.Character, length, type));
        }

        // Adds a keyword only when the text at that offset really is the keyword. Expanded macro bodies can carry
        // spans from the macro's own file, and the text check keeps those from being painted here.
        void AddKeyword(int offset, string keyword, int type)
        {
            if (offset < 0 || offset + keyword.Length > text.Length)
                return;

            if (string.CompareOrdinal(text, offset, keyword, 0, keyword.Length) != 0)
                return;

            Add(offset, keyword.Length, type);
        }

        // Adds the first whole-word occurrence of a name at or after the given offset.
        void AddName(int from, int limit, string name, int type)
        {
            var offset = FindWord(text, name, from, limit);
            if (offset is not null)
                Add(offset.Value, name.Length, type);
        }

        foreach (var block in ilBlocks)
        {
            if (block.Span is { } span)
                AddKeyword(span.Start, "il", KeywordToken);
            foreach (var token in IlCompletion.SourceTokens(block, text))
            {
                Add(token.Span.Start, token.Span.End - token.Span.Start, token.Kind switch
                {
                    IlCompletion.TokenKind.Opcode => KeywordToken,
                    IlCompletion.TokenKind.Label => LabelToken,
                    IlCompletion.TokenKind.Variable => VariableToken,
                    IlCompletion.TokenKind.Type => TypeToken,
                    IlCompletion.TokenKind.Method => FunctionToken,
                    _ => PropertyToken
                }, inlineIl: true);
            }
        }

        foreach (var declaration in buffer.Declarations.Children.OfType<Declaration>())
        {
            if (declaration.Span is not { } span)
                continue;

            switch (declaration)
            {
                // `unit` and `unit_group` declare a type: the keyword stays a keyword, the declared name becomes a type.
                case UnitDeclaration unit:
                    AddKeyword(span.Start, "unit", KeywordToken);
                    AddName(span.Start + "unit".Length, span.End, unit.Name, TypeToken);
                    break;

                case UnitGroupDeclaration group:
                    AddKeyword(span.Start, "unit_group", KeywordToken);
                    AddName(span.Start + "unit_group".Length, span.End, group.Name, TypeToken);
                    break;
            }
        }

        // A type or a function is painted where its name is written, not only at the declaration, so a call like
        // `Point::new(...)` or `point.Deconstruct(...)` reads the way it does in C#. Comments and literals are not
        // code, so their text stays plain.
        var includedMixins = IncludedMixins(buffer).ToList();

        // The name of an `includes` clause is the mixin, whatever else the document carries under that name: a mixin
        // can contribute a member of its own name, as `Shout` does. Painted first, so the member cannot take it.
        foreach (var (name, start) in includedMixins)
        {
            Add(start, name.Length, ClassToken);
        }

        var locallyDeclared = DeclaredNames(buffer);

        foreach (var (name, type) in locallyDeclared)
        {
            foreach (var (start, end) in TextSearch.FindWords(text, name))
            {
                Add(start, end - start, type);
            }
        }

        // A name that no open document declares can still be a type of a referenced library, and a call on it a member
        // of that type. The semantic model resolves the type and asks it for its members.
        var assemblies = workspace.AssembliesFor(buffer.Document.Name).ToList();

        // An identifier inside an expression often carries no span of its own, so a member is painted where its name
        // stands in the text, the same way a name of the document is. Only members reflected from a library reach
        // these sets, so a source member and an unknown name keep the color they already have.
        HashSet<string> libraryMembers = new(StringComparer.Ordinal);
        HashSet<string> libraryValues = new(StringComparer.Ordinal);

        TypeSymbol? ReceiverTypeOf(BinaryOperatorExpression access)
        {
            if (access.Operator == "::")
            {
                if (TypeNameOf(access.Left) is not { } type)
                    return null;

                return model.ResolveName(access.Left, type).Symbol?.Type;
            }

            return model.GetTypeInfo(access.Left).Type;
        }

        void PaintLibraryMember(BinaryOperatorExpression access, string name, bool isCall)
        {
            // `new` is a keyword of the language, not a name of the library.
            if (isCall && name == "new")
                return;

            var receiver = ReceiverTypeOf(access);
            if (receiver is null)
                return;

            var kind = access.Operator == "::" ? MemberAccessKind.Static : MemberAccessKind.Instance;
            var members = model.GetMembers(receiver, kind).Members
                .Where(member => member.Name == name && member.Declaration is null);

            foreach (var member in members)
            {
                if (isCall && member.Kind == SymbolKind.Method)
                    libraryMembers.Add(name);
                else if (!isCall && member.Kind is SymbolKind.Property or SymbolKind.Field)
                    libraryValues.Add(name);
            }
        }

        HashSet<string> libraryTypes = new(StringComparer.Ordinal);

        foreach (var node in AstTraversal.Descendants(buffer.Declarations))
        {
            // The `includes` clause keeps its names in a list of its own, not among the children of the declaration, so
            // a mixin of a library is reached through the declaration that includes it.
            var names = node switch
            {
                SimpleTypeName simple => new[] { simple.Name },
                BinaryOperatorExpression { Operator: "::" } access when TypeNameOf(access.Left) is { } type =>
                    [type],
                _ => []
            };

            foreach (var name in names)
            {
                // A primitive takes its color from the grammar, and a name of the document from the declarations above.
                if (LanguageTypes.Contains(name) || locallyDeclared.ContainsKey(name))
                    continue;

                var symbol = model.ResolveName(node, name).Symbol;
                if (symbol is not { Kind: SymbolKind.Type, Type: { Kind: not TypeSymbolKind.Primitive and not TypeSymbolKind.Unknown } })
                    continue;

                libraryTypes.Add(name);
            }
        }

        // A mixin that an `includes` clause names is a type whether it stands in this document or in a library, which
        // the type index need not know: the standard mixins come from a library the project does not list as its own.
        foreach (var (name, _) in includedMixins)
        {
            if (!LanguageTypes.Contains(name))
                libraryTypes.Add(name);
        }

        foreach (var access in AstTraversal.Descendants(buffer.Declarations).OfType<BinaryOperatorExpression>())
        {
            if (access.Operator is not ("." or "::"))
                continue;

            switch (access.Right)
            {
                case CallExpression call:
                    PaintLibraryMember(access, call.Callee.Name, isCall: true);
                    break;
                case Identifier value:
                    PaintLibraryMember(access, value.Name, isCall: false);
                    break;
            }
        }

        // A free function of a library stands in the `Globals` type of its module, which the document has to import.
        var imports = ModuleNames.NamespacesOf(buffer, assemblies).ToList();
        HashSet<string> freeFunctions = new(StringComparer.Ordinal);

        if (imports.Count > 0 && assemblies.Count > 0)
        {
            foreach (var call in AstTraversal.Descendants(buffer.Declarations).OfType<CallExpression>())
            {
                // A member is handled above; here only a name that stands on its own is left.
                if (call.Parent is BinaryOperatorExpression { Operator: "." or "::" } access
                    && ReferenceEquals(access.Right, call))
                    continue;

                if (!locallyDeclared.ContainsKey(call.Callee.Name))
                    freeFunctions.Add(call.Callee.Name);
            }

            freeFunctions.RemoveWhere(name => !model.GetFunctionOverloads(name, imports).Any());
        }

        foreach (var name in libraryTypes)
        {
            foreach (var (start, end) in TextSearch.FindWords(text, name))
            {
                Add(start, end - start, ClassToken);
            }
        }

        foreach (var name in libraryValues)
        {
            foreach (var (start, end) in TextSearch.FindWords(text, name))
            {
                Add(start, end - start, PropertyToken);
            }
        }

        foreach (var name in libraryMembers.Concat(freeFunctions))
        {
            foreach (var (start, end) in TextSearch.FindWords(text, name))
            {
                Add(start, end - start, FunctionToken);
            }
        }

        // `yield` introduces a suspension point of an iterator. Painting it keeps the keyword's color even where a
        // surrounding name or macro template would otherwise take it.
        foreach (var statement in AstTraversal.Descendants(buffer.Declarations).OfType<YieldStatement>())
        {
            if (statement.Span is { } span)
                AddKeyword(span.Start, "yield", KeywordToken);
        }

        // `unit` in a type position, as in `x: unit A`, is the unit type and not the `unit` declaration keyword.
        foreach (var unitType in AstTraversal.Descendants(buffer.Declarations).OfType<UnitTypeName>())
        {
            if (unitType.Span is not { } span)
                continue;

            AddKeyword(span.Start, "unit", TypeToken);
            AddName(span.Start + "unit".Length, span.End, unitType.Unit.Name, TypeToken);
        }

        // A pattern binding reads as a variable, both at the pattern and where the arm or `is` body uses it.
        var patternBindings = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pattern in AstTraversal.Descendants(buffer.Declarations).OfType<Pattern>())
        foreach (var binding in PatternScopes.Bindings(pattern))
            patternBindings.Add(binding.Name);

        foreach (var name in patternBindings)
        {
            foreach (var (start, end) in TextSearch.FindWords(text, name))
            {
                Add(start, end - start, VariableToken);
            }
        }

        return Task.FromResult<SemanticTokens?>(new SemanticTokens { Data = Encode(tokens).ToImmutableArray() });
    }

    // The type a `::` names, as the last segment of a possibly qualified path: `System.IO.BinaryReader` is the library
    // type `BinaryReader`.
    // The mixins the `includes` clauses of the document name, with the offset of the name. They hang off the
    // declaration in a list of their own, so the walk over the children does not reach them.
    private static IEnumerable<(string Name, int Start)> IncludedMixins(CompilationUnit unit) =>
        AstTraversal.Descendants(unit.Declarations)
            .SelectMany(node => node switch
            {
                ClassDeclaration type => type.Includes,
                ImplementationDeclaration implementation => implementation.Includes,
                _ => []
            })
            .Where(reference => reference.Span is not null)
            .Select(reference => (reference.Name, reference.Span!.Value.Start));

    private static string? TypeNameOf(AstNode left)
    {
        var path = ModuleNames.PathOf(left);

        return path.Length == 0 ? null : NameText.LastSegment(path);
    }

    // The names the document declares and the way the editor shows them: a type reads as `class`, a function and a
    // method as `function`, a macro as `macro`. A local and a field keep the color of the editor's own grammar, and a
    // unit is painted at its declaration, where its `unit` keyword is known too.
    private static Dictionary<string, int> DeclaredNames(CompilationUnit unit)
    {
        var names = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var declaration in unit.Declarations.ThisAndDescendents.OfType<Declaration>())
        {
            if (TokenIndexOf(declaration) is not { } type)
                continue;

            if (Workspace.NameOf(declaration) is { Length: > 0 } name)
                names.TryAdd(name, type);
        }

        return names;
    }

    private static int? TokenIndexOf(Declaration declaration) => declaration switch
    {
        FunctionDefinition => FunctionToken,
        MacroDeclaration => MacroToken,
        ClassDeclaration or EnumDeclaration or UnionDeclaration
            or DelegateDeclaration or TypeAliasDeclaration or BitFieldDeclaration or MixinDeclaration => ClassToken,
        _ => null
    };

    // Finds a whole-word match of the name between the given offsets, so `len` does not match inside `length`.
    private static int? FindWord(string text, string name, int from, int limit)
    {
        if (name.Length == 0)
            return null;

        var offset = Math.Max(from, 0);
        var end = Math.Min(limit, text.Length);

        while (offset + name.Length <= end)
        {
            var found = text.IndexOf(name, offset, StringComparison.Ordinal);

            if (found < 0 || found + name.Length > end)
                return null;

            if (IsWordBoundary(text, found - 1) && IsWordBoundary(text, found + name.Length))
                return found;

            offset = found + 1;
        }

        return null;
    }

    private static bool IsWordBoundary(string text, int index) =>
        index < 0 || index >= text.Length || !TextSearch.IsIdentifierPart(text[index]);

    // The protocol encodes each token relative to the previous one: a line delta, then a column delta on the same line.
    private static IEnumerable<int> Encode(List<(int Line, int Character, int Length, int Type)> tokens)
    {
        var previousLine = 0;
        var previousCharacter = 0;

        foreach (var token in tokens.OrderBy(t => t.Line).ThenBy(t => t.Character))
        {
            var deltaLine = token.Line - previousLine;
            var deltaStart = deltaLine == 0 ? token.Character - previousCharacter : token.Character;

            yield return deltaLine;
            yield return deltaStart;
            yield return token.Length;
            yield return token.Type;
            yield return 0;

            previousLine = token.Line;
            previousCharacter = token.Character;
        }
    }

    protected override SemanticTokensRegistrationOptions CreateRegistrationOptions(SemanticTokensCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new SemanticTokensRegistrationOptions
        {
            DocumentSelector = TextDocumentSyncHandler.DocumentSelector,
            Legend = new SemanticTokensLegend
            {
                TokenTypes = new Container<SemanticTokenType>([.. TokenTypes.Select(t => new SemanticTokenType(t))]),
                TokenModifiers = []
            },
            Full = true
        };
    }
}

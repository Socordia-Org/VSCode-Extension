using System.Collections.Immutable;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Declarations.DU;
using Socordia.CodeAnalysis.AST.TypeNames;
using Socordia.LSP.Core;

namespace Socordia.LSP.Handlers;

public class SemanticTokensHandler(BufferManager bufferManager, Workspace workspace) : SemanticTokensFullHandlerBase
{
    // The token types the server reports. Their order is part of the legend, so the indexes below must match it.
    public static readonly string[] TokenTypes = ["function", "class", "macro", "type", "keyword"];

    private const int FunctionToken = 0;
    private const int ClassToken = 1;
    private const int MacroToken = 2;
    private const int TypeToken = 3;
    private const int KeywordToken = 4;

    public override Task<SemanticTokens?> Handle(SemanticTokensParams request, CancellationToken cancellationToken)
    {
        var uri = request.TextDocument.Uri;
        var buffer = bufferManager.GetBuffer(uri);

        if (buffer is null)
            return Task.FromResult<SemanticTokens?>(null);

        var text = buffer.Document.Text;
        var tokens = new List<(int Line, int Character, int Length, int Type)>();

        // The same name can be reached twice, for example through a macro that expands its own template.
        var painted = new HashSet<(int Offset, int Length)>();

        void Add(int offset, int length, int type)
        {
            if (offset < 0 || length <= 0 || offset + length > text.Length)
                return;

            if (!painted.Add((offset, length)))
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
        foreach (var (name, type) in DeclaredNames(buffer))
        {
            foreach (var (start, end) in TextSearch.FindWords(text, name))
            {
                Add(start, end - start, type);
            }
        }

        // `unit` in a type position, as in `x: unit A`, is the unit type and not the `unit` declaration keyword.
        foreach (var unitType in Descendants(buffer.Declarations).OfType<UnitTypeName>())
        {
            if (unitType.Span is not { } span)
                continue;

            AddKeyword(span.Start, "unit", TypeToken);
            AddName(span.Start + "unit".Length, span.End, unitType.Unit.Name, TypeToken);
        }

        return Task.FromResult<SemanticTokens?>(new SemanticTokens { Data = Encode(tokens).ToImmutableArray() });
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
        ClassDeclaration or EnumDeclaration or UnionDeclaration or DiscriminatedUnionDeclaration
            or DelegateDeclaration or TypeAliasDeclaration or BitFieldDeclaration => ClassToken,
        _ => null
    };

    private static IEnumerable<AstNode> Descendants(AstNode node)
    {
        foreach (var child in node.Children)
        {
            if (child is null)
                continue;

            yield return child;

            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }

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
        index < 0 || index >= text.Length || !(char.IsLetterOrDigit(text[index]) || text[index] == '_');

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

using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Expressions;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.CodeAnalysis.AST.Statements.Loops;
using Socordia.CodeAnalysis.AST.TypeNames;
using Socordia.CodeAnalysis.Parsing;
using Socordia.Semantics.Symbols;

namespace Socordia.LSP.Core;

internal sealed class SymbolReferences(Workspace workspace, CancellationToken cancellationToken, BufferManager? buffers = null)
{
    private static readonly StringComparer Paths = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    private readonly Dictionary<CompilationUnit, List<Token>> _tokens = new(ReferenceEqualityComparer.Instance);

    internal sealed record Occurrence(CompilationUnit Unit, (int Start, int End) Span)
    {
        public Location ToLocation(Workspace workspace) => new()
        {
            Uri = DocumentUri.FromFileSystemPath(Unit.Document.Name),
            Range = workspace.RangeOf(Unit, Span)
        };
    }

    internal sealed record Target(string Name, Occurrence Declaration, bool IsLocal);
    internal sealed record Selection(Occurrence Occurrence, Target Target);

    public Selection? At(CompilationUnit unit, Position position)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var text = unit.Document.Text;
        var offset = Workspace.OffsetAt(text, position);
        if (!IsCurrent(unit) || TextSearch.IsInTriviaOrLiteral(text, offset) || TextSearch.WordAt(text, offset) is not { } span)
            return null;

        workspace.OpenProjectNeighborhood(unit.Document.Name);
        var name = text[span.Start..span.End];
        return BindingsIn(unit, name, span).SingleOrDefault();
    }

    public Target? ForDeclaration(CompilationUnit unit, Declaration declaration, string name)
    {
        workspace.OpenProjectNeighborhood(unit.Document.Name);
        var model = workspace.Semantics.ModelFor(unit, cancellationToken: cancellationToken);
        return TargetOf(model.GetSymbolInfo(declaration).Symbol, name);
    }

    public IEnumerable<Occurrence> Find(Target target, bool includeDeclaration, CompilationUnit? onlyIn = null)
    {
        if (!IsCurrent(target.Declaration.Unit))
            yield break;

        if (includeDeclaration && (onlyIn is null || SameDocument(onlyIn, target.Declaration.Unit)))
            yield return target.Declaration;

        var path = target.Declaration.Unit.Document.Name;
        if (onlyIn is null && !target.IsLocal)
            workspace.OpenProjectNeighborhood(path);

        var units = onlyIn is not null ? [onlyIn]
            : target.IsLocal ? [target.Declaration.Unit]
            : workspace.ReferenceUnitsFor(path);

        foreach (var unit in units.DistinctBy(unit => unit.Document.Name, Paths)
                     .OrderBy(unit => unit.Document.Name, Paths))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsCurrent(unit) || !unit.Document.Text.Contains(target.Name, StringComparison.Ordinal))
                continue;

            foreach (var match in BindingsIn(unit, target.Name, includeDeclarations: false))
            {
                if (SameOccurrence(match.Target.Declaration, target.Declaration)
                    && !SameOccurrence(match.Occurrence, target.Declaration))
                    yield return match.Occurrence;
            }
        }
    }

    private IEnumerable<Selection> BindingsIn(CompilationUnit unit, string name, (int, int)? onlyAt = null,
        bool includeDeclarations = true)
    {
        var model = workspace.Semantics.ModelFor(unit, cancellationToken: cancellationToken);
        var binder = new ReferenceSymbolBinder(model);
        var declared = new Dictionary<(int, int), List<AstNode>>();
        var references = new Dictionary<(int, int), List<AstNode>>();
        var visited = new HashSet<AstNode>(ReferenceEqualityComparer.Instance);
        foreach (var node in NodesIn(unit.Declarations, visited))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (DeclarationName(node) == name && DeclarationSpan(unit, node, name) is { } declaration
                && (onlyAt is null || onlyAt == declaration))
                Add(declared, declaration, node);
            if (ReferenceSpan(unit, node, name) is { } reference && (onlyAt is null || onlyAt == reference))
                Add(references, reference, node);
        }

        var positions = includeDeclarations ? declared.Keys.Concat(references.Keys).Distinct() : references.Keys;
        foreach (var span in positions.OrderBy(span => span.Item1))
        {
            // A declaration token can also be represented by an identifier in the AST, but is never a use.
            if (!includeDeclarations && declared.ContainsKey(span))
                continue;

            var symbols = declared.TryGetValue(span, out var declarations)
                ? declarations.Select(node => model.GetSymbolInfo(node).Symbol)
                : references[span].Select(node => binder.Bind(node, name));
            var targets = symbols.Select(symbol => TargetOf(symbol, name)).ToArray();
            if (targets is [ { } target, .. ] && targets.All(other => other is not null
                    && SameOccurrence(target.Declaration, other.Declaration)))
                yield return new Selection(new Occurrence(unit, span), target);
        }
    }

    private static void Add(Dictionary<(int, int), List<AstNode>> map, (int, int) span, AstNode node)
    {
        if (!map.TryGetValue(span, out var nodes))
            map[span] = nodes = [];
        nodes.Add(node);
    }

    private Target? TargetOf(Symbol? symbol, string name)
    {
        if (symbol is not { IsGenerated: false, Declaration: { Origin: null } declaration } || symbol.Name != name
            || DeclarationName(declaration) != name)
            return null;

        // Some semantic member candidates report the receiver's unit, not the unit of the implementation block.
        var unit = ReferenceEquals(symbol.Unit?.Declarations, declaration.Root) ? symbol.Unit : workspace.UnitOf(declaration);
        if (unit is null || !IsCurrent(unit) || DeclarationSpan(unit, declaration, name) is not { } span)
            return null;

        var isLocal = declaration is Identifier or ParameterDeclaration
            || declaration is VariableStatement { Parent: Block and not RootBlock };
        return new Target(name, new Occurrence(unit, span), isLocal);
    }

    internal static string? DeclarationName(AstNode node) => node switch
    {
        ConstructorDefinition or DestructorDefinition or FinalizerDefinition => null,
        FunctionDefinition { Parent: PropertyDeclaration } => null,
        ModuleDeclaration or ImportStatement or ImplementationDeclaration => null,
        ParameterDeclaration parameter => parameter.Name,
        TagDeclaration tag => tag.Name,
        Declaration declaration => DeclarationNames.Of(declaration),
        Identifier identifier when IsBinding(identifier) => identifier.Name,
        _ => null
    };

    private static bool IsBinding(Identifier identifier) => identifier.HasParent &&
        (identifier.Parent is ForStatement loop && ReferenceEquals(loop.VarExpr, identifier)
         || identifier.Parent is CatchStatement @catch && ReferenceEquals(@catch.ExceptionValueName, identifier)
         || PatternScopes.DeclaringPatternOf(identifier) is not null);

    private (int, int)? DeclarationSpan(CompilationUnit unit, AstNode node, string name)
    {
        var span = node switch
        {
            FunctionDefinition function => function.Signature.Name.Span,
            MacroDeclaration macro => macro.Signature.Name.Span,
            MixinDeclaration mixin => mixin.Signature.Name.Span,
            DelegateDeclaration @delegate => @delegate.Signature.Name.Span,
            TypeAliasDeclaration alias => alias.Name.Span,
            EnumMemberDeclaration member => member.Name.Span,
            Identifier { Span: { } identifierSpan } => identifierSpan,
            Identifier { Parent: CatchStatement @catch } => HeaderName(unit, @catch, TokenType.OpenParen),
            ParameterDeclaration parameter when parameter.Span is { } parameterSpan
                => TokensIn(unit, parameterSpan).TakeWhile(token => token.Type != TokenType.Colon)
                    .LastOrDefault(token => token.Type == TokenType.Identifier) is { } token ? (token.Start, token.End) : null,
            TagDeclaration => HeaderName(unit, node, TokenType.Identifier, "tag"),
            _ when DeclarationKeyword(node) is { } keyword => HeaderName(unit, node, keyword),
            _ => null
        };
        return Spells(unit, span, name);
    }

    private static TokenType? DeclarationKeyword(AstNode node) => node switch
    {
        InterfaceDeclaration => TokenType.Interface,
        StructDeclaration => TokenType.Struct,
        ClassDeclaration => TokenType.Class,
        EnumDeclaration => TokenType.Enum,
        UnionDeclaration => TokenType.Union,
        BitFieldDeclaration => TokenType.Bitfield,
        VariableStatement => TokenType.Let,
        PropertyDeclaration => TokenType.Property,
        EventDeclaration => TokenType.Event,
        UnitDeclaration => TokenType.Unit,
        UnitGroupDeclaration => TokenType.UnitGroup,
        _ => null
    };

    private (int, int)? HeaderName(CompilationUnit unit, AstNode node, TokenType keyword, string? keywordText = null) =>
        node.Span is { } span && TokensIn(unit, span)
            .SkipWhile(token => token.Type != keyword || keywordText is not null && token.Text != keywordText).Skip(1)
            .SkipWhile(token => token.Type == TokenType.Mutable).FirstOrDefault() is { } name
            ? (name.Start, name.End) : null;

    private IEnumerable<Token> TokensIn(CompilationUnit unit, (int Start, int End) span)
    {
        if (!_tokens.TryGetValue(unit, out var tokens))
            _tokens[unit] = tokens = new Lexer().Tokenize(unit.Document);
        var first = tokens.BinarySearch(new Token(TokenType.Invalid) { Start = span.Start },
            Comparer<Token>.Create((left, right) => left.Start.CompareTo(right.Start)));
        for (var index = first >= 0 ? first : ~first; index < tokens.Count && tokens[index].End <= span.End; index++)
            yield return tokens[index];
    }

    private (int, int)? ReferenceSpan(CompilationUnit unit, AstNode node, string name)
    {
        if (node.Origin is not null)
            return null;

        var span = node switch
        {
            Identifier id when id.Name == name => id.Span,
            GenericTypeName generic when generic.Name == name && generic.Span is { } genericSpan =>
                TokensIn(unit, genericSpan).TakeWhile(token => token.Type is TokenType.Identifier or TokenType.Dot)
                    .LastOrDefault() is { } token ? (token.Start, token.End) : null,
            SimpleTypeName simple when simple is not GenericTypeName && simple.Name == name => simple.Span,
            MixinReference mixin when mixin.Name == name && mixin.Span is { } mixinSpan =>
                (mixinSpan.Start, mixinSpan.Start + name.Length),
            _ => null
        };
        return Spells(unit, span, name);
    }

    private static (int, int)? Spells(CompilationUnit unit, (int Start, int End)? span, string name) =>
        span is { } value && value.Start >= 0 && value.End <= unit.Document.Text.Length
        && value.End - value.Start == name.Length && unit.Document.Text.AsSpan(value.Start, name.Length).SequenceEqual(name)
            ? span : null;

    private static IEnumerable<AstNode> NodesIn(AstNode node, HashSet<AstNode> visited)
    {
        if (!visited.Add(node))
            yield break;

        yield return node;
        var extra = node switch
        {
            ClassDeclaration type => type.Includes.Cast<AstNode>(),
            EnumDeclaration type => type.Includes,
            UnionDeclaration type => type.Includes,
            ImplementationDeclaration implementation => implementation.Includes,
            CallExpression call => call.TypeArguments,
            _ => []
        };
        foreach (var child in node.Children.Concat(extra))
        {
            if (child is not null)
                foreach (var descendant in NodesIn(child, visited))
                    yield return descendant;
        }
    }

    private bool IsCurrent(CompilationUnit unit) =>
        buffers?.GetText(DocumentUri.FromFileSystemPath(unit.Document.Name)) is not { } overlay || overlay == unit.Document.Text;

    private static bool SameDocument(CompilationUnit left, CompilationUnit right) =>
        Paths.Equals(left.Document.Name, right.Document.Name);

    private static bool SameOccurrence(Occurrence left, Occurrence right) =>
        left.Span == right.Span && SameDocument(left.Unit, right.Unit);
}

using System.Collections.Immutable;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.LSP.Core;

namespace Socordia.LSP.Handlers;

public class SemanticTokensHandler(BufferManager bufferManager, Workspace workspace) : SemanticTokensFullHandlerBase
{
    // The token types the server reports. Their order is part of the legend, so the indexes below must match it.
    public static readonly string[] TokenTypes = ["function", "class", "macro"];

    public override Task<SemanticTokens?> Handle(SemanticTokensParams request, CancellationToken cancellationToken)
    {
        var uri = request.TextDocument.Uri;
        var buffer = bufferManager.GetBuffer(uri);

        if (buffer is null)
            return Task.FromResult<SemanticTokens?>(null);

        var tokens = new List<(int Line, int Character, int Length, int Type)>();
        foreach (var declaration in buffer.Declarations.Children.OfType<Declaration>())
        {
            var name = Workspace.NameOf(declaration);
            if (name is null || declaration.Span is not { } span)
                continue;

            var start = workspace.RangeOf(buffer.Document.Name, (span.Start, span.Start + name.Length)).Start;
            tokens.Add((start.Line, start.Character, name.Length, TypeIndexOf(declaration)));
        }

        return Task.FromResult<SemanticTokens?>(new SemanticTokens { Data = Encode(tokens).ToImmutableArray() });
    }

    private static int TypeIndexOf(Declaration declaration) => declaration switch
    {
        FunctionDefinition => 0,
        MacroDeclaration => 2,
        _ => 1
    };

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
                TokenTypes = TokenTypes.Select(t => new SemanticTokenType(t)).ToArray(),
                TokenModifiers = []
            },
            Full = true
        };
    }
}

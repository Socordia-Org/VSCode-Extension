using Newtonsoft.Json.Linq;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;

namespace Socordia.LSP.Handlers;

// Shows the number of uses above every declaration, like the C# extension does. The count is looked up when the
// editor asks for it (`resolve`) and not with the lens itself, so a large document stays cheap to open.
public class CodeLensHandler(BufferManager bufferManager, Workspace workspace, UiCulture ui,
    AnalysisSettings settings) : CodeLensHandlerBase
{
    // The editor opens the result under this command of the extension, which converts the arguments to the editor's
    // own types before it runs `editor.action.showReferences`.
    private const string ShowReferences = "socordia.showReferences";

    public override Task<CodeLensContainer?> Handle(CodeLensParams request, CancellationToken cancellationToken)
    {
        var uri = request.TextDocument.Uri;
        var buffer = bufferManager.GetBuffer(uri);

        // The editor switches the count off in its settings; then the document gets no lens at all.
        if (buffer is null || !settings.ReferencesCodeLens)
            return Task.FromResult<CodeLensContainer?>(new CodeLensContainer());

        CodeLens[] lenses =
        [
            .. Declarations(buffer)
                .Select(declaration => new { Declaration = declaration, Name = Workspace.NameOf(declaration) })
                .Where(entry => entry.Name is not null && entry.Declaration.Span is not null)
                .Select(entry => new CodeLens
                {
                    Range = workspace.RangeOf(buffer, entry.Declaration.Span!.Value),
                    Data = new JObject
                    {
                        ["name"] = entry.Name,
                        ["uri"] = uri.ToString(),
                        // Offsets instead of a range, so resolving does not have to look the declaration up again.
                        ["span"] = entry.Declaration.Span!.Value.Start
                    }
                })
        ];

        return Task.FromResult<CodeLensContainer?>(new CodeLensContainer(lenses));
    }

    public override Task<CodeLens> Handle(CodeLens request, CancellationToken cancellationToken)
    {
        var (uri, name, start) = Read(request.Data);

        if (name is null || uri is null || bufferManager.GetBuffer(uri) is not { } buffer)
            return Task.FromResult(request);

        var declaration = Declarations(buffer)
            .FirstOrDefault(node => node.Span is { } span && span.Start == start);

        if (declaration is null)
            return Task.FromResult(request);

        var own = Workspace.NameOf(declaration) == name && workspace.SpanOfName(buffer, declaration, name) is { } ownSpan
            ? (buffer.Document.Name, ownSpan)
            : ((string Document, (int Start, int End) Span)?)null;

        var declarations = own is null ? workspace.FindReferencesTo(name) : [.. workspace.FindReferencesTo(name), own.Value];
        var usages = workspace.FindUsages(name, declarations).ToArray();

        Location[] locations =
        [
            .. usages.Select(usage => new Location
            {
                Uri = DocumentUri.FromFileSystemPath(usage.Document),
                Range = workspace.RangeOf(usage.Document, usage.Span)
            })
        ];

        // The lens carries the definition to open and the places to list. The command arguments are plain values; the
        // extension turns them into the editor's types, because `editor.action.showReferences` only accepts those.
        var resolved = new CodeLens
        {
            Range = request.Range,
            Data = request.Data,
            Command = new Command
            {
                Title = ui.References(usages.Length),
                Name = ShowReferences,
                Arguments = new JArray
                {
                    uri.ToString(),
                    request.Range.Start.Line,
                    request.Range.Start.Character,
                    JArray.FromObject(locations.Select(location => new JObject
                    {
                        ["uri"] = location.Uri.ToString(),
                        ["startLine"] = location.Range.Start.Line,
                        ["startCharacter"] = location.Range.Start.Character,
                        ["endLine"] = location.Range.End.Line,
                        ["endCharacter"] = location.Range.End.Character
                    }))
                }
            }
        };

        return Task.FromResult(resolved);
    }

    private static (DocumentUri? Uri, string? Name, int Start) Read(JToken? data)
    {
        if (data is not JObject json)
            return (null, null, -1);

        var uri = json.Value<string>("uri") is { Length: > 0 } text ? DocumentUri.From(text) : null;

        return (uri, json.Value<string>("name"), json.Value<int?>("span") ?? -1);
    }

    // Every declaration of the document, members included, in the order they stand in the text.
    private static IEnumerable<Declaration> Declarations(CompilationUnit buffer) =>
        buffer.Declarations.ThisAndDescendents.OfType<Declaration>();

    protected override CodeLensRegistrationOptions CreateRegistrationOptions(CodeLensCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new CodeLensRegistrationOptions
        {
            DocumentSelector = TextDocumentSyncHandler.DocumentSelector,
            // The count is filled in when the editor asks for it, not with the lens itself.
            ResolveProvider = true
        };
    }
}

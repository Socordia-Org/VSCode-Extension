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

    // The extension forwards this command to `socordia.lsp.runTest` on the server, which runs `dotnet test`.
    private const string RunTest = "socordia.runTest";

    // The extension forwards this command to `socordia.lsp.runProgram` on the server, which runs `dotnet run`.
    private const string RunProgram = "socordia.runProgram";

    // The extension starts the debug session for the program, so the server only offers the lens.
    private const string DebugProgram = "socordia.debugProgram";

    public override Task<CodeLensContainer?> Handle(CodeLensParams request, CancellationToken cancellationToken)
    {
        var uri = request.TextDocument.Uri;
        var buffer = bufferManager.GetBuffer(uri);

        // Both lens kinds are switches of the editor; when both are off the document gets no lens at all.
        if (buffer is null || (!settings.ReferencesCodeLens && !settings.TestsCodeLens))
            return Task.FromResult<CodeLensContainer?>(new CodeLensContainer());

        List<CodeLens> lenses = [];

        if (settings.TestsCodeLens)
        {
            lenses.AddRange(Declarations(buffer)
                .Where(IsTestDeclaration)
                .Select(declaration => new { Declaration = declaration, Filter = TestFilterOf(declaration) })
                .Where(entry => entry.Filter is not null && entry.Declaration.Span is not null)
                .Select(entry => new CodeLens
                {
                    Range = workspace.RangeOf(buffer, entry.Declaration.Span!.Value),
                    Data = new JObject
                    {
                        ["kind"] = entry.Declaration is ClassDeclaration ? "test-class" : "test-method",
                        ["name"] = entry.Filter,
                        ["uri"] = uri.ToString(),
                        ["span"] = entry.Declaration.Span!.Value.Start
                    }
                }));
        }

        // The play button sits above the entry point, `main`, and starts the program of the project.
        lenses.AddRange(Declarations(buffer)
            .OfType<FunctionDefinition>()
            .Where(function => function.Signature.Name.Name == "main" && function.Span is not null)
            .SelectMany(function => new[]
            {
                new CodeLens
                {
                    Range = workspace.RangeOf(buffer, function.Span!.Value),
                    Command = new Command
                    {
                        Title = "▶ Run",
                        Name = RunProgram,
                        Arguments = new JArray { uri.ToString() }
                    }
                },
                // Debugging starts in the client, which asks the debug adapter to build and launch the program.
                new CodeLens
                {
                    Range = workspace.RangeOf(buffer, function.Span!.Value),
                    Command = new Command
                    {
                        Title = "Debug",
                        Name = DebugProgram,
                        Arguments = new JArray { uri.ToString() }
                    }
                }
            }));

        if (settings.ReferencesCodeLens)
        {
            lenses.AddRange(Declarations(buffer)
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
                }));
        }

        return Task.FromResult<CodeLensContainer?>(new CodeLensContainer(lenses));
    }

    public override Task<CodeLens> Handle(CodeLens request, CancellationToken cancellationToken)
    {
        var (kind, uri, name, start) = Read(request.Data);

        if (kind is "test-class" or "test-method")
        {
            if (uri is null || name is null)
                return Task.FromResult(request);

            var testLens = new CodeLens
            {
                Range = request.Range,
                Data = request.Data,
                Command = new Command
                {
                    Title = ui.RunTest(kind == "test-class"),
                    Name = RunTest,
                    Arguments = new JArray
                    {
                        uri.ToString(),
                        name
                    }
                }
            };

            return Task.FromResult(testLens);
        }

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

    private static (string Kind, DocumentUri? Uri, string? Name, int Start) Read(JToken? data)
    {
        if (data is not JObject json)
            return ("references", null, null, -1);

        var uri = json.Value<string>("uri") is { Length: > 0 } text ? DocumentUri.From(text) : null;

        return (json.Value<string>("kind") ?? "references", uri, json.Value<string>("name"),
            json.Value<int?>("span") ?? -1);
    }

    // MSTest marks the class with `@TestClass` and every test with `@TestMethod` (or the older `@DataTestMethod`).
    private static bool IsTestDeclaration(Declaration declaration) =>
        declaration.Annotations.Any(annotation =>
            annotation.Is("TestClass") || annotation.Is("TestMethod") || annotation.Is("DataTestMethod"));

    // The filter reaches `dotnet test --filter FullyQualifiedName~...`; a method carries its class so a name shared
    // by two test classes does not select the wrong test. A Socordia class gets its methods from an `implement` block,
    // so the owning class is read from there when the method is not written in the class body.
    private static string? TestFilterOf(Declaration declaration)
    {
        if (Workspace.NameOf(declaration) is not { Length: > 0 } name)
            return null;

        if (declaration is FunctionDefinition)
        {
            var owner = declaration.Parent switch
            {
                ClassDeclaration parent => Workspace.NameOf(parent),
                ImplementationDeclaration implementation => implementation.Target.ToString(),
                _ => null
            };

            if (owner is { Length: > 0 })
                return $"{owner}.{name}";
        }

        return name;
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

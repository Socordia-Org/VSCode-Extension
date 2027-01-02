using Newtonsoft.Json.Linq;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Socordia.LSP.Testing;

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

    // The extension opens the IL of the type or method in a read-only document beside the editor.
    private const string DecompileMember = "socordia.decompileMember";

    // The extension opens the generated mixin code of a type in a read-only preview beside the editor.
    private const string ShowGeneratedCode = "socordia.showGeneratedCode";

    // The extension asks the server for the compiler's expansion trace and opens it as a read-only report.
    private const string DebugMixinExpansion = "socordia.debugMixinTemplate";

    public override Task<CodeLensContainer?> Handle(CodeLensParams request, CancellationToken cancellationToken)
    {
        var uri = request.TextDocument.Uri;
        if (bufferManager.IsVirtual(uri))
            return Task.FromResult<CodeLensContainer?>(null);

        var buffer = bufferManager.GetBuffer(uri);

        // The lens kinds are switches of the editor; when all of them are off the document gets no lens at all.
        if (buffer is null || (!settings.ReferencesCodeLens && !settings.TestsCodeLens && !settings.GeneratedCodeLens))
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

        // Each type and each method shows its IL, the same disassembly the file command gives, limited to that member.
        // Every declaration that compiles to its own IL type gets a lens. A free function is decompiled from the
        // Globals type of its namespace, so it gets a lens too.
        // Declarations() lists members too, but a member is reached through the lens of its type, so it is skipped here.
        var members = Declarations(buffer)
            .Where(declaration => TypeNameOf(declaration) is not null)
            .SelectMany(type => type.Children.OfType<FunctionDefinition>())
            .ToHashSet(ReferenceEqualityComparer.Instance);

        // A mixin's `implement SELF` members are free-standing functions in the text, so they are matched by position.
        var mixinSpans = Declarations(buffer).OfType<MixinDeclaration>()
            .Where(mixin => mixin.Span is not null).Select(mixin => mixin.Span!.Value).ToList();
        // The mixin itself is not one of its members, so a span equal to the mixin's is kept.
        bool InMixin(Declaration declaration) =>
            declaration.Span is { } span && mixinSpans.Any(mixin => span != mixin && span.Start >= mixin.Start && span.End <= mixin.End);

        lenses.AddRange(Declarations(buffer)
            .Where(declaration => declaration.Span is not null && !members.Contains(declaration) && !InMixin(declaration))
            .SelectMany(declaration => DecompileLensesOf(buffer, uri, declaration)));

        // A mixin declaration gets a trace lens. The compiler's trace model is reused; the editor only chooses the
        // declaration and renders the returned report in a virtual document.
        if (settings.GeneratedCodeLens)
        {
            lenses.AddRange(Declarations(buffer)
                .OfType<MixinDeclaration>()
                .Where(mixin => mixin.Span is not null)
                .Select(mixin => new CodeLens
                {
                    Range = workspace.RangeOf(buffer, mixin.Span!.Value),
                    Command = new Command
                    {
                        Title = "Debug mixin template",
                        Name = DebugMixinExpansion,
                        Arguments = new JArray { uri.ToString(), mixin.Name }
                    }
                }));
        }

        // A type that includes mixins gets a lens that opens the code those mixins generated for it.
        if (settings.GeneratedCodeLens)
        {
            lenses.AddRange(Declarations(buffer)
                .Where(declaration => declaration.Span is not null && !InMixin(declaration)
                                      && MixinTargetOf(declaration) is not null && IncludesMixin(declaration))
                .Select(declaration => new CodeLens
                {
                    Range = workspace.RangeOf(buffer, declaration.Span!.Value),
                    Command = new Command
                    {
                        Title = "Show generated code",
                        Name = ShowGeneratedCode,
                        Arguments = new JArray { uri.ToString(), MixinTargetOf(declaration)! }
                    }
                }));
        }

        // A type can also receive mixins through an implementation in another file.
        if (settings.GeneratedCodeLens)
        {
            lenses.AddRange(Declarations(buffer)
                .Where(declaration => declaration.Span is not null && !InMixin(declaration)
                    && declaration is ClassDeclaration and not InterfaceDeclaration or EnumDeclaration or UnionDeclaration)
                .Select(declaration => new CodeLens
                {
                    Range = workspace.RangeOf(buffer, declaration.Span!.Value),
                    Command = new Command
                    {
                        Title = "Show expanded type",
                        Name = "socordia.showExpandedType",
                        Arguments = new JArray { uri.ToString(), MixinTargetOf(declaration)!, declaration.Span!.Value.Start }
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
                .Select(declaration => new { Declaration = declaration, Name = SymbolReferences.DeclarationName(declaration) })
                .Where(entry => entry.Name is not null && entry.Declaration.Span is not null
                    && entry.Declaration is not ParameterDeclaration)
                .Select(entry => new CodeLens
                {
                    Range = workspace.RangeOf(buffer, entry.Declaration.Span!.Value),
                    Data = new JObject
                    {
                        ["name"] = entry.Name,
                        ["uri"] = uri.ToString(),
                        // Resolve the declaration by position, not by its spelling alone.
                        ["span"] = entry.Declaration.Span!.Value.Start
                    }
                }));

            // A class or mixin that other types include or implement shows how many do. The count is resolved on demand.
            lenses.AddRange(Declarations(buffer)
                .Where(declaration => declaration is ClassDeclaration or MixinDeclaration && declaration.Span is not null
                    && !InMixin(declaration))
                .Select(declaration => new { Declaration = declaration, Name = TypeNameOf(declaration) })
                .Where(entry => entry.Name is not null)
                .Select(entry => new CodeLens
                {
                    Range = workspace.RangeOf(buffer, entry.Declaration.Span!.Value),
                    Data = new JObject
                    {
                        ["kind"] = "implementations",
                        ["name"] = entry.Name,
                        ["uri"] = uri.ToString(),
                        ["span"] = entry.Declaration.Span!.Value.Start
                    }
                }));
        }

        return Task.FromResult<CodeLensContainer?>(new CodeLensContainer(lenses));
    }

    // The IL of a type and of each of its methods. Each lens names the type, and the method when there is one, so the
    // server shows only that part of the assembly.
    private IEnumerable<CodeLens> DecompileLensesOf(CompilationUnit buffer, DocumentUri uri, Declaration declaration)
    {
        var span = declaration.Span!.Value;

        // A free function is declared at the top level, so it sits in the Globals type of its namespace. The member
        // functions of a type are reached through the type's own lens instead.
        if (declaration is FunctionDefinition free)
        {
            // The namespace is part of the name, so the lens finds the Globals of its own namespace and not another one.
            var module = ModuleNames.Of(buffer);
            var globals = string.IsNullOrEmpty(module) ? "Globals" : module + ".Globals";
            yield return DecompileLens(buffer, uri, span, globals, free.Signature.Name.Name);
            yield break;
        }

        var typeName = TypeNameOf(declaration);
        if (typeName is null)
            yield break;

        // A tag's type holds only its Evaluate method, which is the part worth showing; the whole type adds nothing.
        yield return declaration is TagDeclaration
            ? DecompileLens(buffer, uri, span, typeName, "Evaluate")
            : DecompileLens(buffer, uri, span, typeName, null);

        // A mixin's members are expanded into the types that include it, so its own type has no member to show.
        if (declaration is MixinDeclaration)
            yield break;

        // A property is compiled to its accessors, get_<Name> and set_<Name>, so its lens names the getter.
        foreach (var property in declaration.Children.OfType<PropertyDeclaration>().Where(property => property.Span is not null))
        {
            yield return DecompileLens(buffer, uri, property.Span!.Value, typeName, "get_" + property.Name);
        }

        // A method of a type is decompiled under its own name, within the type's IL.
        foreach (var method in declaration.Children.OfType<FunctionDefinition>().Where(function => function.Span is not null))
        {
            yield return DecompileLens(buffer, uri, method.Span!.Value, typeName, method.Signature.Name.Name);
        }
    }

    // The target name whose generated mixin code the lens previews, or null for a declaration that cannot include
    // mixins.
    private static string? MixinTargetOf(Declaration declaration) => declaration switch
    {
        ClassDeclaration type => type.Name,
        EnumDeclaration type => type.Name,
        UnionDeclaration type => type.Name,
        ImplementationDeclaration implementation => implementation.Target.ToString(),
        _ => null
    };

    private static bool IncludesMixin(Declaration declaration) => declaration switch
    {
        ClassDeclaration type => type.Includes.Count > 0,
        EnumDeclaration type => type.Includes.Count > 0,
        UnionDeclaration type => type.Includes.Count > 0,
        ImplementationDeclaration implementation => implementation.Includes.Count > 0,
        _ => false
    };

    // The source name of a declaration that compiles to its own IL type, or null for one that does not.
    private static string? TypeNameOf(Declaration declaration) => declaration switch
    {
        ClassDeclaration type => type.Name,
        UnionDeclaration type => type.Name,
        EnumDeclaration type => type.Name,
        UnitDeclaration type => type.Name,
        DelegateDeclaration type => type.Signature.Name.Name,
        MixinDeclaration type => type.Signature.Name.Name,
        TagDeclaration type => TagTypeNameOf(type.Name),
        _ => null
    };

    // A tag is emitted as a type named Tag plus its name in PascalCase, the rule the compiler applies to the type
    // that holds the tag's Evaluate method.
    private static string TagTypeNameOf(string name) =>
        "Tag" + string.Concat(name.Split('_', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => char.ToUpperInvariant(part[0]) + part[1..]));

    private CodeLens DecompileLens(CompilationUnit buffer, DocumentUri uri, (int Start, int End) span, string typeName, string? methodName) =>
        new()
        {
            Range = workspace.RangeOf(buffer, span),
            Command = new Command
            {
                Title = methodName is null ? "Decompile type" : "Decompile function",
                Name = DecompileMember,
                Arguments = new JArray { uri.ToString(), typeName, methodName }
            }
        };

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
                    Title = ui.WithOutcome(ui.RunTest(kind == "test-class"), TestResults.LastOutcome(name)),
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

        if (kind == "implementations")
        {
            var implementers = ImplementationHandler.ImplementersOf(workspace, uri.GetFileSystemPath(), name);
            return Task.FromResult(new CodeLens
            {
                Range = request.Range,
                Data = request.Data,
                Command = new Command
                {
                    Title = ui.Implementations(implementers.Count),
                    Name = ShowReferences,
                    Arguments = new JArray
                    {
                        uri.ToString(),
                        request.Range.Start.Line,
                        request.Range.Start.Character,
                        JArray.FromObject(implementers.Select(location => new JObject
                        {
                            ["uri"] = location.Uri.ToString(),
                            ["startLine"] = location.Range.Start.Line,
                            ["startCharacter"] = location.Range.Start.Character,
                            ["endLine"] = location.Range.End.Line,
                            ["endCharacter"] = location.Range.End.Character
                        }))
                    }
                }
            });
        }

        var declaration = Declarations(buffer).FirstOrDefault(node => node.Span?.Start == start
            && SymbolReferences.DeclarationName(node) == name);
        var finder = new SymbolReferences(workspace, cancellationToken, bufferManager);
        if (declaration is null || finder.ForDeclaration(buffer, declaration, name) is not { } target)
            return Task.FromResult(request);

        var locations = finder.Find(target, includeDeclaration: false)
            .Select(usage => usage.ToLocation(workspace)).ToArray();

        // The lens carries the definition to open and the places to list. The command arguments are plain values; the
        // extension turns them into the editor's types, because `editor.action.showReferences` only accepts those.
        var resolved = new CodeLens
        {
            Range = request.Range,
            Data = request.Data,
            Command = new Command
            {
                Title = ui.References(locations.Length),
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
        declaration.Attributes.Any(attribute =>
            attribute.Is("TestClass") || attribute.Is("TestMethod") || attribute.Is("DataTestMethod"));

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

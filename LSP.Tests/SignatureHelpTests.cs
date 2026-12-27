using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// The signature help shows a function once, with its XML doc comment below it. Elements without text of their own,
// such as `paramref`, still name what they refer to.
public class SignatureHelpTests
{
    private const string Path = @"C:\project\main.scs";

    private static async Task<SignatureHelp?> HelpAtCall(string text)
    {
        var buffers = new BufferManager();
        var parser = new DocumentParser(buffers, _ => []);
        var uri = DocumentUri.FromFileSystemPath(Path);
        buffers.AddOrUpdateBuffer(uri, parser.Parse(Path, text));
        var workspace = new Workspace(buffers);

        var lines = text.Split('\n');
        var position = new Position(lines.Length - 1, lines[^1].Length);

        return await new SignatureHelpHandler(buffers, workspace).Handle(
            new SignatureHelpParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = uri },
                Position = position
            }, CancellationToken.None);
    }

    [Fact]
    public async Task SignatureHelp_ForPrint_ShowsTheConsoleWriteOverloads()
    {
        var help = await HelpAtCall("func main() { print(");

        var signatures = help!.Signatures!.ToList();
        Assert.Contains(signatures, signature => signature.Label == "func print(value: string): none");
        Assert.All(signatures, signature => Assert.StartsWith("func print(", signature.Label, StringComparison.Ordinal));
    }

    [Fact]
    public async Task SignatureHelp_ForPrintln_ShowsTheConsoleWriteLineOverloads()
    {
        var help = await HelpAtCall("func main() { println(");

        var signatures = help!.Signatures!.ToList();
        Assert.Contains(signatures, signature => signature.Label == "func println(): none");
        Assert.Contains(signatures, signature => signature.Label == "func println(value: string): none");
        Assert.All(signatures, signature => Assert.StartsWith("func println(", signature.Label, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Signature_ShowsTheDocComment_AndNotTheSignatureTwice()
    {
        var text = """
            /// <summary>Says hello.</summary>
            /// <param name="k">The count.</param>
            func helloWorld(k: i32) -> i32 { return k; }
            func main() { helloWorld(
            """;

        var help = await HelpAtCall(text);

        Assert.NotNull(help);
        var signature = Assert.Single(help!.Signatures!);
        Assert.Equal("func helloWorld(k: i32): i32", signature.Label);

        var documentation = (signature.Documentation?.MarkupContent.Value) ?? string.Empty;
        Assert.Contains("Says hello.", documentation);
        Assert.Contains("**k**: The count.", documentation);
        Assert.DoesNotContain("func helloWorld", documentation);
    }

    // A constructor call through a generic type shows the constructor, and the type's parameters with their defaults.
    [Fact]
    public async Task ConstructorCallThroughAGenericType_ShowsTheConstructor()
    {
        var text = """
            class Cache<K, V = string> {
                constructor(size: i32) { }
            }
            func main() { let c = Cache<i32>::new(
            """;

        var help = await HelpAtCall(text);

        var signature = Assert.Single(help!.Signatures!);
        Assert.Equal("class Cache<K, V = string>(size: i32)", signature.Label);
    }

    // An include with type arguments shows the parameters of the mixin, labelled with its type parameters and defaults.
    [Fact]
    public async Task MixinInclude_ShowsTheMixinParametersAndItsDefaults()
    {
        var text = """
            mixin Holds<T, U = string>(size: i32) for class {
            }
            class Box includes Holds<i32>(
            """;

        var help = await HelpAtCall(text);

        var signature = Assert.Single(help!.Signatures!);
        Assert.Equal("mixin Holds<T, U = string>(size: i32)", signature.Label);
    }

    // An include of a mixin the project's library declares shows the parameters and the defaults from its template.
    [Fact]
    public async Task LibraryMixinInclude_ShowsTheTemplatesParametersAndDefaults()
    {
        var root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"sighelp_{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var assembly = typeof(Library.HoldsMixin).Assembly.Location;
        File.WriteAllText(System.IO.Path.Combine(root, "app.scsproj"), $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup><Reference Include="Library"><HintPath>{assembly}</HintPath></Reference></ItemGroup>
            </Project>
            """);

        var text = "class Box includes Holds<i32>(";
        var document = System.IO.Path.Combine(root, "use.scs");
        var buffers = new BufferManager();
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(document), new DocumentParser(buffers, _ => []).Parse(document, text));

        var lines = text.Split('\n');
        var help = await new SignatureHelpHandler(buffers, new Workspace(buffers)).Handle(new SignatureHelpParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = DocumentUri.FromFileSystemPath(document) },
            Position = new Position(0, lines[^1].Length)
        }, CancellationToken.None);

        var signature = Assert.Single(help!.Signatures!);
        Assert.Equal("mixin Holds<T, U = string>(size: i32)", signature.Label);
    }

    // A generic function is labelled with its type parameters and their defaults, as a type is.
    [Fact]
    public async Task GenericFunctionCall_ShowsTypeParametersWithDefaults()
    {
        var text = """
            func pick<T, U = string>(first: T) -> none { return; }
            func main() { pick(
            """;

        var help = await HelpAtCall(text);

        var signature = Assert.Single(help!.Signatures!);
        Assert.Equal("func pick<T, U = string>(first: T): none", signature.Label);
    }

    // A constructor of a referenced library type is offered too, labelled under its type with the type parameters.
    [Fact]
    public void LibraryConstructor_IsLabelledUnderItsGenericType()
    {
        var signatures = FunctionCatalog.ConstructorsOf(typeof(Library.GenericCache<,>), "Library").ToList();

        var signature = Assert.Single(signatures);
        Assert.Equal("class GenericCache<K, V = string>(size: i32)", signature.Declaration);
    }

    [Fact]
    public async Task ParamsOverload_IsSelectedForExtraPositionalArguments()
    {
        var text = """
            func choose(...values: i32) { }
            func choose(only: i32) { }
            func main() { choose(1, 2, 
            """;

        var help = await HelpAtCall(text);

        Assert.NotNull(help);
        Assert.Equal(0, help!.ActiveSignature);
        Assert.Equal("func choose(values: mut i32[]): none", help.Signatures!.First().Label);
    }

    [Fact]
    public async Task NamedArgument_Reordered_SelectsFittingOverloadAndNextFreeParameter()
    {
        var text = """
            func pick(alpha: i32, beta: i32) { }
            func pick(gamma: i32, delta: i32) { }
            func main() { pick(gamma: 1, 
            """;

        var help = await HelpAtCall(text);

        Assert.NotNull(help);
        Assert.Equal(1, help!.ActiveSignature);
        Assert.Equal(1, help.ActiveParameter);
    }

    [Fact]
    public async Task NamedArgument_InValue_MapsActiveParameterToItsName()
    {
        var text = """
            func connect(host: string, port: i32, timeout: i32) { }
            func main() { connect(host: "localhost", timeout: 1
            """;

        var help = await HelpAtCall(text);

        Assert.NotNull(help);
        Assert.Equal(2, help!.ActiveParameter);
    }

    [Fact]
    public async Task ParamRef_KeepsTheNameInTheDocComment()
    {
        var text = """
            /// <summary>Says hello to <paramref name="k"/>.</summary>
            func helloWorld(k: i32) -> i32 { return k; }
            func main() { helloWorld(
            """;

        var help = await HelpAtCall(text);

        var documentation = help!.Signatures!.Single().Documentation?.MarkupContent.Value ?? string.Empty;
        Assert.Contains("Says hello to `k`.", documentation);
    }
}
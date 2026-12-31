using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Expressions;
using Socordia.CodeAnalysis.AST.Literals;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Socordia.Semantics;
using Socordia.Semantics.Library;
using Socordia.Semantics.Symbols;
using Xunit;

namespace Socordia.LSP.Tests;

// The language server's semantic model over a workspace snapshot: type, symbol, member and overload queries stay
// answerable while code is incomplete and never fall back to source-text heuristics.
public class SemanticModelTests
{
    private const string Path = @"C:\project\model.scs";

    private static (CompilationUnit Unit, WorkspaceSemanticModel Workspace, BufferManager Buffers) Parse(string text)
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(Path, text.Replace("\r\n", "\n"));
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(Path), unit);
        return (unit, new WorkspaceSemanticModel(new Workspace(buffers)), buffers);
    }

    [Fact]
    public void ResolveName_ResolvesALocalVariable()
    {
        const string text = """
            func main() {
                let count = 3;
                let copy = count;
            }
            """;
        var (unit, workspace, _) = Parse(text);
        var main = unit.Declarations.Children.OfType<FunctionDefinition>().Single();
        var statements = main.Body!.Children.OfType<VariableStatement>().ToList();
        var identifier = (Identifier)statements[1].Initializer;

        var info = workspace.ModelFor(unit, [main], text.Length).GetSymbolInfo(identifier);

        Assert.Equal("count", info.Symbol?.Name);
        Assert.Equal(BindingResult.Success, info.Result);
    }

    [Fact]
    public void GetTypeInfo_ReadsTheInitializerType()
    {
        const string text = """
            func main() {
                let count = 3;
            }
            """;
        var (unit, workspace, _) = Parse(text);
        var main = unit.Declarations.Children.OfType<FunctionDefinition>().Single();
        var variable = main.Body!.Children.OfType<VariableStatement>().Single();

        var info = workspace.ModelFor(unit, [main], text.Length).GetTypeInfo(variable.Initializer);

        Assert.Equal("i32", info.Type?.Display);
    }

    // `text[0]` on a string is a `char`.
    [Fact]
    public void GetTypeInfo_ReadsTheCharOfAStringIndex()
    {
        const string text = """
            func main() {
                let text = "abc";
                let first = text[0];
            }
            """;
        var (unit, workspace, _) = Parse(text);
        var main = unit.Declarations.Children.OfType<FunctionDefinition>().Single();
        var variable = main.Body!.Children.OfType<VariableStatement>().Last();

        var info = workspace.ModelFor(unit, [main], text.Length).GetTypeInfo(variable.Initializer);

        Assert.Equal("char", info.Type?.Display);
    }

    [Fact]
    public void GetTypeInfo_ReportsADisjunctionWithItsMembers()
    {
        const string text = """
            class Widget { }

            func make() -> Widget | i32 {
                return 7;
            }
            """;
        var (unit, workspace, _) = Parse(text);
        var function = unit.Declarations.Children.OfType<FunctionDefinition>().Single();

        var info = workspace.ModelFor(unit, [], text.Length).GetTypeInfo(function);

        Assert.Equal("Widget | i32", info.Type?.Display);
        Assert.Equal(TypeSymbolKind.Disjunction, info.Type?.Kind);
        Assert.Equal(new[] { "Widget", "i32" }, info.Type!.Members.Select(member => member.Display));
        Assert.Equal(new[] { TypeSymbolKind.Class, TypeSymbolKind.Primitive },
            info.Type.Members.Select(member => member.Kind));
    }

    [Fact]
    public void GetTypeInfo_ReportsANestedDisjunctionWithItsInnerMembers()
    {
        const string text = """
            func accept(value: (string | i32) | bool) -> (string | i32) | bool {
                return value;
            }
            """;
        var (unit, workspace, _) = Parse(text);
        var function = unit.Declarations.Children.OfType<FunctionDefinition>().Single();

        var info = workspace.ModelFor(unit, [], text.Length).GetTypeInfo(function);

        Assert.Equal("(string | i32) | bool", info.Type?.Display);
        Assert.Equal(TypeSymbolKind.Disjunction, info.Type?.Kind);
        Assert.Equal(new[] { "string | i32", "bool" }, info.Type!.Members.Select(member => member.Display));
        Assert.Equal(TypeSymbolKind.Disjunction, info.Type.Members[0].Kind);
        Assert.Equal(new[] { "string", "i32" }, info.Type.Members[0].Members.Select(member => member.Display));
    }

    [Fact]
    public void GetMembers_OffersTheMembersOfADeclaredType()
    {
        const string text = """
            class Point {
                public let X: i32;
                public func GetX() -> i32 { return self.X; }
            }

            func main() { }
            """;
        var (unit, workspace, _) = Parse(text);
        var model = workspace.ModelFor(unit, [], text.Length);

        var members = model.GetMembers(TypeSymbol.FromName("Point", TypeSymbolKind.Class)).Members;

        Assert.Contains(members, member => member.Name == "X");
        Assert.Contains(members, member => member.Name == "GetX");
        Assert.DoesNotContain(members, member => member.Name == "main");
    }

    [Fact]
    public void GetMembers_OffersPrimitiveMembersWithTheirLibraryOrigin()
    {
        const string text = """
            func main() {
                let text = "hi";
            }
            """;
        var (unit, workspace, _) = Parse(text);
        var main = unit.Declarations.Children.OfType<FunctionDefinition>().Single();
        var variable = main.Body!.Children.OfType<VariableStatement>().Single();
        var model = workspace.ModelFor(unit, [main], text.Length);
        var type = model.GetTypeInfo(variable.Initializer).Type;

        var members = model.GetMembers(type).Members;
        var length = Assert.Single(members, member => member.Name == "Length");

        Assert.Contains(members, member => member.Name == "Substring");
        Assert.True(length.IsLibrary);
        Assert.NotNull(length.ClrType);
    }

    // `first` is a `char` from `text[0]`, so member completion on it offers the members of `char`.
    [Fact]
    public void GetMembers_OffersTheMembersOfACharFromAStringIndex()
    {
        const string text = """
            func main() {
                let text = "hi";
                let first = text[0];
            }
            """;
        var (unit, workspace, _) = Parse(text);
        var main = unit.Declarations.Children.OfType<FunctionDefinition>().Single();
        var variable = main.Body!.Children.OfType<VariableStatement>().Last();
        var model = workspace.ModelFor(unit, [main], text.Length);
        var type = model.GetTypeInfo(variable.Initializer).Type;

        var members = model.GetMembers(type).Members;

        // Instance members of `char`, such as `CompareTo`. Static ones like `IsDigit` are not offered on a value.
        Assert.Contains(members, member => member.Name == "CompareTo");
    }

    [Fact]
    public void GetFunctionOverloads_OffersAllPrintOverloads()
    {
        var (unit, workspace, _) = Parse("func main() { print(\"hi\"); }\n");
        var model = workspace.ModelFor(unit, [], 0);

        var overloads = model.GetFunctionOverloads("print");

        Assert.True(overloads.Count > 1);
        Assert.All(overloads, overload => Assert.Equal("print", overload.Name));
        Assert.Contains(overloads, overload => overload.Parameters.Count == 1);
    }

    [Fact]
    public void GetOverloads_SelectsTheCalledPrintOverload()
    {
        const string text = """
            func main() {
                let value = print("hi");
            }
            """;
        var (unit, workspace, _) = Parse(text);
        var main = unit.Declarations.Children.OfType<FunctionDefinition>().Single();
        var variable = main.Body!.Children.OfType<VariableStatement>().Single();
        var call = (CallExpression)variable.Initializer;

        var result = workspace.ModelFor(unit, [main], text.Length).GetOverloads(call);

        Assert.Equal(BindingResult.Success, result.Result);
        Assert.NotNull(result.Selected);
        Assert.Equal("print", result.Selected!.Name);
        Assert.Single(result.Parameters);
    }

    [Fact]
    public void GetLibraryFunctions_OffersPrintAndPrintln()
    {
        ModuleNamesLink.Connect();
        var (unit, workspace, _) = Parse("func main() { }\n");
        var model = workspace.ModelFor(unit, [], 0);

        var functions = model.GetLibraryFunctions(ModuleNames.NamespacesOf(unit, workspace.Compilation.Assemblies))
            .Select(symbol => symbol.Name)
            .ToList();

        Assert.Contains("print", functions);
        Assert.Contains("println", functions);
    }

    [Fact]
    public void GetMixins_OffersSourceAndBaseLibraryMixins()
    {
        const string text = """
            mixin Shout {
                func Shout() -> string { return "!"; }
            }

            func main() { }
            """;
        var (unit, workspace, _) = Parse(text);
        var model = workspace.ModelFor(unit, [], 0);

        var mixins = model.GetMixins();

        Assert.Contains(mixins, mixin => mixin.Name == "Shout" && !mixin.IsLibrary);
        Assert.Contains(mixins, mixin => mixin.Name == "Equality" && mixin.IsLibrary);
        Assert.Contains(mixins, mixin => mixin.Name == "Copy" && mixin.IsLibrary);
    }

    [Fact]
    public void GetMembers_KeepsTheOriginOfAGeneratedMixinMember()
    {
        const string text = """
            public mixin Shout {
                implement SELF {
                    func Shout() -> string { return "hi"; }
                }
            }

            public struct Point includes Shout {
                let X: i32;
            }
            """;
        var (unit, workspace, _) = Parse(text);
        var model = workspace.ModelFor(unit, [], text.Length);

        var members = model.GetMembers(TypeSymbol.FromName("Point", TypeSymbolKind.Struct)).Members;
        var shout = Assert.Single(members, member => member.Name == "Shout");

        Assert.True(shout.IsGenerated);
        Assert.Equal("Shout", shout.MixinOrigin?.Name);
        Assert.IsType<FunctionDefinition>(shout.Declaration?.Origin);
    }

    [Fact]
    public void GetTypeInfo_ReadsANodeGeneratedByAMacro()
    {
        const string text = """
            public macro answer() {
                <[ 42; ]>;
            }

            func value() -> i32 {
                #answer();
                return 1;
            }
            """;
        var (unit, workspace, _) = Parse(text);
        var model = workspace.ModelFor(unit, [], text.Length);
        var literal = AstTraversal.Descendants(unit.Declarations).OfType<LiteralNode>()
            .First(node => Equals(node.Value, 42));

        Assert.Equal("i32", model.GetTypeInfo(literal).Type?.Display);
    }

    [Fact]
    public void CancelledQuery_ThrowsOperationCanceled()
    {
        var (unit, workspace, _) = Parse("func main() { }\n");

        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
            workspace.ModelFor(unit, [], 0, canceled.Token));

        using var later = new CancellationTokenSource();
        var model = workspace.ModelFor(unit, [], 0, later.Token);
        later.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
            model.GetMembers(TypeSymbol.FromName("NoSuchTypeAnywhere_XYZ")));
    }

    [Fact]
    public void GetUnits_OffersBaseLibraryUnitsWithoutAnImport()
    {
        ModuleNamesLink.Connect();
        var (unit, workspace, _) = Parse("func main() { }\n");
        var model = workspace.ModelFor(unit, [], 0);

        var units = model.GetUnits();

        Assert.Contains(units, unit => unit.Name == "m" && unit.Namespace is not null);
    }

    [Fact]
    public void IncompleteCode_DoesNotThrow()
    {
        const string text = """
            func main() {
                let value = Point::new(1, ;
            }
            """;
        var (unit, workspace, _) = Parse(text);
        var model = workspace.ModelFor(unit, [], text.Length);

        var missing = model.ResolveName(null, "NoSuchTypeAnywhere_XYZ");
        var members = model.GetMembers(TypeSymbol.FromName("NoSuchTypeAnywhere_XYZ"));

        Assert.Equal(BindingResult.Incomplete, missing.Result);
        Assert.Empty(members.Members);
        Assert.Equal(BindingResult.Error, members.Result);
    }

    [Fact]
    public void Compilation_IsCachedUntilTheWorkspaceChanges()
    {
        var (unit, workspace, buffers) = Parse("func main() { }\n");
        var first = workspace.Compilation;
        Assert.Same(first, workspace.Compilation);

        var updated = new DocumentParser(buffers, _ => []).Parse(Path, "func main() { print(\"hi\"); }\n");
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(Path), updated);

        Assert.NotSame(first, workspace.Compilation);
    }

    [Fact]
    public void Workspace_SharesOneCachedSemanticModel()
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(Path, "func main() { }\n");
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(Path), unit);
        var workspace = new Workspace(buffers);

        Assert.Same(workspace.Semantics, workspace.Semantics);
        var first = workspace.Semantics.ModelFor(unit).Compilation;
        Assert.Same(first, workspace.Semantics.ModelFor(unit).Compilation);
    }

    [Fact]
    public async Task ParallelQueries_ReturnTheSameResult()
    {
        const string text = """
            class Point {
                public let X: i32;
            }

            func main() {
                let point = Point::new(1);
            }
            """;
        var (unit, workspace, _) = Parse(text);
        var model = workspace.ModelFor(unit, [], text.Length);
        var type = TypeSymbol.FromName("Point", TypeSymbolKind.Class);

        var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => Task.Run(() =>
            model.GetMembers(type).Members.Any(member => member.Name == "X"))));

        Assert.All(results, Assert.True);
    }

    private static (BufferManager Buffers, Workspace Workspace, DocumentUri Uri) BrokenWorkspace(string text)
    {
        var buffers = new BufferManager();
        var uri = DocumentUri.FromFileSystemPath(Path);
        buffers.AddOrUpdateBuffer(uri, new DocumentParser(buffers, _ => []).Parse(Path, text.Replace("\r\n", "\n")));
        return (buffers, new Workspace(buffers), uri);
    }

    private static Position EndOf(string text)
    {
        var lines = text.Split('\n');
        return new Position(lines.Length - 1, lines[^1].Length);
    }

    [Fact]
    public async Task CompletionOnBrokenCode_DoesNotThrow()
    {
        string[] snippets =
        [
            "func main() { let value = System.Console::  ",
            "class Pipe includes ",
            "func main(value: ",
            "func main() { let value = UnknownThing::new(1, ; }"
        ];

        foreach (var text in snippets)
        {
            var (buffers, workspace, uri) = BrokenWorkspace(text);
            var list = await new CompletionHandler(buffers, workspace).Handle(new CompletionParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = uri },
                Position = EndOf(text)
            }, CancellationToken.None);

            Assert.NotNull(list);
        }
    }

    [Fact]
    public async Task HoverOnBrokenCode_DoesNotThrow()
    {
        const string text = "func main() { let value = UnknownThing::new(1, ; }";
        var (buffers, workspace, uri) = BrokenWorkspace(text);
        var resolver = new SymbolResolver(buffers, workspace);

        var hover = await new HoverHandler(buffers, workspace, resolver).Handle(new HoverParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = uri },
            Position = new Position(0, text.IndexOf("UnknownThing", StringComparison.Ordinal))
        }, CancellationToken.None);

        Assert.True(hover is null || hover.Contents is not null);
    }

    [Fact]
    public async Task TypeDefinitionOnBrokenCode_DoesNotThrow()
    {
        const string text = "func main() { let value = UnknownThing::new(1, ; }";
        var (buffers, workspace, uri) = BrokenWorkspace(text);
        var resolver = new SymbolResolver(buffers, workspace);

        var result = await new TypeDefinitionHandler(buffers, workspace, resolver, new FeatureSettings())
            .Handle(new TypeDefinitionParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = uri },
                Position = new Position(0, text.IndexOf("UnknownThing", StringComparison.Ordinal))
            }, CancellationToken.None);

        Assert.True(result is null || result.Any());
    }

    [Fact]
    public async Task SignatureHelpOnBrokenCode_DoesNotThrow()
    {
        const string text = "func main() { UnknownThing::new(1, ";
        var (buffers, workspace, uri) = BrokenWorkspace(text);

        var help = await new SignatureHelpHandler(buffers, workspace).Handle(new SignatureHelpParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = uri },
            Position = EndOf(text)
        }, CancellationToken.None);

        Assert.True(help is null || help.Signatures is not null);
    }

    [Fact]
    public async Task SemanticTokensOnBrokenCode_DoesNotThrow()
    {
        const string text = "func main() { let value = UnknownThing::new(1, ; }\nclass Pipe includes ";
        var (buffers, workspace, uri) = BrokenWorkspace(text);

        var tokens = await new SemanticTokensHandler(buffers, workspace).Handle(new SemanticTokensParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = uri }
        }, CancellationToken.None);

        Assert.True(tokens is null || !tokens.Data.IsDefault);
    }

    [Fact]
    public async Task InlayHintsOnBrokenCode_DoesNotThrow()
    {
        const string text = "func main() { let value = UnknownThing::new(1, ; }";
        var (buffers, workspace, uri) = BrokenWorkspace(text);

        var hints = await new InlayHintHandler(buffers, workspace, new SymbolResolver(buffers, workspace),
                new EditorSettings())
            .Handle(new InlayHintParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = uri },
                Range = new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range(new Position(0, 0), EndOf(text))
            }, CancellationToken.None);

        Assert.True(hints is null || hints.Any());
    }
}

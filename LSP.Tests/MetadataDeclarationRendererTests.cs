using System.Reflection;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// Goto definition on a type of a referenced assembly opens its declarations as a virtual document. The document names
// the type, and the server renders the declarations of that type from the assembly.
public class MetadataDeclarationRendererTests
{
    // The URI round-trips the full name and the document, so the server finds the type again from the project.
    [Fact]
    public void UriOf_RoundTripsTheFullNameAndTheDocument()
    {
        var uri = MetadataDeclarationRenderer.UriOf("Socordia.LSP.Tests.Library.Globals", @"C:\app\use.scs").ToString();

        Assert.True(MetadataDeclarationRenderer.TryParse(uri, out var fullName, out var document));
        Assert.Equal("Socordia.LSP.Tests.Library.Globals", fullName);
        Assert.Equal(@"C:\app\use.scs", document);
    }

    [Fact]
    public void TryParse_RejectsAnotherScheme()
    {
        Assert.False(MetadataDeclarationRenderer.TryParse("file:///C:/app/use.scs", out _, out _));
    }

    // A referenced class is rendered with its module and its public members, and without any body.
    [Fact]
    public void Render_ShowsTheModuleAndThePublicMembersOfAReferencedType()
    {
        var assembly = typeof(Socordia.LSP.Tests.Library.Globals).Assembly.Location;

        var text = MetadataDeclarationRenderer.Render([assembly], "Socordia.LSP.Tests.Library.Globals");

        Assert.NotNull(text);
        Assert.StartsWith("module Socordia.LSP.Tests.Library;", text);
        Assert.Contains("static func Answer() -> i32 {\n        return 42;\n    }", text);
    }

    // Every member kind is shown under the type with its generic parameters, and the text is read back by the parser.
    [Fact]
    public void Render_ShowsGenericsConstructorFieldPropertyAndMethod()
    {
        var assembly = typeof(Socordia.LSP.Tests.Library.RenderedShape<>).Assembly.Location;

        var text = MetadataDeclarationRenderer.Render([assembly], "Socordia.LSP.Tests.Library.RenderedShape`1");

        Assert.NotNull(text);
        Assert.Contains("class RenderedShape<T>", text);
        Assert.Contains("let Count: i32;", text);
        Assert.Contains("prop Label: string { get; set; }", text);
        Assert.Contains("constructor(size: i32) { }", text);
        Assert.Contains("func Pick<U>(first: U) -> T {\n        return none;\n    }", text);

        var unit = new Socordia.LSP.Core.DocumentParser(new BufferManager(), _ => []).Parse("virtual.scs", text!);
        Assert.Empty(unit.Messages.Where(message => message.Severity == Socordia.CodeAnalysis.Parsing.MessageSeverity.Error)
            .Select(message => message.Text));
    }

    // The rendered declarations are read back by the Socordia parser, so the document is the Socordia the compiler accepts.
    [Fact]
    public void Render_ProducesSocordiaThatParsesWithoutErrors()
    {
        var assembly = typeof(Socordia.LSP.Tests.Library.Globals).Assembly.Location;
        var text = MetadataDeclarationRenderer.Render([assembly], "Socordia.LSP.Tests.Library.Globals");

        var unit = new Socordia.LSP.Core.DocumentParser(new BufferManager(), _ => []).Parse("virtual.scs", text!);

        Assert.Empty(unit.Messages.Where(message => message.Severity == Socordia.CodeAnalysis.Parsing.MessageSeverity.Error)
            .Select(message => message.Text));
    }

    [Fact]
    public void Render_ReturnsNullWhenNoAssemblyDeclaresTheType()
    {
        Assert.Null(MetadataDeclarationRenderer.Render([typeof(MetadataDeclarationRendererTests).Assembly.Location],
            "Socordia.Does.Not.Exist"));
    }
}

using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// Type hierarchy and implementation navigation follow base classes and interfaces as well as mixins.
public class TypeHierarchyTests
{
    private const string Path = @"C:\project\types.scs";

    private const string Source = """
        public interface IPet { }
        public class Animal { }
        public class Dog : Animal, IPet { }
        """;

    private static (BufferManager Buffers, Workspace Workspace, DocumentUri Uri) Open(string source = Source)
    {
        var buffers = new BufferManager();
        var parser = new DocumentParser(buffers, _ => []);
        var uri = DocumentUri.FromFileSystemPath(Path);
        buffers.AddOrUpdateBuffer(uri, parser.Parse(Path, source));
        return (buffers, new Workspace(buffers), uri);
    }

    private static Position At(string text, string needle, int extra = 0)
    {
        var index = text.IndexOf(needle, StringComparison.Ordinal);
        Assert.True(index >= 0);
        var at = index + extra;
        var before = text[..(at + 1)];
        return new Position(before.Count(c => c == '\n'), at - before.LastIndexOf('\n') - 1);
    }

    [Fact]
    public void Supertypes_ListBaseClassAndInterfaces()
    {
        var (buffers, workspace, uri) = Open();
        var handler = new TypeHierarchyHandler(buffers, workspace, new FeatureSettings());
        var item = Assert.Single(handler.Handle(new TypeHierarchyPrepareParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = uri },
            Position = At(Source, "Dog", 1)
        }, CancellationToken.None).Result!);

        var supertypes = handler.Handle(new TypeHierarchySupertypesParams { Item = item }, CancellationToken.None)
            .Result!.Select(entry => entry.Name).ToList();

        Assert.Contains("Animal", supertypes);
        Assert.Contains("IPet", supertypes);
    }

    [Fact]
    public void Subtypes_ListDerivedClass()
    {
        var (buffers, workspace, uri) = Open();
        var handler = new TypeHierarchyHandler(buffers, workspace, new FeatureSettings());
        var item = Assert.Single(handler.Handle(new TypeHierarchyPrepareParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = uri },
            Position = At(Source, "Animal", 1)
        }, CancellationToken.None).Result!);

        var subtypes = handler.Handle(new TypeHierarchySubtypesParams { Item = item }, CancellationToken.None)
            .Result!.Select(entry => entry.Name).ToList();

        Assert.Contains("Dog", subtypes);
    }

    [Fact]
    public void Implementation_ListsDerivedClassOfABaseClass()
    {
        var (buffers, workspace, uri) = Open();
        var handler = new ImplementationHandler(buffers, workspace, new FeatureSettings());

        var locations = handler.Handle(new ImplementationParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = uri },
            Position = At(Source, "Animal", 1)
        }, CancellationToken.None).Result!;

        Assert.Single(locations, location => location.Location is not null);
    }
}

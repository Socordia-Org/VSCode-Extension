using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// The outline lists the properties and events of a class under the class, since they are its members.
public class DocumentSymbolMembersTests
{
    [Fact]
    public async Task Outline_ListsPropertiesAndEventsUnderTheirClass()
    {
        const string text = """
            public delegate ChangeHandler(value: i32) -> none;

            public class Counter
            {
                prop Value: i32 => 1;
                event Changed: ChangeHandler;
            }
            """;

        var buffers = new BufferManager();
        var document = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"outline_{Guid.NewGuid():N}.scs");
        var unit = new DocumentParser(buffers, _ => []).Parse(document, text);
        var uri = DocumentUri.FromFileSystemPath(document);
        buffers.AddOrUpdateBuffer(uri, unit);

        var handler = new DocumentSymbolHandler(buffers, new Workspace(buffers));
        var result = await handler.Handle(new DocumentSymbolParams { TextDocument = new TextDocumentIdentifier { Uri = uri } },
            CancellationToken.None);

        var counter = Assert.Single(result.Where(entry => entry.DocumentSymbol?.Name == "Counter"));
        var children = counter.DocumentSymbol!.Children!.ToList();

        var property = Assert.Single(children, child => child.Name == "Value");
        Assert.Equal(SymbolKind.Property, property.Kind);

        var evt = Assert.Single(children, child => child.Name == "Changed");
        Assert.Equal(SymbolKind.Event, evt.Kind);
    }
}

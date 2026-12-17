using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// An event is offered among the members of its type, as an event, with its delegate type as the detail.
public class EventCompletionTests
{
    [Fact]
    public void MemberCompletion_OffersAnEventAsAnEvent()
    {
        const string text = """
            public delegate ChangeHandler(value: i32) -> none;

            public class Counter
            {
                event Changed: ChangeHandler;
            }

            func subscribe(counter: Counter)
            {
            }
            """;

        var buffers = new BufferManager();
        var document = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"events_{Guid.NewGuid():N}.scs");
        var unit = new DocumentParser(buffers, _ => []).Parse(document, text);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(document), unit);

        // The receiver is the parameter `counter`, whose type is found through the function that declares it.
        var function = unit.Declarations.Children.OfType<FunctionDefinition>().Single();
        var items = MemberCompletion.GetItems("counter", [function], [unit], unit, text.Length).ToList();

        var changed = Assert.Single(items, item => item.Label == "Changed");
        Assert.Equal(CompletionItemKind.Event, changed.Kind);
        Assert.Equal("ChangeHandler", changed.Detail);
    }

    // The hover of an event shows its declaration with the delegate it is subscribed with.
    [Fact]
    public void Hover_OnAnEvent_ShowsItsDelegateType()
    {
        const string text = """
            public delegate ChangeHandler(value: i32) -> none;

            public class Counter
            {
                event Changed: ChangeHandler;
            }
            """;

        var buffers = new BufferManager();
        var document = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"hover_{Guid.NewGuid():N}.scs");
        var unit = new DocumentParser(buffers, _ => []).Parse(document, text);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(document), unit);

        var resolver = new SymbolResolver(buffers, new Workspace(buffers));
        var eventNode = unit.Declarations.Children.OfType<ClassDeclaration>().Single().Children.OfType<EventDeclaration>().Single();
        var symbol = new ResolvedSymbol(unit, eventNode, "Changed");

        Assert.Equal("```scs\nevent Changed: ChangeHandler\n```", resolver.Describe(symbol).Split("\n\n")[0]);
    }
}

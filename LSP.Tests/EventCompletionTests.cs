using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Expressions;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.CodeAnalysis.AST.Expressions;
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

    // After `Hub::`, a static event is offered as an event with its delegate type, since it is subscribed with `+=`.
    [Fact]
    public void StaticCompletion_OffersAStaticEventAsAnEvent()
    {
        const string text = """
            public delegate StaticHandler(value: i32) -> none;

            public class Hub
            {
                static event Changed: StaticHandler;
            }
            """;

        var buffers = new BufferManager();
        var document = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"static_{Guid.NewGuid():N}.scs");
        var unit = new DocumentParser(buffers, _ => []).Parse(document, text);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(document), unit);

        var items = StaticMemberCompletion.GetItems([unit], unit, "Hub").ToList();

        var changed = Assert.Single(items, item => item.Label == "Changed");
        Assert.Equal(CompletionItemKind.Event, changed.Kind);
        Assert.Equal("StaticHandler", changed.Detail);
    }

    // The name after `Hub::` resolves to the static event, so its hover shows the delegate it is subscribed with.
    [Fact]
    public void StaticAccess_ResolvesToTheStaticEvent()
    {
        const string text = """
            public delegate StaticHandler(value: i32) -> none;

            public class Hub
            {
                static event Changed: StaticHandler;
            }

            func subscribe()
            {
                Hub::Changed += subscribe;
            }
            """;

        var buffers = new BufferManager();
        var document = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"access_{Guid.NewGuid():N}.scs");
        var unit = new DocumentParser(buffers, _ => []).Parse(document, text);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(document), unit);

        var resolver = new SymbolResolver(buffers, new Workspace(buffers));
        var access = unit.Declarations.Children.OfType<FunctionDefinition>().Single(f => f.Signature.Name.Name == "subscribe");
        var use = access.Body!.Children.OfType<BinaryOperatorExpression>().Single(op => op.Operator == "+=");
        var target = (BinaryOperatorExpression)use.Left;
        var member = (Identifier)target.Right;

        var symbol = resolver.Resolve(unit, member, "Changed");

        Assert.NotNull(symbol);
        Assert.IsType<EventDeclaration>(symbol!.Node);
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

    // A lambda parameter without a type shows the type its position has in the delegate it is bound to.
    [Fact]
    public void Hover_OnAnUntypedLambdaParameter_ShowsTheTypeOfTheTarget()
    {
        const string text = """
            func main() {
                let add: Func<i32, string, i32> = (a, b) => a;
            }
            """;

        var buffers = new BufferManager();
        var document = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"lambda_{Guid.NewGuid():N}.scs");
        var unit = new DocumentParser(buffers, _ => []).Parse(document, text);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(document), unit);

        var resolver = new SymbolResolver(buffers, new Workspace(buffers));
        var function = unit.Declarations.Children.OfType<FunctionDefinition>().Single();
        var variable = function.Body!.Children.OfType<VariableStatement>().Single();
        var lambda = variable.Initializer as LambdaExpression
            ?? throw new InvalidOperationException("expected a lambda initializer");
        var second = lambda.Parameters.ElementAt(1);
        var symbol = new ResolvedSymbol(unit, second, second.Name);

        Assert.Equal("```scs\nb: string\n```", resolver.Describe(symbol).Split("\n\n")[0]);
    }

    // A lambda passed to a function shows the type of its parameter position in the delegate the function takes.
    [Fact]
    public void Hover_OnALambdaArgumentParameter_ShowsTheTypeOfTheCalleeParameter()
    {
        const string text = """
            func apply(f: Func<i32, string>) -> string {
                return f(1);
            }

            func main() {
                let result = apply((n) => "x");
            }
            """;

        var buffers = new BufferManager();
        var document = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"lambdaarg_{Guid.NewGuid():N}.scs");
        var unit = new DocumentParser(buffers, _ => []).Parse(document, text);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(document), unit);

        var resolver = new SymbolResolver(buffers, new Workspace(buffers));
        var main = unit.Declarations.Children.OfType<FunctionDefinition>().Last();
        var variable = main.Body!.Children.OfType<VariableStatement>().Single();
        var call = (CallExpression)variable.Initializer!;
        var lambda = (LambdaExpression)call.Arguments.Single();
        var parameter = lambda.Parameters.Single();
        var symbol = new ResolvedSymbol(unit, parameter, parameter.Name);

        Assert.Equal("```scs\nn: i32\n```", resolver.Describe(symbol).Split("\n\n")[0]);
    }

    // A function declared in another document still gives its lambda argument the type of the parameter.
    [Fact]
    public void Hover_OnALambdaArgument_CalleeInAnotherDocument_ShowsTheParameterType()
    {
        const string library = """
            func apply(f: Func<i32, string>) -> string {
                return f(1);
            }
            """;
        const string consumer = """
            func main() {
                let result = apply((n) => "x");
            }
            """;

        var buffers = new BufferManager();
        var libraryPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"lib_{Guid.NewGuid():N}.scs");
        var consumerPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"use_{Guid.NewGuid():N}.scs");
        var libraryUnit = new DocumentParser(buffers, _ => []).Parse(libraryPath, library);
        var consumerUnit = new DocumentParser(buffers, _ => []).Parse(consumerPath, consumer);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(libraryPath), libraryUnit);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(consumerPath), consumerUnit);

        var resolver = new SymbolResolver(buffers, new Workspace(buffers));
        var main = consumerUnit.Declarations.Children.OfType<FunctionDefinition>().Single();
        var variable = main.Body!.Children.OfType<VariableStatement>().Single();
        var call = (CallExpression)variable.Initializer!;
        var lambda = (LambdaExpression)call.Arguments.Single();
        var parameter = lambda.Parameters.Single();
        var symbol = new ResolvedSymbol(consumerUnit, parameter, parameter.Name);

        Assert.Equal("```scs\nn: i32\n```", resolver.Describe(symbol).Split("\n\n")[0]);
    }
}
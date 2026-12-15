using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

public class SnippetCompletionTests
{
    private static CompilationUnit Parse(string text)
    {
        var buffers = new BufferManager();
        return new DocumentParser(buffers, _ => []).Parse(@"C:\project\main.scs", text);
    }

    [Fact]
    public void RootSnippets_AreSnippetFormatted()
    {
        var items = SnippetCompletion.ItemsFor([], "cl", 2).ToList();

        var item = Assert.Single(items, candidate => candidate.Label == "class");
        Assert.Equal(CompletionItemKind.Snippet, item.Kind);
        Assert.Equal(InsertTextFormat.Snippet, item.InsertTextFormat);
        Assert.Contains("${1:Name}", item.InsertText);
        Assert.Contains("$0", item.InsertText);
        Assert.Contains(items, candidate => candidate.Label == "interface");
        Assert.Contains(items, candidate => candidate.Label == "implement");
    }

    [Fact]
    public void StatementSnippets_FollowTheFunctionBody()
    {
        const string text = "func test()\n{\n    \n}\n";
        var unit = Parse(text);
        var function = Descendants(unit.Declarations).OfType<FunctionDefinition>().First();
        var offset = text.IndexOf("    \n", StringComparison.Ordinal) + 4;

        var items = SnippetCompletion.ItemsFor([unit.Declarations, function], text, offset).ToList();

        Assert.Contains(items, item => item.Label == "if");
        Assert.Contains(items, item => item.Label == "for");
        Assert.Contains(items, item => item.Label == "while");
        Assert.DoesNotContain(items, item => item.Label == "class");
    }

    [Fact]
    public void MemberSnippets_FollowTheClassBody()
    {
        const string text = "class Box\n{\n    \n}\n";
        var unit = Parse(text);
        var type = unit.Declarations.Children.OfType<ClassDeclaration>().First();
        var offset = text.IndexOf("    \n", StringComparison.Ordinal) + 4;

        var items = SnippetCompletion.ItemsFor([unit.Declarations, type], text, offset).ToList();

        Assert.Contains(items, item => item.Label == "prop");
        Assert.Contains(items, item => item.Label == "constructor");
        Assert.Contains(items, item => item.Label == "override");
        Assert.DoesNotContain(items, item => item.Label == "for");
    }

    [Fact]
    public void Snippets_AreNotOfferedInsideAString()
    {
        Assert.Empty(SnippetCompletion.ItemsFor([], "\"class ", 7));
    }

    [Fact]
    public void Snippets_AreNotOfferedAfterLet()
    {
        Assert.Empty(SnippetCompletion.ItemsFor([], "let ", 4));
    }

    private static IEnumerable<AstNode> Descendants(AstNode node)
    {
        yield return node;
        foreach (var child in node.Children)
        foreach (var found in Descendants(child))
            yield return found;
    }
}

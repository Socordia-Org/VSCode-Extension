using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// Completion inside `///` documentation comments offers XML tags, their attributes and the names those attributes refer to.
public class DocCommentCompletionTests
{
    private const string Path = @"C:\project\doc.scs";

    private static (string Text, int Offset, CompilationUnit Unit) Parse(string textWithCaret)
    {
        var normalized = textWithCaret.Replace("\r\n", "\n");
        var offset = normalized.IndexOf('^');
        Assert.True(offset >= 0, "The text has no caret.");

        var text = normalized.Remove(offset, 1);
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(Path, text);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(Path), unit);

        return (text, offset, unit);
    }

    private static List<string> Labels(string textWithCaret)
    {
        var (text, offset, unit) = Parse(textWithCaret);
        return DocCommentCompletion.GetItems(text, offset, unit).Select(item => item.Label).ToList();
    }

    [Fact]
    public void AfterOpenAngle_OffersTags()
    {
        const string text = "/// <su";
        var labels = DocCommentCompletion.GetItems(text, text.Length, null).Select(item => item.Label).ToList();

        Assert.Contains("summary", labels);
    }

    [Fact]
    public void AfterClosingAngle_OffersTags()
    {
        const string text = "/// </";
        var labels = DocCommentCompletion.GetItems(text, text.Length, null).Select(item => item.Label).ToList();

        Assert.Contains("summary", labels);
    }

    [Fact]
    public void AfterTagSpace_OffersAttributes()
    {
        const string text = "/// <param ";
        var labels = DocCommentCompletion.GetItems(text, text.Length, null).Select(item => item.Label).ToList();

        Assert.Contains("name", labels);
    }

    [Fact]
    public void InParamName_OffersParameters()
    {
        var labels = Labels("""
            /// <param name="^">
            func Add(a: i32, b: i32) { }
            """);

        Assert.Contains("a", labels);
        Assert.Contains("b", labels);
    }

    [Fact]
    public void InTypeParamName_OffersTypeParameters()
    {
        var labels = Labels("""
            /// <typeparam name="^">
            class Box<T> { }
            """);

        Assert.Contains("T", labels);
    }

    [Fact]
    public void InCref_OffersDeclarations()
    {
        var labels = Labels("""
            /// <see cref="^"/>
            class Animal { }
            """);

        Assert.Contains("Animal", labels);
    }

    [Fact]
    public void RegularComment_OffersNothing()
    {
        const string text = "// <su";

        Assert.Empty(DocCommentCompletion.GetItems(text, text.Length, null));
    }

    [Fact]
    public async Task CompletionHandler_InsideDocComment_OffersTags()
    {
        const string text = "/// <su";
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(Path, text);
        var uri = DocumentUri.FromFileSystemPath(Path);
        buffers.AddOrUpdateBuffer(uri, unit);
        var workspace = new Workspace(buffers);

        var list = await new CompletionHandler(buffers, workspace).Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = uri },
            Position = new Position(0, text.Length)
        }, CancellationToken.None);

        Assert.Contains(list.Items, item => item.Label == "summary");
    }
}

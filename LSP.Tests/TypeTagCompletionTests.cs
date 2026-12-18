using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

public class TypeTagCompletionTests
{
    private static readonly List<TagInfo> Known =
    [
        new("positive", "i32", []),
        new("even", "i32", []),
        new("not_empty", "IList<T>", ["T"])
    ];

    private static (string Text, int Offset) Caret(string textWithCaret)
    {
        var offset = textWithCaret.IndexOf('|');
        return (textWithCaret.Remove(offset, 1), offset);
    }

    [Fact]
    public void WrittenTags_ReadsTagsBeforeTheCaretInOrder()
    {
        var (text, offset) = Caret("let n: positive even |");

        Assert.Equal(["positive", "even"], TagCompletion.WrittenTags(text, offset, Known));
    }

    [Fact]
    public void WrittenTags_IgnoresWordsThatAreNotTags()
    {
        var (text, offset) = Caret("let n: Counter |");

        Assert.Empty(TagCompletion.WrittenTags(text, offset, Known));
    }

    [Fact]
    public void WrittenTags_ReadsTheTagBeingTypedAsNothing()
    {
        var (text, offset) = Caret("let n: even|");

        Assert.Empty(TagCompletion.WrittenTags(text, offset, Known));
    }

    [Fact]
    public void GetItems_OffersTagNamesWhenNoTagIsWritten()
    {
        var labels = TagCompletion.GetItems(Known, []).Select(item => item.Label).ToList();

        Assert.Contains("positive", labels);
        Assert.Contains("not_empty", labels);
        Assert.DoesNotContain("i32", labels);
    }

    [Fact]
    public void GetItems_OffersOnlyTheBaseTypesOfTheWrittenTag()
    {
        var items = TagCompletion.GetItems(Known, ["not_empty"]).ToList();

        Assert.Single(items, item => item.Label == "IList<T>");
        Assert.DoesNotContain(items, item => item.Label == "positive");
    }
}

using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// A modifier is offered only where the compiler accepts it: a type at the top level takes public, internal, abstract,
// sealed, static, async, while a member also takes private, protected and override.
public class ModifierPlacementCompletionTests
{
    private static List<string> LabelsAt(IReadOnlyList<AstNode> matchings, string text) =>
        KeywordCompletion.ItemsFor(matchings, text, text.Length).Select(item => item.Label).ToList();

    [Fact]
    public void TopLevel_OffersTypeModifiers()
    {
        var labels = LabelsAt([], "public ");

        Assert.Contains("public", labels);
        Assert.Contains("abstract", labels);
        Assert.Contains("sealed", labels);
    }

    // The compiler rejects these on a type, so they must not be offered at the top level.
    [Theory]
    [InlineData("private")]
    [InlineData("protected")]
    [InlineData("override")]
    public void TopLevel_DoesNotOfferMemberOnlyModifiers(string modifier)
    {
        Assert.DoesNotContain(modifier, LabelsAt([], "public "));
    }

    // The compiler gives `extern` no working meaning on a member and fails on a free function, so it is not offered.
    [Theory]
    [InlineData("")]
    [InlineData("class")]
    public void Extern_IsNotOffered(string context)
    {
        var matchings = context.Length == 0 ? new List<AstNode>() : new List<AstNode> { new ClassDeclaration("Shape", null, [], []) };
        Assert.DoesNotContain("extern", LabelsAt(matchings, "public "));
    }

    // Inside a class, the same member-only modifiers are valid and stay offered.
    [Theory]
    [InlineData("private")]
    [InlineData("protected")]
    [InlineData("override")]
    public void Member_StillOffersMemberModifiers(string modifier)
    {
        var classNode = new ClassDeclaration("Shape", null, [], []);
        Assert.Contains(modifier, LabelsAt([classNode], "public "));
    }
}

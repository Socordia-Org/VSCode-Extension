using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

public class TypesWithAttributeMarkerTests
{
    [Fact]
    public void FirstArgument_IsAMarkerPosition()
    {
        const string text = "func all() { return #typesWithAttribute(Co); }";
        var offset = text.IndexOf("Co", StringComparison.Ordinal) + 2;

        Assert.True(MacroCompletion.IsTypesWithAttributeMarker(text, offset));
    }

    [Fact]
    public void AfterComma_IsNotAMarkerPosition()
    {
        const string text = "func all() { return #typesWithAttribute(Command, inNamespace: \"X\"); }";
        var offset = text.IndexOf("inNamespace", StringComparison.Ordinal);

        Assert.False(MacroCompletion.IsTypesWithAttributeMarker(text, offset));
    }

    [Fact]
    public void OtherCall_IsNotAMarkerPosition()
    {
        const string text = "func all() { return #typeof(Co); }";
        var offset = text.IndexOf("Co", StringComparison.Ordinal) + 2;

        Assert.False(MacroCompletion.IsTypesWithAttributeMarker(text, offset));
    }
}

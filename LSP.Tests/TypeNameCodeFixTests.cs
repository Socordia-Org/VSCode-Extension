using Socordia.LSP.Analysis;
using Socordia.CodeAnalysis.AST;
using Xunit;

namespace Socordia.LSP.Tests;

// SOC013 is repaired by renaming the file to the name of its type.
public class TypeNameCodeFixTests
{
    [Fact]
    public void Fix_RenamesTheFileToTheNameOfItsType()
    {
        var finding = new Finding(TypeNameAnalyzer.Descriptor, "The type is 'Collection' but the file is 'Collections'.",
            (0, 6), Data: "Collection");

        var fix = Assert.Single(new TypeNameCodeFix().Fix(finding, "mixin Collection<T> for class { }"));

        Assert.Equal("Collection", fix.RenameTo);
        Assert.Empty(fix.Changes);
    }

    [Fact]
    public void Fix_OffersNothingWithoutATypeName()
    {
        var finding = new Finding(TypeNameAnalyzer.Descriptor, "The type is 'Collection' but the file is 'Collections'.",
            (0, 6), Data: null);

        Assert.Empty(new TypeNameCodeFix().Fix(finding, "mixin Collection<T> for class { }"));
    }
}

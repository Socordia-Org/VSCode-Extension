using Socordia.LSP.Configuration;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// The formatter pieces that the range and on-type handlers reuse, and the switches of the features.
public class NavigationHandlerTests
{
    // Formatting a selection starts inside the blocks that are still open above it, so the lines keep their indentation.
    [Fact]
    public void FormatFrom_StartsAtTheDepthOfTheOpenBlocks()
    {
        Assert.Equal("    let X: i32;\n    let Y: i32;",
            DocumentFormattingHandler.FormatFrom("let X: i32;\nlet Y: i32;", startDepth: 1));
    }

    [Fact]
    public void ImportSorting_OrdersARunOfImports_AndKeepsOtherLines()
    {
        var sorted = ImportSorting.Sort(["import Beta;", "import Alpha;", "let x = 1;"]);

        Assert.Equal(["import Alpha;", "import Beta;", "let x = 1;"], sorted);
    }

    [Fact]
    public void ImportSorting_IgnoresCase()
    {
        var sorted = ImportSorting.Sort(["import beta;", "import Alpha;"]);

        Assert.Equal(["import Alpha;", "import beta;"], sorted);
    }

    // The features are on for navigation and off for the ones that change the text by themselves.
    [Fact]
    public void Features_DefaultToNavigationOnAndTextChangesOff()
    {
        var features = new FeatureSettings();

        Assert.True(features.DocumentHighlight);
        Assert.True(features.SelectionRange);
        Assert.True(features.TypeDefinition);
        Assert.False(features.FormatOnSave);
        Assert.False(features.OnTypeFormatting);
    }

    [Fact]
    public void Features_ReadTheSwitchesFromTheInitializationOptions()
    {
        var features = new FeatureSettings();
        features.ReadFrom(new Dictionary<string, object> { ["features"] = new Dictionary<string, bool> { ["formatOnSave"] = true, ["typeDefinition"] = false } });

        Assert.True(features.FormatOnSave);
        Assert.False(features.TypeDefinition);
        Assert.True(features.DocumentHighlight);
    }
}
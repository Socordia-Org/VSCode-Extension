using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

public class FlagOperandDetectorTests
{
    private static bool Detect(string text, out string enumName)
    {
        return FlagOperandDetector.TryGetEnumName(text, text.Length, out enumName);
    }

    [Theory]
    [InlineData("@Permission(Access::Read | ", "Access")]
    [InlineData("@Permission(Access::Read | Access::Wr", "Access")]
    [InlineData("@Permission(Access::Read|", "Access")]
    public void AfterASingleBar_ReturnsTheEnumOfTheLastMember(string text, string expected)
    {
        Assert.True(Detect(text, out var enumName));
        Assert.Equal(expected, enumName);
    }

    [Theory]
    [InlineData("@Permission(Access::Read || ")]
    [InlineData("value |> ")]
    [InlineData("@Permission(Limit | ")]
    public void OtherOperatorsOrPlainValues_AreNotFlagOperands(string text)
    {
        Assert.False(Detect(text, out _));
    }
}

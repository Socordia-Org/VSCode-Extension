using System.Text.Json.Nodes;
using Socordia.DebugAdapter;
using Xunit;

namespace DebugAdapter.Tests;

public class ConsoleInputRoutingTests
{
    private static JsonObject Evaluate(string expression, string context) => new()
    {
        ["command"] = "evaluate",
        ["arguments"] = new JsonObject { ["expression"] = expression, ["context"] = context }
    };

    [Fact]
    public void ReplInputWhileRunning_GoesToTheProgram()
    {
        var routed = ConsoleInputRouting.TryGetProgramInput(Evaluate("15", "repl"), stopped: false, out var text);

        Assert.True(routed);
        Assert.Equal("15", text);
    }

    [Fact]
    public void ReplInputWhileStopped_StaysAnExpression()
    {
        Assert.False(ConsoleInputRouting.TryGetProgramInput(Evaluate("input", "repl"), stopped: true, out _));
    }

    [Theory]
    [InlineData("watch")]
    [InlineData("hover")]
    public void OtherContexts_AreNeverProgramInput(string context)
    {
        Assert.False(ConsoleInputRouting.TryGetProgramInput(Evaluate("input", context), stopped: false, out _));
    }
}

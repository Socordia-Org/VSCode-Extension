using System.Text.Json.Nodes;
using Socordia.DebugAdapter;
using Xunit;

namespace Socordia.DebugAdapter.Tests;

public class BreakpointLocationsTests
{
    // Line 1 is the import, line 2 the blank line, lines 3 to 5 the function. Line 6 is outside every body.
    private const string Program = """
        import System;

        func main() {
            print("hi");
        }
        let x = 1;
        """;

    [Fact]
    public void ForText_OnlyAllowsLinesInsideFunctionBodies()
    {
        var lines = BreakpointLocations.ForText(Program, "program.scs");

        Assert.Equal(new HashSet<int> { 3, 4, 5 }, lines);
    }

    [Fact]
    public void Restrict_DropsLinesOutsideBodies_AndRestoreKeepsRequestOrder()
    {
        var path = Path.Combine(Path.GetTempPath(), $"bp_{Guid.NewGuid():N}.scs");
        File.WriteAllText(path, Program);
        try
        {
            var request = new JsonObject
            {
                ["command"] = "setBreakpoints",
                ["arguments"] = new JsonObject
                {
                    ["source"] = new JsonObject { ["path"] = path },
                    ["breakpoints"] = new JsonArray(new JsonObject { ["line"] = 6 }, new JsonObject { ["line"] = 4 })
                }
            };

            var restriction = BreakpointLocations.Restrict(request);
            Assert.NotNull(restriction);

            var sent = request["arguments"]!["breakpoints"]!.AsArray();
            Assert.Single(sent);
            Assert.Equal(4, sent[0]!["line"]!.GetValue<int>());

            // The debugger answers only for the allowed line, so the response must be restored in request order.
            var response = new JsonObject
            {
                ["body"] = new JsonObject
                {
                    ["breakpoints"] = new JsonArray(new JsonObject { ["verified"] = true, ["line"] = 4 })
                }
            };

            BreakpointLocations.Restore(response, restriction!);

            var restored = response["body"]!["breakpoints"]!.AsArray();
            Assert.Equal(2, restored.Count);
            Assert.False(restored[0]!["verified"]!.GetValue<bool>());
            Assert.Equal(6, restored[0]!["line"]!.GetValue<int>());
            Assert.True(restored[1]!["verified"]!.GetValue<bool>());
            Assert.Equal(4, restored[1]!["line"]!.GetValue<int>());
        }
        finally
        {
            File.Delete(path);
        }
    }
}

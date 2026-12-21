using System.Text.Json.Nodes;
using Socordia.DebugAdapter;
using Xunit;

namespace DebugAdapter.Tests;

public class LaunchPreparationTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "dap-launch-" + Guid.NewGuid().ToString("N"));

    public LaunchPreparationTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // A leftover temp folder must not fail the test.
        }
    }

    [Fact]
    public async Task MissingProgram_IsReported()
    {
        var result = await LaunchPreparation.PrepareAsync(new JsonObject());

        Assert.False(result.Success);
        Assert.Contains("no 'program'", result.Error);
    }

    [Fact]
    public async Task DllWithoutRuntimeConfig_IsRejected()
    {
        var dll = Path.Combine(_directory, "app.dll");
        File.WriteAllBytes(dll, []);

        var result = await LaunchPreparation.PrepareAsync(new JsonObject { ["program"] = dll });

        Assert.False(result.Success);
        Assert.Contains("runtimeconfig.json", result.Error);
    }

    [Fact]
    public async Task DllWithRuntimeConfig_IsAcceptedAndCwdDefaultsToItsFolder()
    {
        var dll = Path.Combine(_directory, "app.dll");
        File.WriteAllBytes(dll, []);
        File.WriteAllText(Path.Combine(_directory, "app.runtimeconfig.json"), "{}");
        var args = new JsonObject { ["program"] = dll };

        var result = await LaunchPreparation.PrepareAsync(args);

        Assert.True(result.Success, result.Error);
        Assert.Equal(Path.GetFullPath(dll), args["program"]!.GetValue<string>());
        Assert.Equal(_directory, args["cwd"]!.GetValue<string>());
    }

    [Fact]
    public async Task RelativeProgram_ResolvesAgainstCwd()
    {
        var dll = Path.Combine(_directory, "app.dll");
        File.WriteAllBytes(dll, []);
        File.WriteAllText(Path.Combine(_directory, "app.runtimeconfig.json"), "{}");
        var args = new JsonObject { ["program"] = "app.dll", ["cwd"] = _directory };

        var result = await LaunchPreparation.PrepareAsync(args);

        Assert.True(result.Success, result.Error);
        Assert.Equal(Path.GetFullPath(dll), args["program"]!.GetValue<string>());
    }

    // A .scs file with no project around it is compiled on its own and launched from its compiled assembly.
    [Fact]
    public async Task LooseScsFile_IsCompiledAndLaunched()
    {
        var source = Path.Combine(_directory, "loose.scs");
        File.WriteAllText(source, "func main()\n{\n    print(\"Hello World\");\n}\n");
        var args = new JsonObject { ["program"] = source };

        var result = await LaunchPreparation.PrepareAsync(args);

        Assert.True(result.Success, result.Error);
        var program = args["program"]!.GetValue<string>();
        Assert.EndsWith(".dll", program);
        Assert.True(File.Exists(program));
        Assert.True(File.Exists(Path.ChangeExtension(program, ".runtimeconfig.json")));
        Assert.Equal(_directory, args["cwd"]!.GetValue<string>());
    }

    [Fact]
    public async Task MissingDll_IsReported()
    {
        var result = await LaunchPreparation.PrepareAsync(
            new JsonObject { ["program"] = Path.Combine(_directory, "missing.dll") });

        Assert.False(result.Success);
        Assert.Contains("does not exist", result.Error);
    }
}

using Socordia.DebugAdapter;
using Xunit;

namespace DebugAdapter.Tests;

public class NetcoredbgLocatorTests
{
    [Fact]
    public void EnvironmentOverride_WinsWhenTheFileExists()
    {
        var previous = Environment.GetEnvironmentVariable(NetcoredbgLocator.EnvironmentVariable);
        var file = Path.GetTempFileName();
        try
        {
            Environment.SetEnvironmentVariable(NetcoredbgLocator.EnvironmentVariable, file);

            Assert.Equal(file, NetcoredbgLocator.Find());
        }
        finally
        {
            Environment.SetEnvironmentVariable(NetcoredbgLocator.EnvironmentVariable, previous);
            File.Delete(file);
        }
    }

    [Fact]
    public void EnvironmentOverride_IgnoredWhenTheFileIsMissing()
    {
        var previous = Environment.GetEnvironmentVariable(NetcoredbgLocator.EnvironmentVariable);
        var missing = Path.Combine(Path.GetTempPath(), "does-not-exist-" + Guid.NewGuid().ToString("N"));
        try
        {
            Environment.SetEnvironmentVariable(NetcoredbgLocator.EnvironmentVariable, missing);

            Assert.NotEqual(missing, NetcoredbgLocator.Find());
        }
        finally
        {
            Environment.SetEnvironmentVariable(NetcoredbgLocator.EnvironmentVariable, previous);
        }
    }
}

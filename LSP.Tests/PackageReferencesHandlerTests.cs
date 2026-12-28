using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

public class PackageReferencesHandlerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "socordia-packages-" + Guid.NewGuid().ToString("N"));

    public PackageReferencesHandlerTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    // A version can be an attribute or an element, and both are read as the version the project pins.
    [Fact]
    public async Task Handle_ReadsVersionsWrittenAsAttributeOrElement()
    {
        var project = Path.Combine(_root, "App.csproj");
        File.WriteAllText(project, """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <PackageReference Include="Newtonsoft.Json" Version="13.0.3" />
                <PackageReference Include="Serilog">
                  <Version>3.1.1</Version>
                </PackageReference>
              </ItemGroup>
            </Project>
            """);

        var result = await new PackageReferencesHandler().Handle(new PackageReferencesParams(project), CancellationToken.None);

        Assert.Null(result.Error);
        Assert.Equal(["Newtonsoft.Json", "Serilog"], result.Packages.Select(package => package.Id));
        Assert.Equal(["13.0.3", "3.1.1"], result.Packages.Select(package => package.Version));
    }

    [Fact]
    public async Task Handle_ReportsAMissingProjectFile()
    {
        var result = await new PackageReferencesHandler().Handle(
            new PackageReferencesParams(Path.Combine(_root, "Missing.csproj")), CancellationToken.None);

        Assert.Empty(result.Packages);
        Assert.NotNull(result.Error);
    }
}

using System.Diagnostics;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// A library's type summary comes from the XML file the compiler writes next to the assembly.
public class LibraryDocumentationTests
{
    [Fact]
    public void SummaryOf_ReturnsTheSummaryTheLibraryDocumentsForItsType()
    {
        var directory = Path.Combine(Path.GetTempPath(), "lsp-libdoc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var source = Path.Combine(directory, "shapes.scs");
        var assembly = Path.Combine(directory, "Shapes.dll");
        File.WriteAllText(source, "/// <summary>A point on the plane.</summary>\nclass Point { let x: i32; }\n");

        var compiler = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "Socordia", "src", "SocordiaC", "bin", "Debug", "net11.0", "SocordiaC.dll"));
        var psi = new ProcessStartInfo("dotnet") { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var argument in new[] { compiler, source, "--library", "--documentation", "--root-namespace", "Shapes", "--output-path", assembly })
            psi.ArgumentList.Add(argument);
        using (var process = Process.Start(psi)!)
        {
            process.StandardOutput.ReadToEnd();
            process.StandardError.ReadToEnd();
            process.WaitForExit();
            Assert.Equal(0, process.ExitCode);
        }

        var loaded = System.Reflection.Assembly.LoadFrom(assembly);
        var point = loaded.GetType("Shapes.Point", throwOnError: true)!;

        Assert.Equal("A point on the plane.", LibraryDocumentation.SummaryOf(point));
    }

    [Fact]
    public void SummaryOf_NoXmlFile_ReturnsNull()
    {
        var type = typeof(LibraryDocumentationTests);

        Assert.Null(LibraryDocumentation.SummaryOf(type));
    }
}

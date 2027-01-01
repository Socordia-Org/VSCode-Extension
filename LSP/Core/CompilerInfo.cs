using System.Reflection;
using System.Text.RegularExpressions;
using Socordia.CodeAnalysis.Parsing;

namespace Socordia.LSP.Core;

// The compiler the server was built with.
public static class CompilerInfo
{
    private static readonly Assembly Compiler = typeof(Parser).Assembly;

    public static string Version { get; } =
        Compiler.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";

    public static Version? SdkVersion { get; } = System.Version.TryParse(
        Compiler.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == "SocordiaSdkVersion")?.Value, out var version)
        ? version
        : null;

    // A warning when the project is built with a newer SDK than the server knows, otherwise null.
    public static string? NewerSdkWarning(string projectFileText)
    {
        var match = Regex.Match(projectFileText, """Sdk\s*=\s*"Socordia\.Sdk/([0-9]+(\.[0-9]+){1,3})""");

        if (!match.Success || SdkVersion is null
                           || !System.Version.TryParse(match.Groups[1].Value, out var used) || used <= SdkVersion)
            return null;

        return $"This project uses Socordia.Sdk {used}, but the language server was built for {SdkVersion}. "
               + "Update the Socordia extension; newer syntax may be reported as an error.";
    }
}

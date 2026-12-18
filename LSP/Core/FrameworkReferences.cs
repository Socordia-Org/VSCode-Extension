namespace Socordia.LSP.Core;

// The reference assemblies of the newest installed .NET runtime. They declare the framework types, such as
// System.Collections.Generic.ICollection<T>, that a Socordia project uses without referencing them as a package.
public static class FrameworkReferences
{
    private static readonly Lazy<IReadOnlyList<string>> Assemblies = new(Load);

    public static IReadOnlyList<string> Assembly => Assemblies.Value;

    private static IReadOnlyList<string> Load()
    {
        foreach (var root in DotnetRoots())
        {
            var packs = Path.Combine(root, "packs", "Microsoft.NETCore.App.Ref");
            if (!Directory.Exists(packs))
                continue;

            var version = Directory.GetDirectories(packs)
                .OrderByDescending(path => ParseVersion(Path.GetFileName(path)))
                .FirstOrDefault();
            if (version is null)
                continue;

            var framework = Directory.GetDirectories(Path.Combine(version, "ref"))
                .OrderByDescending(Path.GetFileName)
                .FirstOrDefault();
            if (framework is not null)
                return Directory.GetFiles(framework, "*.dll");
        }

        return [];
    }

    private static IEnumerable<string> DotnetRoots()
    {
        var environment = Environment.GetEnvironmentVariable("DOTNET_ROOT");
        if (!string.IsNullOrEmpty(environment))
            yield return environment;

        if (OperatingSystem.IsWindows())
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet");
        else if (OperatingSystem.IsMacOS())
            yield return "/usr/local/share/dotnet";
        else
        {
            yield return "/usr/share/dotnet";
            yield return "/usr/lib/dotnet";
        }
    }

    private static Version ParseVersion(string? name) =>
        Version.TryParse(name, out var version) ? version : new Version(0, 0);
}

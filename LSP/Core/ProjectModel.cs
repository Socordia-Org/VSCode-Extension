using System.Xml.Linq;

namespace Socordia.LSP.Core;

// Reads the project files in the open folder and works out which DLLs each one references, so the workspace
// knows the libraries that its documents can use. Only the project file is parsed; no MSBuild evaluation runs.
public sealed class ProjectModel
{
    private static readonly string DefaultNuGetRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");

    private readonly string _nuGetRoot;
    private readonly Dictionary<string, ProjectInfo> _projects = new(StringComparer.OrdinalIgnoreCase);

    public ProjectModel() : this(DefaultNuGetRoot)
    {
    }

    private ProjectModel(string nuGetRoot) => _nuGetRoot = nuGetRoot;

    public IReadOnlyDictionary<string, ProjectInfo> Projects => _projects;

    // Loads every project file below the folder. Build outputs and the nested obj/bin folders are skipped.
    public static ProjectModel Load(string folder) => Load(folder, null);

    // nuGetRoot overrides the package cache, so tests can point at a temporary cache.
    public static ProjectModel Load(string folder, string? nuGetRoot)
    {
        var model = new ProjectModel(nuGetRoot ?? DefaultNuGetRoot);
        if (!Directory.Exists(folder))
            return model;

        // Junctions and symlinks are not followed, and node_modules is skipped. A link back into the folder would
        // otherwise make the walk recurse until the path becomes too long.
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
            IgnoreInaccessible = true,
        };

        foreach (var file in Directory.EnumerateFiles(folder, "*.*proj", options))
        {
            if (IsBuildOutput(file))
                continue;

            if (!file.EndsWith(".scsproj", StringComparison.OrdinalIgnoreCase) &&
                !file.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                continue;

            try
            {
                model._projects[Path.GetFullPath(file)] = ReadProject(Path.GetFullPath(file), model._nuGetRoot);
            }
            catch (Exception exception) when (exception is System.Xml.XmlException or IOException or UnauthorizedAccessException)
            {
                // A project file that cannot be read is skipped, so one broken file does not hide the others.
            }
        }

        return model;
    }

    // True for the folders a build writes: their files are copies of the sources, so the editor must not read them
    // as documents of their own. A name that merely contains `bin` or `obj` stays a source folder.
    public static bool IsBuildOutput(string path)
    {
        var segments = Path.GetFullPath(path)
            .Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
                StringSplitOptions.RemoveEmptyEntries);

        return segments.Any(segment =>
            segment.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
            segment.Equals("obj", StringComparison.OrdinalIgnoreCase) ||
            segment.Equals("node_modules", StringComparison.OrdinalIgnoreCase));
    }

    // The project file nearest to a document, or null when the document belongs to no project.
    public static string? FindProjectFile(string documentPath)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(documentPath));

        // The walk is bounded so a stray document does not make a folder high above it its project root.
        for (var depth = 0; directory is not null && depth < 8; depth++)
        {
            try
            {
                var project = Directory.EnumerateFiles(directory, "*.*proj").FirstOrDefault(IsProjectFile);
                if (project is not null)
                    return Path.GetFullPath(project);
            }
            catch (Exception)
            {
                // An unreadable folder is simply not a project root.
            }

            directory = Path.GetDirectoryName(directory);
        }

        return null;
    }

    public static string? FindProjectDirectory(string documentPath) =>
        FindProjectFile(documentPath) is { } projectFile ? Path.GetDirectoryName(projectFile) : null;

    // The directories of a project and of the Socordia projects it references, so their sources can be loaded too.
    public static IEnumerable<string> ProjectDirectories(string projectFile)
    {
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<string>();
        pending.Push(Path.GetFullPath(projectFile));

        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (!visited.Add(current) || !File.Exists(current))
                continue;

            var directory = Path.GetDirectoryName(current);
            if (directory is not null)
                yield return directory;

            ProjectInfo info;
            try
            {
                info = ReadProject(current, DefaultNuGetRoot);
            }
            catch (Exception)
            {
                continue;
            }

            foreach (var reference in info.ProjectReferences)
            {
                if (reference.EndsWith(".scsproj", StringComparison.OrdinalIgnoreCase))
                    pending.Push(reference);
            }
        }
    }

    // The source directories of the project and of all projects in the same solution, or of sibling projects next
    // to its project folder when no solution file exists. Used by rename to reach consumers across assembly boundaries.
    public static IEnumerable<string> RelatedProjectDirectories(string projectFile)
    {
        var fullProject = Path.GetFullPath(projectFile);
        var projectDirectory = Path.GetDirectoryName(fullProject);
        var solutionDirectory = FindSolutionDirectory(projectDirectory);

        if (solutionDirectory is not null)
        {
            ProjectModel? model = null;
            try
            {
                model = Load(solutionDirectory);
            }
            catch (Exception)
            {
                yield break;
            }

            foreach (var project in model.Projects.Keys)
                foreach (var directory in ProjectDirectories(project))
                    yield return directory;

            yield break;
        }

        if (projectDirectory is null)
            yield break;

        var parent = Path.GetDirectoryName(projectDirectory);
        if (parent is null || string.Equals(parent, Path.GetPathRoot(parent), StringComparison.OrdinalIgnoreCase))
            yield break;

        var projects = new List<string>();
        try
        {
            projects.AddRange(Directory.EnumerateFiles(parent, "*.scsproj", SearchOption.TopDirectoryOnly));
            foreach (var child in Directory.EnumerateDirectories(parent))
            {
                if (IsBuildOutput(child))
                    continue;

                projects.AddRange(Directory.EnumerateFiles(child, "*.scsproj", SearchOption.TopDirectoryOnly));
            }
        }
        catch (Exception)
        {
            yield break;
        }

        foreach (var project in projects.Distinct(StringComparer.OrdinalIgnoreCase))
            foreach (var directory in ProjectDirectories(project))
                yield return directory;
    }

    private static string? FindSolutionDirectory(string? directory)
    {
        for (var depth = 0; directory is not null && depth < 8; depth++, directory = Path.GetDirectoryName(directory))
        {
            try
            {
                if (Directory.EnumerateFiles(directory, "*.sln", SearchOption.TopDirectoryOnly).Any() ||
                    Directory.EnumerateFiles(directory, "*.slnx", SearchOption.TopDirectoryOnly).Any())
                    return directory;
            }
            catch (Exception)
            {
                // An unreadable folder simply holds no solution.
            }
        }

        return null;
    }

    private static bool IsProjectFile(string file) =>
        file.EndsWith(".scsproj", StringComparison.OrdinalIgnoreCase) ||
        file.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase);

    // All DLL paths a project can reach, including those of the projects it references, transitively.
    public IEnumerable<string> ReachableAssemblies(string projectPath)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var stack = new Stack<string>();
        stack.Push(Path.GetFullPath(projectPath));

        while (stack.Count > 0)
        {
            var current = stack.Pop();
            if (!seen.Add(current) || !_projects.TryGetValue(current, out var info))
                continue;

            foreach (var dll in info.AssemblyPaths)
                yield return dll;

            foreach (var reference in info.ProjectReferences)
                stack.Push(reference);
        }
    }

    // The analyzer DLLs listed by a project and by the projects it references, transitively. Only these run as
    // analyzers, so a library that is merely referenced cannot add diagnostics.
    public IEnumerable<string> ReachableAnalyzers(string projectPath)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var stack = new Stack<string>();
        stack.Push(Path.GetFullPath(projectPath));

        while (stack.Count > 0)
        {
            var current = stack.Pop();
            if (!seen.Add(current) || !_projects.TryGetValue(current, out var info))
                continue;

            foreach (var analyzer in info.AnalyzerPaths)
                yield return analyzer;

            foreach (var reference in info.ProjectReferences)
                stack.Push(reference);
        }
    }

    // The project file that contains the given document, or null when it lies outside every project.
    public string? ProjectOf(string documentPath)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(documentPath));

        // Compared like the dictionary that holds the projects: the editor can report a path in another casing than
        // the folder scan did, and both still name the same directory.
        while (directory is not null)
        {
            var match = _projects.Keys.FirstOrDefault(p =>
                string.Equals(Path.GetDirectoryName(p), directory, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
                return match;

            directory = Path.GetDirectoryName(directory);
        }

        return null;
    }

    private static ProjectInfo ReadProject(string projectPath, string nuGetRoot)
    {
        var directory = Path.GetDirectoryName(projectPath)!;
        var document = XDocument.Load(projectPath);

        var assemblies = new List<string>();
        var projectReferences = new List<string>();
        var analyzers = new List<string>();
        string? languageVersion = null;

        foreach (var element in document.Descendants())
        {
            switch (element.Name.LocalName)
            {
                case "SocordiaLangVersion":
                    languageVersion ??= element.Value.Trim();
                    break;

                // Analyzer DLLs listed by the project. Roslyn loads only these, not every referenced library.
                case "SocordiaAnalyzer":
                    var analyzer = element.Attribute("Include")?.Value;
                    if (analyzer is not null)
                        analyzers.Add(Path.GetFullPath(Path.Combine(directory, analyzer)));
                    break;

                case "ProjectReference":
                    var referenced = element.Attribute("Include")?.Value;
                    if (referenced is not null)
                        projectReferences.Add(Path.GetFullPath(Path.Combine(directory, referenced)));
                    break;

                case "PackageReference":
                    var package = element.Attribute("Include")?.Value;
                    var version = element.Attribute("Version")?.Value ?? element.Element("Version")?.Value;
                    if (package is not null)
                    {
                        assemblies.AddRange(PackageAssemblies(package, version, nuGetRoot));
                        analyzers.AddRange(PackageAnalyzers(package, version, nuGetRoot));
                    }
                    break;

                case "Reference":
                    var hint = element.Element(element.Name.Namespace + "HintPath")?.Value
                               ?? element.Element("HintPath")?.Value;
                    if (hint is not null)
                    {
                        var resolved = ExpandHint(hint, directory);
                        if (File.Exists(resolved))
                            assemblies.Add(resolved);
                    }
                    break;
            }
        }

        return new ProjectInfo(assemblies, projectReferences, analyzers, languageVersion);
    }

    // Finds the DLLs of a NuGet package in the local cache. The requested version is used when present,
    // otherwise the newest cached version.
    private static IEnumerable<string> PackageAssemblies(string package, string? version, string nuGetRoot)
    {
        if (PackageVersionDirectory(package, version, nuGetRoot) is not { } versionDir)
            yield break;

        var libDir = Path.Combine(versionDir, "lib");
        if (!Directory.Exists(libDir))
            yield break;

        var targetDir = Directory.GetDirectories(libDir).OrderByDescending(d => d).FirstOrDefault();
        if (targetDir is null)
            yield break;

        foreach (var dll in Directory.GetFiles(targetDir, "*.dll"))
            yield return dll;
    }

    // Analyzer packages carry their assembly under analyzers/socordia/, the same folder the build task reads.
    private static IEnumerable<string> PackageAnalyzers(string package, string? version, string nuGetRoot)
    {
        if (PackageVersionDirectory(package, version, nuGetRoot) is not { } versionDir)
            yield break;

        var analyzerDir = Path.Combine(versionDir, "analyzers", "socordia");
        if (!Directory.Exists(analyzerDir))
            yield break;

        foreach (var dll in Directory.GetFiles(analyzerDir, "*.dll"))
            yield return dll;
    }

    private static string? PackageVersionDirectory(string package, string? version, string nuGetRoot)
    {
        var packageDir = Path.Combine(nuGetRoot, package.ToLowerInvariant());
        if (!Directory.Exists(packageDir))
            return null;

        return version is not null && Directory.Exists(Path.Combine(packageDir, version))
            ? Path.Combine(packageDir, version)
            : Directory.GetDirectories(packageDir).OrderByDescending(d => d).FirstOrDefault();
    }

    // Expands $(NuGetPackageRoot) and resolves relative hint paths against the project folder.
    private static string ExpandHint(string hint, string directory)
    {
        var expanded = hint.Replace("$(NuGetPackageRoot)", DefaultNuGetRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        return Path.GetFullPath(Path.Combine(directory, expanded));
    }
}

// LanguageVersion is the value of SocordiaLangVersion, or null when the project does not set one.
public sealed record ProjectInfo(
    IReadOnlyList<string> AssemblyPaths,
    IReadOnlyList<string> ProjectReferences,
    IReadOnlyList<string> AnalyzerPaths,
    string? LanguageVersion = null);

using System.Text.Json;
using System.Xml.Linq;

namespace Socordia.LSP.Core;

// Reads project files and the restore graph so the workspace knows the available libraries without running MSBuild.
public sealed class ProjectModel
{
    private static string DefaultNuGetRoot => Environment.GetEnvironmentVariable("NUGET_PACKAGES") ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
    private static readonly StringComparer Paths = Workspace.Paths;
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    private readonly string _nuGetRoot;
    private readonly Dictionary<string, ProjectInfo> _projects = new(Paths);
    private readonly Dictionary<string, string> _ownerByDirectory = new(Paths);

    public ProjectModel() : this(DefaultNuGetRoot)
    {
    }

    private ProjectModel(string nuGetRoot) => _nuGetRoot = nuGetRoot;

    public IReadOnlyDictionary<string, ProjectInfo> Projects => _projects;

    public static ProjectModel Load(string folder) => Load(folder, null);

    public static ProjectModel Load(string folder, string? nuGetRoot) => Load([folder], [], nuGetRoot);

    internal static ProjectModel Load(IEnumerable<string> folders, IEnumerable<string> initialProjects,
        string? nuGetRoot = null)
    {
        var model = new ProjectModel(nuGetRoot ?? DefaultNuGetRoot);
        var files = new Queue<string>(initialProjects);
        var scannedDirectories = new HashSet<string>(Paths);
        foreach (var folder in folders)
            foreach (var file in ProjectFiles(folder, scannedDirectories))
                files.Enqueue(file);

        var visited = new HashSet<string>(Paths);

        while (files.TryDequeue(out var file))
        {
            var path = Path.GetFullPath(file);
            if (!visited.Add(path))
                continue;

            try
            {
                var info = ReadProject(path, model._nuGetRoot);
                model._projects.Add(path, info);
                foreach (var reference in info.ProjectReferences.Where(IsProjectFile))
                    files.Enqueue(reference);

                // A referenced or standalone project may have a nested project with its own source scope.
                if (IsSocordiaProject(path))
                {
                    var directory = Path.GetDirectoryName(path)!;
                    if (!model._ownerByDirectory.TryGetValue(directory, out var owner) || Paths.Compare(path, owner) < 0)
                        model._ownerByDirectory[directory] = path;

                    foreach (var nested in ProjectFiles(directory, scannedDirectories))
                        files.Enqueue(nested);
                }
            }
            catch (Exception exception) when (exception is System.Xml.XmlException or IOException or UnauthorizedAccessException or ArgumentException)
            {
                // A bad project must not hide neighboring projects.
            }
        }

        return model;
    }

    private static IEnumerable<string> ProjectFiles(string root, HashSet<string> scannedDirectories)
    {
        if (!Directory.Exists(root) || IsBuildOutput(root))
            yield break;

        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.TryPop(out var directory))
        {
            if (!scannedDirectories.Add(directory))
                continue;

            string[] files;
            DirectoryInfo[] folders;
            try
            {
                files = Directory.GetFiles(directory, "*.*proj");
                folders = new DirectoryInfo(directory).GetDirectories();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var file in files.Where(IsProjectFile).Order(Paths))
                yield return file;

            foreach (var folder in folders)
            {
                if (!folder.Attributes.HasFlag(FileAttributes.ReparsePoint) && !IsBuildOutput(folder.FullName))
                    pending.Push(folder.FullName);
            }
        }
    }

    internal bool ReferencesProject(string path) => _projects.Values.Any(project => project.ProjectReferences.Contains(path, Paths));

    internal bool ReferencesAssets(string path) => _projects.Values.Any(project => Paths.Equals(path, project.AssetsFile));

    internal IEnumerable<string> SocordiaSourceDirectories => _ownerByDirectory.Keys;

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
    public static string? FindProjectFile(string documentPath) => FindProjectFile(documentPath,
        socordiaOnly: documentPath.EndsWith(".scs", StringComparison.OrdinalIgnoreCase));

    internal static string? FindSocordiaProjectFile(string documentPath) => FindProjectFile(documentPath, socordiaOnly: true);

    private static string? FindProjectFile(string documentPath, bool socordiaOnly)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(documentPath));

        // The walk is bounded so a stray document does not make a folder high above it its project root.
        for (var depth = 0; directory is not null && depth < 8; depth++)
        {
            try
            {
                var project = Directory.EnumerateFiles(directory, "*.*proj").Where(file => IsProjectFile(file) &&
                    (!socordiaOnly || IsSocordiaProject(file)))
                    .OrderByDescending(IsSocordiaProject).ThenBy(file => file, Paths).FirstOrDefault();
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
        var visited = new HashSet<string>(Paths);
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

        foreach (var project in projects.Distinct(Paths))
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

    // The solution of a folder, preferring the `.slnx` format over the `.sln` one, or null when the folder has none.
    public static string? SolutionFileIn(string directory)
    {
        try
        {
            return Directory.EnumerateFiles(directory, "*.slnx", SearchOption.TopDirectoryOnly).OrderBy(file => file, Paths).FirstOrDefault()
                ?? Directory.EnumerateFiles(directory, "*.sln", SearchOption.TopDirectoryOnly).OrderBy(file => file, Paths).FirstOrDefault();
        }
        catch (Exception)
        {
            // An unreadable folder simply holds no solution.
            return null;
        }
    }

    internal static bool IsProjectFile(string file) => IsSocordiaProject(file) ||
        file.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase);

    private static bool IsSocordiaProject(string file) => file.EndsWith(".scsproj", StringComparison.OrdinalIgnoreCase);

    // All referenced projects, including the project itself, with cycle detection.
    internal IEnumerable<string> ReachableProjects(string projectPath)
    {
        var seen = new HashSet<string>(Paths);
        var stack = new Stack<string>();
        stack.Push(Path.GetFullPath(projectPath));

        while (stack.TryPop(out var current))
        {
            if (!seen.Add(current) || !_projects.TryGetValue(current, out var info))
                continue;

            yield return current;
            foreach (var reference in info.ProjectReferences)
                stack.Push(reference);
        }
    }

    public IEnumerable<string> ReachableAssemblies(string projectPath) => ReachableAssets(projectPath,
        project => project.DirectAssemblies, project => project.PackageAssemblies);

    public IEnumerable<string> ReachableAnalyzers(string projectPath) => ReachableAssets(projectPath,
        project => project.DirectAnalyzers, project => project.PackageAnalyzers);

    private IEnumerable<string> ReachableAssets(string projectPath, Func<ProjectInfo, IReadOnlyList<string>> direct,
        Func<ProjectInfo, IReadOnlyList<string>> packages)
    {
        var root = Path.GetFullPath(projectPath);
        var resolved = _projects.GetValueOrDefault(root)?.HasResolvedPackages == true;
        foreach (var project in ReachableProjects(root))
        {
            var info = _projects[project];
            foreach (var path in direct(info))
                yield return path;

            // An assets target already describes the root's transitive NuGet graph, including any version overrides.
            if (!resolved || Paths.Equals(project, root))
            {
                foreach (var path in packages(info))
                    yield return path;
            }
        }
    }

    // The project file that contains the given document, or null when it lies outside every project.
    public string? ProjectOf(string documentPath)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(documentPath));

        while (directory is not null)
        {
            if (_ownerByDirectory.TryGetValue(directory, out var project))
                return project;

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
        var packages = new List<(string Name, string? Version)>();
        var targetFramework = ProjectProperty(document, "TargetFramework") ??
                              ProjectProperty(document, "TargetFrameworks")?.Split(';', StringSplitOptions.TrimEntries)[0];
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
                        analyzers.Add(ResolvePath(directory, analyzer));
                    break;

                case "ProjectReference":
                    var referenced = element.Attribute("Include")?.Value;
                    if (referenced is not null)
                        projectReferences.Add(ResolvePath(directory, referenced));
                    break;

                case "PackageReference":
                    var package = element.Attribute("Include")?.Value;
                    var version = element.Attribute("Version")?.Value ?? element.Element(element.Name.Namespace + "Version")?.Value;
                    if (package is not null)
                        packages.Add((package, version));
                    break;

                case "Reference":
                    var hint = element.Element(element.Name.Namespace + "HintPath")?.Value
                               ?? element.Element("HintPath")?.Value;
                    if (hint is not null)
                    {
                        var resolved = ExpandHint(hint, directory, nuGetRoot);
                        if (File.Exists(resolved))
                            assemblies.Add(resolved);
                    }
                    break;
            }
        }

        var assetsFile = AssetsPath(document, directory);
        var assets = ReadAssets(assetsFile, targetFramework);
        var packageAssemblies = assets?.Assemblies ?? packages
            .SelectMany(package => PackageAssemblies(package.Name, package.Version, nuGetRoot, targetFramework)).ToList();
        var packageAnalyzers = assets?.Analyzers ?? packages
            .SelectMany(package => PackageAnalyzers(package.Name, package.Version, nuGetRoot)).ToList();
        return new ProjectInfo(assemblies.Concat(packageAssemblies).ToList(), projectReferences,
            analyzers.Concat(packageAnalyzers).ToList(), languageVersion)
        {
            DirectAssemblies = assemblies,
            DirectAnalyzers = analyzers,
            PackageAssemblies = packageAssemblies,
            PackageAnalyzers = packageAnalyzers,
            HasResolvedPackages = assets is not null,
            AssetsFile = assetsFile
        };
    }

    private static string? ProjectProperty(XDocument document, string name) => document.Descendants()
        .FirstOrDefault(element => element.Name.LocalName == name && !string.IsNullOrWhiteSpace(element.Value))?.Value.Trim();

    private static string AssetsPath(XDocument document, string directory)
    {
        var explicitPath = ProjectProperty(document, "ProjectAssetsFile");
        if (explicitPath is not null && !explicitPath.Contains("$(", StringComparison.Ordinal))
            return ResolvePath(directory, explicitPath);

        var intermediate = ProjectProperty(document, "MSBuildProjectExtensionsPath") ??
                           ProjectProperty(document, "BaseIntermediateOutputPath") ?? "obj";
        return Path.Combine(ResolvePath(directory, intermediate.Contains("$(", StringComparison.Ordinal) ? "obj" : intermediate),
            "project.assets.json");
    }

    private sealed record PackageAssets(IReadOnlyList<string> Assemblies, IReadOnlyList<string> Analyzers);

    private static PackageAssets? ReadAssets(string path, string? framework)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var document = JsonDocument.Parse(file);
            var root = document.RootElement;
            var targets = Properties(root, "targets").ToArray();
            var aliases = root.TryGetProperty("project", out var project) ? Properties(project, "frameworks").ToArray() : [];
            var alias = aliases.Where(item => Names.Equals(StringProperty(item.Value, "targetAlias"), framework))
                .Select(item => item.Name).FirstOrDefault();
            var target = targets.Where(item => Names.Equals(item.Name, framework) || Names.Equals(item.Name, alias))
                .Select(item => item.Value).FirstOrDefault();
            if (target.ValueKind == JsonValueKind.Undefined && framework is null)
                target = targets.Where(item => !item.Name.Contains('/')).Select(item => item.Value).FirstOrDefault();
            if (target.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("libraries", out var libraryIndex) || libraryIndex.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("packageFolders", out var packageFolders) || packageFolders.ValueKind != JsonValueKind.Object)
                return null;

            var libraries = libraryIndex.EnumerateObject().ToDictionary(library => library.Name, library => library.Value, Names);
            var folders = packageFolders.EnumerateObject().Select(folder => folder.Name).ToArray();
            var assemblies = new List<string>();
            var analyzers = new List<string>();
            foreach (var dependency in target.EnumerateObject())
            {
                if (!libraries.TryGetValue(dependency.Name, out var library) ||
                    !Names.Equals(StringProperty(library, "type"), "package") ||
                    StringProperty(library, "path") is not { } relative)
                    continue;

                var package = folders.Select(folder => PathUnder(folder, relative))
                    .FirstOrDefault(folder => folder is not null && Directory.Exists(folder));
                if (package is null)
                    continue;

                foreach (var asset in Properties(dependency.Value, "compile"))
                    AddDll(assemblies, package, asset.Name);

                if (library.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Array)
                {
                    foreach (var fileEntry in files.EnumerateArray())
                    {
                        if (fileEntry.ValueKind == JsonValueKind.String && fileEntry.GetString() is { } entry &&
                            entry.StartsWith("analyzers/socordia/", StringComparison.OrdinalIgnoreCase))
                            AddDll(analyzers, package, entry);
                    }
                }
            }

            return new PackageAssets(assemblies, analyzers);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    private static IEnumerable<JsonProperty> Properties(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var child) &&
        child.ValueKind == JsonValueKind.Object ? child.EnumerateObject() : [];

    private static string? StringProperty(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string? PathUnder(string root, string relative)
    {
        if (Path.IsPathRooted(relative))
            return null;

        root = Path.GetFullPath(root);
        var full = Path.GetFullPath(Path.Combine(root, relative));
        var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        return full.StartsWith(prefix, Workspace.PathComparison) ? full : null;
    }

    private static void AddDll(List<string> paths, string root, string relative)
    {
        if (relative.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) &&
            PathUnder(root, relative) is { } full && File.Exists(full))
            paths.Add(full);
    }

    // Finds the DLLs of a NuGet package in the local cache. The requested version is used when present,
    // otherwise the newest cached version.
    private static IEnumerable<string> PackageAssemblies(string package, string? version, string nuGetRoot, string? framework)
    {
        if (PackageVersionDirectory(package, version, nuGetRoot) is not { } versionDir)
            yield break;

        var libDir = Path.Combine(versionDir, "lib");
        if (!Directory.Exists(libDir))
            yield break;

        var targets = Directory.GetDirectories(libDir);
        var targetDir = targets.FirstOrDefault(d => Names.Equals(Path.GetFileName(d), framework))
                        ?? targets.OrderByDescending(d => d, Paths).FirstOrDefault();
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
    private static string ExpandHint(string hint, string directory, string nuGetRoot)
    {
        var expanded = hint.Replace("$(NuGetPackageRoot)", nuGetRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        return ResolvePath(directory, expanded);
    }

    private static string ResolvePath(string directory, string path) =>
        Path.GetFullPath(Path.Combine(directory, path.Replace('\\', Path.DirectorySeparatorChar)));
}

// LanguageVersion is the value of SocordiaLangVersion, or null when the project does not set one.
public sealed record ProjectInfo(
    IReadOnlyList<string> AssemblyPaths,
    IReadOnlyList<string> ProjectReferences,
    IReadOnlyList<string> AnalyzerPaths,
    string? LanguageVersion = null)
{
    internal IReadOnlyList<string> DirectAssemblies { get; init; } = AssemblyPaths;
    internal IReadOnlyList<string> DirectAnalyzers { get; init; } = AnalyzerPaths;
    internal IReadOnlyList<string> PackageAssemblies { get; init; } = [];
    internal IReadOnlyList<string> PackageAnalyzers { get; init; } = [];
    internal bool HasResolvedPackages { get; init; }
    internal string? AssetsFile { get; init; }
}

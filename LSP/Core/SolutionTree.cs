using System.Xml.Linq;

namespace Socordia.LSP.Core;

// A node of the solution tree: a solution folder or a project of the solution.
public sealed record SolutionNode(string Label, string Kind, string? Path, IReadOnlyList<SolutionNode> Children);

// Reads the structure of a solution: its projects and solution folders. The `.slnx` format is XML and is the preferred
// format; the `.sln` text format is still read, so older solutions keep working. Both keep a project's path relative to
// the solution.
public static class SolutionTree
{
    // Solution folders carry this project type GUID in a `.sln`; they have no file of their own.
    private const string SolutionFolderType = "{2150E333-8FDC-42A3-9474-1A3956D46DE8}";

    public static IReadOnlyList<SolutionNode> Read(string solutionPath)
    {
        var directory = Path.GetDirectoryName(solutionPath)!;

        var nodes = Path.GetExtension(solutionPath).Equals(".slnx", StringComparison.OrdinalIgnoreCase)
            ? ReadSlnx(solutionPath, directory)
            : ReadSln(solutionPath, directory);

        return nodes.Select(WithReferences).ToList();
    }

    // A single project that is in no solution, as the outline shows it: the project node with its references below it,
    // the shape a project of a solution has as well.
    public static IReadOnlyList<SolutionNode> Project(string projectPath)
    {
        var full = Path.GetFullPath(projectPath);
        return [WithReferences(new SolutionNode(Path.GetFileNameWithoutExtension(full), "project", full, []))];
    }

    // Each project that exists on disk gets its references as children. A missing or unreadable project keeps no
    // references, so one broken project does not hide the rest of the solution.
    private static SolutionNode WithReferences(SolutionNode node)
    {
        if (node.Kind == "project")
        {
            if (node.Path is null || !File.Exists(node.Path))
                return node;

            try
            {
                return node with { Children = ReferencesOf(node.Path) };
            }
            catch (Exception exception) when (exception is System.Xml.XmlException or IOException or UnauthorizedAccessException)
            {
                return node;
            }
        }

        return node.Children.Count == 0 ? node : node with { Children = node.Children.Select(WithReferences).ToList() };
    }

    // The references of a project, grouped by their kind: packages, other projects, and assemblies. Each group is a
    // node of the tree, so the references show as the kind they are.
    public static IReadOnlyList<SolutionNode> ReferencesOf(string projectPath)
    {
        var directory = Path.GetDirectoryName(projectPath)!;
        var document = XDocument.Load(projectPath);
        var packages = new List<SolutionNode>();
        var projects = new List<SolutionNode>();
        var assemblies = new List<SolutionNode>();

        foreach (var element in document.Descendants())
        {
            switch (element.Name.LocalName)
            {
                case "PackageReference":
                    var package = element.Attribute("Include")?.Value;
                    var version = element.Attribute("Version")?.Value ?? element.Element(element.Name.Namespace + "Version")?.Value;
                    if (package is not null)
                        packages.Add(new SolutionNode(version is null ? package : $"{package} {version}", "package", null, []));
                    break;

                case "ProjectReference":
                    var referenced = element.Attribute("Include")?.Value;
                    if (referenced is not null)
                    {
                        var full = Path.GetFullPath(Path.Combine(directory, referenced.Replace('\\', Path.DirectorySeparatorChar)));
                        projects.Add(new SolutionNode(Path.GetFileNameWithoutExtension(full), "projectReference", full, []));
                    }
                    break;

                case "Reference":
                    var assembly = element.Attribute("Include")?.Value;
                    if (assembly is not null)
                        assemblies.Add(new SolutionNode(assembly.Split(',')[0], "assembly", null, []));
                    break;
            }
        }

        var groups = new List<SolutionNode>();
        if (packages.Count > 0)
            groups.Add(new SolutionNode("Packages", "referenceGroup", null, packages));
        if (projects.Count > 0)
            groups.Add(new SolutionNode("Projects", "referenceGroup", null, projects));
        if (assemblies.Count > 0)
            groups.Add(new SolutionNode("Assemblies", "referenceGroup", null, assemblies));
        return groups;
    }

    private static IReadOnlyList<SolutionNode> ReadSln(string solutionPath, string directory)
    {
        var entries = new List<(string Guid, string Name, string Path, bool Folder)>();
        var parents = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var line in File.ReadLines(solutionPath))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("Project(", StringComparison.Ordinal))
            {
                // Project("{type}") = "Name", "Path", "{guid}"
                var type = trimmed[(trimmed.IndexOf('(') + 1)..trimmed.IndexOf(')')].Trim('"');
                var fields = trimmed[(trimmed.IndexOf('=') + 1)..].Split(',', StringSplitOptions.TrimEntries)
                    .Select(field => field.Trim('"')).ToArray();
                entries.Add((fields[2], fields[0], fields[1],
                    type.Equals(SolutionFolderType, StringComparison.OrdinalIgnoreCase)));
            }
            else if (trimmed.StartsWith('{') && trimmed.Contains(" = {", StringComparison.Ordinal))
            {
                // A line of the NestedProjects section: {child} = {folder}.
                var halves = trimmed.Split(" = ", 2);
                parents[halves[0].Trim()] = halves[1].Trim();
            }
        }

        // Each entry is built once, then attached to the folder that nests it. The folders keep their children, so the
        // tree is returned from the entries that have no folder.
        var nodes = new Dictionary<string, SolutionNode>(StringComparer.OrdinalIgnoreCase);
        var children = new Dictionary<string, List<SolutionNode>>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            nodes[entry.Guid] = entry.Folder
                ? new SolutionNode(entry.Name, "solutionFolder", null, [])
                : new SolutionNode(entry.Name, "project",
                    Path.GetFullPath(Path.Combine(directory, entry.Path.Replace('\\', Path.DirectorySeparatorChar))), []);
        }

        var roots = new List<SolutionNode>();
        foreach (var entry in entries)
        {
            if (parents.TryGetValue(entry.Guid, out var parent) && nodes.ContainsKey(parent))
            {
                if (!children.TryGetValue(parent, out var list))
                    children[parent] = list = [];
                list.Add(nodes[entry.Guid]);
            }
            else
            {
                roots.Add(nodes[entry.Guid]);
            }
        }

        return roots.Select(node => Nest(node, nodes, children)).ToList();
    }

    // Replaces the children of a node with the entries the solution nests in it, recursively.
    private static SolutionNode Nest(SolutionNode node, Dictionary<string, SolutionNode> nodes,
        Dictionary<string, List<SolutionNode>> children)
    {
        var guid = nodes.First(pair => ReferenceEquals(pair.Value, node)).Key;
        if (!children.TryGetValue(guid, out var nested))
            return node;

        return node with { Children = nested.Select(child => Nest(child, nodes, children)).ToList() };
    }

    private static IReadOnlyList<SolutionNode> ReadSlnx(string solutionPath, string directory)
    {
        var solution = XDocument.Load(solutionPath).Root;
        return solution is null
            ? []
            : solution.Elements().Select(element => SlnxNode(element, directory)).OfType<SolutionNode>().ToList();
    }

    private static SolutionNode? SlnxNode(XElement element, string directory)
    {
        switch (element.Name.LocalName)
        {
            case "Project":
                var projectPath = element.Attribute("Path")?.Value;
                if (projectPath is null)
                    return null;
                var full = Path.GetFullPath(Path.Combine(directory, projectPath.Replace('/', Path.DirectorySeparatorChar)));
                return new SolutionNode(Path.GetFileNameWithoutExtension(full), "project", full, []);

            case "Folder":
                var name = (element.Attribute("Name")?.Value ?? string.Empty).Trim('/');
                var children = element.Elements().Select(child => SlnxNode(child, directory))
                    .OfType<SolutionNode>().ToList();
                return new SolutionNode(name, "solutionFolder", null, children);

            default:
                return null;
        }
    }
}

using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.CodeAnalysis.AST.Statements.Loops;
using Socordia.CodeAnalysis.Parsing;

namespace Socordia.LSP.Core;

public class Workspace(BufferManager bufferManager)
{
    internal static readonly StringComparer Paths = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
    internal static readonly StringComparison PathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    private readonly object _gate = new();
    private readonly HashSet<string> _folders = new(Paths);
    private readonly HashSet<string> _removedFolders = new(Paths);
    private readonly HashSet<string> _implicitDocuments = new(Paths);
    private readonly HashSet<string> _neighborhoodProjects = new(Paths);
    private HashSet<string> _sourceRoots = new(Paths);
    private readonly HashSet<string> _diskSources = new(Paths);
    private long _projectVersion;
    private bool _indexActive;
    private ProjectModel _projects = new();
    private WorkspaceSemanticModel? _semantics;

    public string ProjectDirectory => PrimaryDocument is { } document ? ScopeFor(document).Directory : string.Empty;

    public string? PrimaryDocument => Units.FirstOrDefault()?.Document.Name;

    public IReadOnlyList<CompilationUnit> Units => bufferManager.GetBuffers().ToList();

    public long Version => bufferManager.Version + Interlocked.Read(ref _projectVersion);

    public WorkspaceSemanticModel Semantics =>
        LazyInitializer.EnsureInitialized(ref _semantics, () => new WorkspaceSemanticModel(this));

    public ProjectModel Projects
    {
        get { lock (_gate) return _projects; }
    }

    public void ReloadProjects()
    {
        lock (_gate)
            RebuildIndex();
    }

    public void InitializeWorkspaceFolders(IEnumerable<string> folders) => UpdateWorkspaceFolders(folders, []);

    public void AddWorkspaceFolder(string folder)
    {
        lock (_gate)
        {
            _indexActive = true;
            UpdateWorkspaceFolders([folder], []);
        }
    }

    public void RemoveWorkspaceFolder(string folder) => UpdateWorkspaceFolders([], [folder]);

    public void UpdateWorkspaceFolders(IEnumerable<string> added, IEnumerable<string> removed)
    {
        lock (_gate)
        {
            foreach (var directory in removed.Select(NormalizePath))
            {
                _folders.Remove(directory);
                _removedFolders.Add(directory);
                _implicitDocuments.RemoveWhere(path => Contains(directory, path));
                _neighborhoodProjects.RemoveWhere(path => Contains(directory, path));
            }

            foreach (var directory in added.Select(NormalizePath))
            {
                _removedFolders.RemoveWhere(removed => Contains(directory, removed));
                _folders.Add(directory);
            }

            if (_indexActive)
                RebuildIndex();
        }
    }

    public void OpenFolder() => OpenFolder(PrimaryDocument);

    public void OpenFolder(string? documentPath)
    {
        if (string.IsNullOrWhiteSpace(documentPath))
            return;

        if (Directory.Exists(documentPath))
        {
            AddWorkspaceFolder(documentPath);
            return;
        }

        var fullPath = NormalizePath(documentPath);
        lock (_gate)
        {
            if (!_indexActive)
            {
                _indexActive = true;
                if (!_folders.Any(root => Contains(root, fullPath)))
                    _implicitDocuments.Add(fullPath);
                RebuildIndex();
                return;
            }

            if (_sourceRoots.Any(root => Contains(root, fullPath)) ||
                _removedFolders.Any(root => Contains(root, fullPath)))
                return;

            if (_implicitDocuments.Add(fullPath))
                RebuildIndex();
        }
    }

    public void OpenProjectNeighborhood(string? documentPath)
    {
        if (string.IsNullOrWhiteSpace(documentPath))
            return;

        OpenFolder(documentPath);
        var path = NormalizePath(documentPath);
        lock (_gate)
        {
            // A workspace already includes its other projects; standalone projects also discover sibling consumers.
            if (_removedFolders.Any(root => Contains(root, path)) || _projects.ProjectOf(path) is not { } project)
                return;

            if (_folders.Any(root => Contains(root, path)))
                return;

            if (_neighborhoodProjects.Add(project))
                RebuildIndex();
        }
    }

    public void ReloadSourceFromDisk(DocumentUri uri) => RefreshWatchedFiles([uri]);

    public bool RefreshWatchedFiles(IEnumerable<DocumentUri> uris)
    {
        lock (_gate)
        {
            if (!_indexActive)
                return false;

            var paths = uris.Where(uri => uri.Scheme == "file").Select(uri => uri.GetFileSystemPath())
                .Where(path => !string.IsNullOrWhiteSpace(path)).Select(NormalizePath).Distinct(Paths).ToArray();
            var projectChanged = paths.Any(path => _projects.ReferencesAssets(path) ||
                ProjectModel.IsProjectFile(path) && !ProjectModel.IsBuildOutput(path) &&
                (_sourceRoots.Any(root => Contains(root, path)) || _projects.ReferencesProject(path)));

            if (projectChanged)
                RebuildIndex();

            var sourceChanged = false;
            foreach (var path in paths)
            {
                if (!path.EndsWith(".scs", StringComparison.OrdinalIgnoreCase) || ProjectModel.IsBuildOutput(path) ||
                    !_sourceRoots.Any(root => Contains(root, path)))
                    continue;

                RefreshSource(path);
                sourceChanged = true;
            }

            return projectChanged || sourceChanged;
        }
    }

    private void RebuildIndex()
    {
        var initialProjects = new HashSet<string>(Paths);
        var looseRoots = new HashSet<string>(Paths);
        foreach (var document in _implicitDocuments)
        {
            if (ProjectModel.FindSocordiaProjectFile(document) is { } project)
            {
                initialProjects.Add(project);
            }
            else if (Path.GetDirectoryName(document) is { } directory && !Paths.Equals(directory, Path.GetPathRoot(directory)))
            {
                looseRoots.Add(directory);
            }
        }

        var neighborhood = _neighborhoodProjects
            .Where(File.Exists).SelectMany(ProjectModel.RelatedProjectDirectories)
            .Where(root => !_removedFolders.Any(removed => Contains(removed, root)));
        var roots = _folders.Concat(looseRoots).Concat(neighborhood).Distinct(Paths).ToArray();
        _projects = ProjectModel.Load(roots, initialProjects);
        _sourceRoots = new HashSet<string>(_folders.Concat(looseRoots)
            .Concat(_projects.SocordiaSourceDirectories), Paths);

        var scanRoots = _sourceRoots.Where(root => !_sourceRoots.Any(other => !Paths.Equals(root, other) && Contains(other, root)));
        var sources = scanRoots.SelectMany(DirectorySources).Select(file => file.FullName).ToHashSet(Paths);
        foreach (var path in _diskSources.Except(sources, Paths).ToList())
            RemoveDiskSource(path);

        foreach (var path in sources.Except(_diskSources, Paths))
            RefreshSource(path);

        Interlocked.Increment(ref _projectVersion);
    }

    private static IEnumerable<FileInfo> DirectorySources(string directory) =>
        Directory.Exists(directory) ? ScsFiles(new DirectoryInfo(directory)) : [];

    private void RefreshSource(string path)
    {
        try
        {
            var unit = SafeParser.ParseFile(path);
            bufferManager.SetDiskBuffer(DocumentUri.FromFileSystemPath(path), unit);
            _diskSources.Add(path);
        }
        catch (Exception)
        {
            // Removed, unreadable or unparseable files must not leave old declarations in the index.
            RemoveDiskSource(path);
        }
    }

    private void RemoveDiskSource(string path)
    {
        _diskSources.Remove(path);
        bufferManager.SetDiskBuffer(DocumentUri.FromFileSystemPath(path), null);
    }

    internal DocumentScope ScopeFor(string documentPath)
    {
        var path = NormalizePath(documentPath);
        lock (_gate)
        {
            var project = _projects.ProjectOf(path);
            if (project is not null)
                return new DocumentScope(Path.GetDirectoryName(project)!, project, _projects);

            // Files opened without LSP initialization (and callers requesting a project's metadata directly) still
            // get a real project context. Do not discover removed workspace folders this way.
            if (!_sourceRoots.Any(root => Contains(root, path)) && !_removedFolders.Any(root => Contains(root, path)) &&
                ProjectModel.FindSocordiaProjectFile(path) is { } externalProject)
                return new DocumentScope(Path.GetDirectoryName(externalProject)!, externalProject,
                    ProjectModel.Load([], [externalProject]));

            var directory = _sourceRoots.Where(root => Contains(root, path)).MinBy(root => root.Length)
                            ?? Path.GetDirectoryName(path) ?? string.Empty;
            return new DocumentScope(directory, null, _projects);
        }
    }

    private static string NormalizePath(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    private static bool Contains(string folder, string path) => Paths.Equals(folder, path) ||
        path.StartsWith(Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar,
            PathComparison);

    internal readonly record struct DocumentScope(string Directory, string? Project, ProjectModel Projects)
    {
        public string Key => Project ?? Directory;
    }

    public IReadOnlyList<CompilationUnit> UnitsFor(string documentPath) => UnitsFor(ScopeFor(documentPath));

    internal IReadOnlyList<CompilationUnit> UnitsFor(DocumentScope scope, bool includeConsumers = false)
    {
        if (scope.Project is not { } project)
            return Units.Where(unit => Contains(scope.Directory, NormalizePath(unit.Document.Name)) &&
                                       scope.Projects.ProjectOf(unit.Document.Name) is null).ToList();

        var projects = scope.Projects.ReachableProjects(project).ToHashSet(Paths);
        if (includeConsumers)
        {
            foreach (var candidate in scope.Projects.Projects.Keys)
            {
                if (scope.Projects.ReachableProjects(candidate).Contains(project, Paths))
                    projects.Add(candidate);
            }
        }

        return Units.Where(unit => scope.Projects.ProjectOf(unit.Document.Name) is { } owner && projects.Contains(owner))
            .ToList();
    }

    public IReadOnlyList<CompilationUnit> ReferenceUnitsFor(string documentPath) =>
        UnitsFor(ScopeFor(documentPath), includeConsumers: true);

    public IEnumerable<string> AssembliesFor(string documentPath) => AssembliesFor(ScopeFor(documentPath));

    internal static IReadOnlyList<string> AssembliesFor(DocumentScope scope)
    {
        List<string> assemblies = scope.Project is { } project
            ? scope.Projects.ReachableAssemblies(project).Distinct(Paths).ToList()
            : [];
        var baseLibrary = SocordiaC.LooseProgram.BaseLibraryPath();
        if (!assemblies.Any(path => StringComparer.OrdinalIgnoreCase.Equals(Path.GetFileName(path), "Socordia.Base.dll")) && File.Exists(baseLibrary))
            assemblies.Insert(0, baseLibrary);

        return assemblies;
    }

    public IEnumerable<string> MetadataAssembliesFor(string documentPath) =>
        AssembliesFor(documentPath).Concat(FrameworkReferences.Assembly);

    public IEnumerable<string> AnalyzersFor(string documentPath)
    {
        var scope = ScopeFor(documentPath);
        return scope.Project is { } project ? scope.Projects.ReachableAnalyzers(project).Distinct(Paths) : [];
    }

    public string? LanguageVersionFor(string documentPath)
    {
        var scope = ScopeFor(documentPath);
        return scope.Project is { } project ? scope.Projects.Projects.GetValueOrDefault(project)?.LanguageVersion : null;
    }

    // The `.scs` files below a folder, without the ones a build wrote: `bin` and `obj` hold copies of the sources, so
    // reading them would make every declaration look declared twice.
    private static IEnumerable<FileInfo> ScsFiles(DirectoryInfo directory)
    {
        var pending = new Stack<DirectoryInfo>();
        pending.Push(directory);

        while (pending.Count > 0)
        {
            var current = pending.Pop();

            IEnumerable<FileInfo> files;
            IEnumerable<DirectoryInfo> folders;

            try
            {
                files = current.GetFiles("*.scs");
                folders = current.GetDirectories();
            }
            catch (Exception)
            {
                // An unreadable folder simply holds no document.
                continue;
            }

            foreach (var file in files)
                yield return file;

            // A link back into the folder would make the walk run until the path becomes too long.
            foreach (var folder in folders)
            {
                if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint) || ProjectModel.IsBuildOutput(folder.FullName))
                    continue;

                pending.Push(folder);
            }
        }
    }

    // Returns the identifier under the cursor: the word the cursor is on or directly after. Null when the cursor is
    // on punctuation, whitespace, a comment or a literal.
    public string? GetIdentifierAt(DocumentUri uri, Position position)
    {
        var buffer = bufferManager.GetBuffer(uri);
        if (buffer is null) return null;

        return GetIdentifierSpanAt(uri, position) is { } span
            ? buffer.Document.Text[span.Start..span.End]
            : null;
    }

    // The span of the identifier under the cursor, which is the range the editor highlights and renames.
    public (int Start, int End)? GetIdentifierSpanAt(DocumentUri uri, Position position)
    {
        var buffer = bufferManager.GetBuffer(uri);
        if (buffer is null) return null;

        var text = buffer.Document.Text;
        var offset = OffsetAt(text, position);

        if (TextSearch.IsInTriviaOrLiteral(text, offset))
            return null;

        return TextSearch.WordAt(text, offset);
    }

    // The name a declaration introduces, including the declarations that keep their name in a property.
    public static string? NameOf(Declaration declaration) => DeclarationNames.Of(declaration);

    // Every top-level declaration with the given name, across all open files.
    public IEnumerable<(CompilationUnit Unit, Declaration Declaration)> DeclarationsNamed(string name, string? documentPath = null)
    {
        foreach (var unit in documentPath is null ? Units : UnitsFor(documentPath))
        {
            foreach (var declaration in unit.Declarations.Children.OfType<Declaration>())
            {
                if (NameOf(declaration) == name)
                    yield return (unit, declaration);
            }
        }
    }

    // Returns the spans of the names of every top-level declaration with the given name, across all open files.
    public IEnumerable<(string Document, (int Start, int End) Span)> FindReferencesTo(string name, string? documentPath = null)
    {
        foreach (var (unit, declaration) in DeclarationsNamed(name, documentPath))
        {
            if (SpanOfName(unit, declaration, name) is { } span)
                yield return (unit.Document.Name, span);
        }
    }

    // Every whole-word use of the name in the open buffers, outside comments and literals. The places that declare
    // the name are no uses of it, so they are filtered out here - `declarations` names them; without it the
    // top-level declarations of that name are used.
    // The search is lexical, so a local declaration that hides the name still counts as a use.
    public IEnumerable<(string Document, (int Start, int End) Span)> FindUsages(string name,
        IEnumerable<(string Document, (int Start, int End) Span)>? declarations = null, string? documentPath = null)
    {
        if (name.Length == 0)
            yield break;

        var declared = (declarations ?? FindReferencesTo(name, documentPath))
            .GroupBy(reference => reference.Document, Paths)
            .ToDictionary(group => group.Key, group => group.Select(reference => reference.Span).ToArray(), Paths);

        foreach (var unit in documentPath is null ? Units : UnitsFor(documentPath))
        {
            var text = unit.Document.Text;
            var skip = declared.GetValueOrDefault(unit.Document.Name, []);

            foreach (var found in TextSearch.FindWords(text, name))
            {
                if (!skip.Contains(found))
                    yield return (unit.Document.Name, found);
            }
        }
    }

    // The document a node belongs to, or null when it is not part of an open buffer. A generated node was moved
    // into the tree of the type, so the node it was generated from is asked instead.
    public CompilationUnit? UnitOf(AstNode node)
    {
        var root = node.Root;

        foreach (var unit in bufferManager.GetBuffers())
        {
            if (ReferenceEquals(unit.Declarations, root))
                return unit;
        }

        return null;
    }

    // The span that spells the name of a resolved node. Declarations that keep their name in a property have no
    // identifier node of their own, so the name is looked up inside the declaration's span.
    public (int Start, int End)? SpanOfName(CompilationUnit unit, AstNode node, string name) =>
        SpanOfName(unit.Document.Text, node, name);

    // The same lookup in the text of a virtual document, whose tree a referenced library's mixin was expanded from.
    public (int Start, int End)? SpanOfName(string text, AstNode node, string name)
    {
        if (node is Identifier identifier)
        {
            if (identifier.Span is { } identifierSpan)
                return identifierSpan;

            return identifier.Parent switch
            {
                ForStatement loop when ReferenceEquals(loop.VarExpr, identifier) => FindSpan(text, loop, name),
                CatchStatement catchStatement when ReferenceEquals(catchStatement.ExceptionValueName, identifier) =>
                    FindSpan(text, catchStatement, name, catchStatement.ExceptionType.Span?.End),
                _ => null
            };
        }

        switch (node)
        {
            case FunctionDefinition function:
                return function.Signature.Name.Span ?? FindSpan(text, function, name);
            case MacroDeclaration macro:
                return macro.Signature.Name.Span ?? FindSpan(text, macro, name);
            case DelegateDeclaration @delegate when @delegate.Children.FirstOrDefault() is Signature signature:
                return signature.Name.Span ?? FindSpan(text, @delegate, name);
            case ParameterDeclaration parameter:
                return SpanOfParameter(text, parameter);
        }

        if (FindSpan(text, node, name) is { } found)
            return found;

        // A node the parser recorded no span for is looked up in the span of the nearest enclosing declaration. The
        // declaration comes before any use, so its name is found first.
        for (var ancestor = node.Parent; ancestor is not null; ancestor = ancestor.HasParent ? ancestor.Parent : null)
        {
            if (FindSpan(text, ancestor, name) is { } enclosing)
                return enclosing;
        }

        return node.Span;
    }

    private static (int Start, int End)? FindSpan(string text, AstNode node, string name, int? from = null)
    {
        if (node.Span is not { } span)
            return null;

        return TextSearch.FindWord(text, name, from ?? span.Start, span.End);
    }

    // The parser records the parameter's own text, so its name is searched only there. Input that predates that or
    // comes from a generated node falls back to matching the parameters in order.
    private static (int Start, int End)? SpanOfParameter(string text, ParameterDeclaration parameter)
    {
        if (parameter.Span is not null && FindSpan(text, parameter, parameter.Name) is { } inOwn)
            return inOwn;

        if (parameter.Parent is not Signature signature)
            return FindSpan(text, parameter, parameter.Name);

        var limit = signature.Parent is FunctionDefinition { Span: { } body } ? body.End : text.Length;
        var position = signature.Name.Span?.End ?? 0;

        foreach (var current in signature.Parameters)
        {
            var found = TextSearch.FindWord(text, current.Name, position, limit);
            if (found is null)
                continue;

            if (ReferenceEquals(current, parameter))
                return found;

            position = found.Value.End;
        }

        return FindSpan(text, parameter, parameter.Name);
    }

    public IEnumerable<MacroDeclaration> LibraryMacrosFor(string documentPath) =>
        LibraryMacroGroupsFor(documentPath).SelectMany(group => group.Macros);

    // The macros of each referenced library with the namespace the library's source declares, so completion can offer a
    // library's macros only when that namespace is imported.
    public IEnumerable<(string? Namespace, IEnumerable<MacroDeclaration> Macros)> LibraryMacroGroupsFor(string documentPath) =>
        AssembliesFor(documentPath)
            .Select(MacroSourceOf).OfType<string>().Select(LibrarySources.Parse).OfType<CompilationUnit>()
            .Select(unit => (Namespace: ModuleNames.Of(unit), Macros: unit.Declarations.Children.OfType<MacroDeclaration>()));

    // Macro source carried by referenced libraries, and the definitions of their mixins, so macros and mixins declared
    // in a library resolve in this document too.
    public IEnumerable<string> MacroSourcesFor(string documentPath)
    {
        var assemblies = AssembliesFor(documentPath).ToList();

        foreach (var assembly in assemblies)
        {
            if (MacroSourceOf(assembly) is { Length: > 0 } source)
                yield return source;
        }

        foreach (var mixin in MixinCatalog.FromAssemblies(assemblies))
        {
            if (mixin.Template?.ToSource() is { Length: > 0 } definition)
                yield return definition;
        }
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime Stamp, string? Source)> _macroSources =
        new(Paths);

    private string? MacroSourceOf(string assembly)
    {
        DateTime stamp;
        try
        {
            stamp = File.GetLastWriteTimeUtc(assembly);
        }
        catch (Exception)
        {
            return null;
        }

        if (_macroSources.TryGetValue(assembly, out var cached) && cached.Stamp == stamp)
            return cached.Source;

        string? source = null;
        try
        {
            source = MacroLibraryReader.Read(assembly);
        }
        catch (Exception)
        {
            // A library that is not a .NET assembly, or that cannot be read, simply carries no macros.
        }

        _macroSources[assembly] = (stamp, source);
        return source;
    }

    // Converts a span of character offsets in a document to an LSP range of line and character positions.
    public OmniSharp.Extensions.LanguageServer.Protocol.Models.Range RangeOf(CompilationUnit unit, (int Start, int End) span) =>
        RangeOfText(unit.Document.Text, span);

    // Converts a span in a text that is not held by an open document, such as a rendered library mixin.
    public OmniSharp.Extensions.LanguageServer.Protocol.Models.Range RangeOfText(string text, (int Start, int End) span)
    {
        var start = PositionOf(text, span.Start);
        var end = PositionOf(text, span.End);

        return new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range(start.Line, start.Character, end.Line, end.Character);
    }

    // Converts a span of a document that is only known by name. Prefer the overload taking the unit, because more
    // than one buffer can carry the same name and the span then belongs to the text of only one of them.
    public OmniSharp.Extensions.LanguageServer.Protocol.Models.Range RangeOf(string document, (int Start, int End) span)
    {
        var unit = bufferManager.GetBuffers().FirstOrDefault(u => Paths.Equals(u.Document.Name, document));
        if (unit is null)
            return new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range(0, 0, 0, 0);

        return RangeOf(unit, span);
    }

    // A span may end past the text of an out-of-date buffer, so the offset is clamped into it.
    private static Position PositionOf(string text, int offset)
    {
        var limit = Math.Clamp(offset, 0, text.Length);
        var line = 0;
        var lineStart = 0;

        for (var i = 0; i < limit; i++)
        {
            if (text[i] == '\n')
            {
                line++;
                lineStart = i + 1;
            }
        }

        return new Position(line, limit - lineStart);
    }

    // Converts an LSP line and character position to a character offset in the document.
    public int OffsetAt(DocumentUri uri, Position position)
    {
        var unit = bufferManager.GetBuffer(uri);
        return unit is null ? 0 : OffsetAt(unit.Document.Text, position);
    }

    // The same conversion for a document whose text is known without a parsed tree. A request can arrive before the
    // change notification for the text it describes, so the result always stays inside the text.
    public static int OffsetAt(string text, Position position)
    {
        var lines = text.Split('\n');
        var offset = 0;

        for (var line = 0; line < position.Line && line < lines.Length; line++)
        {
            offset += lines[line].Length + 1;
        }

        return Math.Clamp(offset + position.Character, 0, text.Length);
    }
}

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
    // The project folder of the first open document, or its own folder when it belongs to no project. The project
    // directory holds the documents of the project, which is what macros and cross-file references are read from.
    public string ProjectDirectory
    {
        get
        {
            var document = bufferManager.GetBuffers().FirstOrDefault()?.Document.Name;
            if (document is null)
                return string.Empty;

            return ProjectModel.FindProjectDirectory(document)
                   ?? new FileInfo(document).Directory?.FullName
                   ?? string.Empty;
        }
    }

    // The path of the first open document, used to find the project that completion belongs to.
    public string? PrimaryDocument => bufferManager.GetBuffers().FirstOrDefault()?.Document.Name;

    // The parsed documents of the workspace. Materialized so a caller can enumerate them while buffers change.
    public IReadOnlyList<CompilationUnit> Units => bufferManager.GetBuffers().ToList();

    // Bumped whenever a buffer is added, changed or removed; keys cached snapshots of the workspace.
    public long Version => bufferManager.Version;

    private WorkspaceSemanticModel? _semantics;

    // One semantic model per workspace, shared by every query: its compilation is reused until a buffer changes, so a
    // completion or hover request does not compile the snapshot again.
    public WorkspaceSemanticModel Semantics =>
        LazyInitializer.EnsureInitialized(ref _semantics, () => new WorkspaceSemanticModel(this));

    private ProjectModel? _projects;

    // Projects are read once per folder, and read again only after a project file is changed by the editor.
    public ProjectModel Projects => _projects ??= ProjectModel.Load(ProjectDirectory);

    // Drops the cached projects, so the next request reads the project files again.
    public void ReloadProjects() => _projects = null;

    // The DLLs reachable from the project of the given document, including transitively referenced projects. The base
    // library is referenced by every loose program and its modules are imported by default, so every workspace sees
    // its units, macros, mixins and extension methods.
    public IEnumerable<string> AssembliesFor(string documentPath)
    {
        var project = ProjectModel.FindProjectFile(documentPath) is null ? null : Projects.ProjectOf(documentPath);
        List<string> assemblies = project is null ? [] : [.. Projects.ReachableAssemblies(project)];
        var baseLibrary = SocordiaC.LooseProgram.BaseLibraryPath();

        if (!assemblies.Any(path => string.Equals(Path.GetFileName(path), "Socordia.Base.dll",
                StringComparison.OrdinalIgnoreCase)) && File.Exists(baseLibrary))
            assemblies.Insert(0, baseLibrary);

        return assemblies;
    }

    // The assemblies goto definition searches for a type that has no source: the project's own and the framework's
    // reference assemblies. Completion and analyzers keep to AssembliesFor.
    public IEnumerable<string> MetadataAssembliesFor(string documentPath) =>
        AssembliesFor(documentPath).Concat(FrameworkReferences.Assembly);

    // The analyzer DLLs the project of the given document lists, including those of the projects it references. Only
    // these run as analyzers; a library that is merely referenced does not.
    public IEnumerable<string> AnalyzersFor(string documentPath)
    {
        var project = Projects.ProjectOf(documentPath);
        return project is null ? [] : Projects.ReachableAnalyzers(project);
    }

    // The SocordiaLangVersion the project of the given document sets, or null when it sets none or lies outside a project.
    public string? LanguageVersionFor(string documentPath)
    {
        var project = Projects.ProjectOf(documentPath);
        return project is null ? null : Projects.Projects.GetValueOrDefault(project)?.LanguageVersion;
    }

    // Loads every .scs file of the project that holds the open document, so references and macros across files can
    // be found. A document outside a project falls back to its own folder.
    public void OpenFolder() => OpenFolder(bufferManager.GetBuffers().FirstOrDefault()?.Document.Name);

    public void OpenFolder(string? documentPath)
    {
        if (documentPath is null) return;

        var projectFile = ProjectModel.FindProjectFile(documentPath);
        IEnumerable<string> directories = projectFile is not null
            ? ProjectModel.ProjectDirectories(projectFile)
            : [new FileInfo(documentPath).Directory?.FullName ?? string.Empty];

        LoadDirectories(directories);
    }

    // Loads the current project, its referenced projects and the sibling projects of its solution/root, so a rename
    // reaches references across assembly boundaries too.
    public void OpenProjectNeighborhood(string? documentPath)
    {
        if (documentPath is null) return;

        var projectFile = ProjectModel.FindProjectFile(documentPath);
        if (projectFile is null)
        {
            OpenFolder(documentPath);
            return;
        }

        LoadDirectories(ProjectModel.RelatedProjectDirectories(projectFile)
            .Concat(ProjectModel.ProjectDirectories(projectFile)));
    }

    private void LoadDirectories(IEnumerable<string> directories)
    {
        // A document the editor already holds keeps its parsed buffer: reading it again from disk would add a
        // second buffer with the same name but the older text, and spans would then be mapped against that text.
        var known = bufferManager.GetBuffers().Select(unit => unit.Document.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var directory in directories.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var dir = new DirectoryInfo(directory);
            if (!dir.Exists)
                continue;

            foreach (var file in ScsFiles(dir))
            {
                if (!known.Add(file.FullName))
                    continue;

                try
                {
                    bufferManager.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(file.FullName), CompilationUnit.FromFile(file.FullName));
                }
                catch (Exception)
                {
                    // A file the parser cannot handle yet must not stop the folder from opening.
                    known.Remove(file.FullName);
                }
            }
        }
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
    public IEnumerable<(CompilationUnit Unit, Declaration Declaration)> DeclarationsNamed(string name)
    {
        foreach (var unit in bufferManager.GetBuffers())
        {
            foreach (var declaration in unit.Declarations.Children.OfType<Declaration>())
            {
                if (NameOf(declaration) == name)
                    yield return (unit, declaration);
            }
        }
    }

    // Returns the spans of the names of every top-level declaration with the given name, across all open files.
    public IEnumerable<(string Document, (int Start, int End) Span)> FindReferencesTo(string name)
    {
        foreach (var (unit, declaration) in DeclarationsNamed(name))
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
        IEnumerable<(string Document, (int Start, int End) Span)>? declarations = null)
    {
        if (name.Length == 0)
            yield break;

        var declared = (declarations ?? FindReferencesTo(name))
            .GroupBy(reference => reference.Document)
            .ToDictionary(group => group.Key, group => group.Select(reference => reference.Span).ToArray());

        foreach (var unit in bufferManager.GetBuffers())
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
        new(StringComparer.OrdinalIgnoreCase);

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
        var unit = bufferManager.GetBuffers().FirstOrDefault(u => u.Document.Name == document);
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

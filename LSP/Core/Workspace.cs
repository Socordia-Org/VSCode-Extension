using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.Parsing;

namespace Socordia.LSP.Core;

public class Workspace(BufferManager bufferManager)
{
    // The folder of the first open document. Its project files define the references used for macros.
    public string ProjectDirectory => new FileInfo(bufferManager.GetBuffers().FirstOrDefault()?.Document.Name ?? string.Empty)
        .Directory?.FullName ?? string.Empty;

    // The path of the first open document, used to find the project that completion belongs to.
    public string? PrimaryDocument => bufferManager.GetBuffers().FirstOrDefault()?.Document.Name;

    private ProjectModel? _projects;

    // Projects are read once per folder. Reading them again would only be needed after a project file changes.
    public ProjectModel Projects => _projects ??= ProjectModel.Load(ProjectDirectory);

    // The DLLs reachable from the project of the given document, including transitively referenced projects.
    public IEnumerable<string> AssembliesFor(string documentPath)
    {
        var project = Projects.ProjectOf(documentPath);
        return project is null ? [] : Projects.ReachableAssemblies(project);
    }

    // Loads every .scs file in the folder of the open document, so references across files can be found.
    public void OpenFolder()
    {
        var openDocument = bufferManager.GetBuffers().FirstOrDefault()?.Document.Name;
        if (openDocument is null) return;

        var dir = new FileInfo(openDocument).Directory;
        if (dir is null) return;

        foreach (var file in dir.GetFiles("*.scs", SearchOption.AllDirectories))
        {
            var documentPath = DocumentUri.FromFileSystemPath(file.FullName);
            bufferManager.AddOrUpdateBuffer(documentPath, CompilationUnit.FromFile(file.FullName));
        }
    }

    // Returns the name of the identifier under the cursor, or null when the cursor is not on a declaration.
    public string? GetIdentifierAt(DocumentUri uri, Position position)
    {
        var buffer = bufferManager.GetBuffer(uri);
        if (buffer is null) return null;

        var offset = OffsetOf(buffer, position);

        return buffer.Declarations.Children.OfType<Declaration>()
            .Where(d => d.Span is { } span && offset >= span.Start && offset <= span.End)
            .Select(NameOf)
            .FirstOrDefault(name => name is not null);
    }

    // The name a declaration introduces. Functions keep their name on the signature.
    public static string? NameOf(Declaration declaration)
    {
        return declaration switch
        {
            FunctionDefinition function => function.Signature.Name.Name,
            MacroDeclaration macro => macro.Signature.Name.Name,
            _ => declaration.Children.OfType<Identifier>().FirstOrDefault()?.Name
        };
    }

    // Returns the spans of every declaration with the given name, across all open files.
    public IEnumerable<(string Document, (int Start, int End) Span)> FindReferencesTo(string name)
    {
        foreach (var unit in bufferManager.GetBuffers())
        {
            foreach (var declaration in unit.Declarations.Children.OfType<Declaration>())
            {
                if (declaration.Span is { } span && NameOf(declaration) == name)
                {
                    yield return (unit.Document.Name, span);
                }
            }
        }
    }

    // Converts a span of character offsets in a document to an LSP range of line and character positions.
    public OmniSharp.Extensions.LanguageServer.Protocol.Models.Range RangeOf(string document, (int Start, int End) span)
    {
        var unit = bufferManager.GetBuffers().FirstOrDefault(u => u.Document.Name == document);
        if (unit is null)
            return new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range(0, 0, 0, 0);

        var start = PositionOf(unit, span.Start);
        var end = PositionOf(unit, span.End);

        return new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range(start.Line, start.Character, end.Line, end.Character);
    }

    private static Position PositionOf(CompilationUnit unit, int offset)
    {
        var text = unit.Document.Text;
        var line = 0;
        var lineStart = 0;

        for (var i = 0; i < offset && i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                line++;
                lineStart = i + 1;
            }
        }

        return new Position(line, offset - lineStart);
    }

    // Converts an LSP line and character position to a character offset in the document.
    public int OffsetAt(DocumentUri uri, Position position)
    {
        var unit = bufferManager.GetBuffer(uri);
        return unit is null ? 0 : OffsetOf(unit, position);
    }

    private static int OffsetOf(CompilationUnit unit, Position position)
    {
        var lines = unit.Document.Text.Split('\n');
        var offset = 0;

        for (var line = 0; line < position.Line && line < lines.Length; line++)
        {
            offset += lines[line].Length + 1;
        }

        return offset + position.Character;
    }
}

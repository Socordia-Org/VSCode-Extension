using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Xunit;

namespace Socordia.LSP.Tests;

// Renaming a top-level name changes its declaration and its uses in the other open documents.
public class RenameHandlerTests
{
    private const string DeclaringPath = @"C:\project\shapes.scs";
    private const string UsingPath = @"C:\project\use.scs";

    [Fact]
    public async Task Rename_ChangesTheDeclarationAndTheUseInAnotherDocument()
    {
        var buffers = new BufferManager();
        var parser = new DocumentParser(buffers, _ => []);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(DeclaringPath), parser.Parse(DeclaringPath, "class point { }\n"));
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(UsingPath), parser.Parse(UsingPath, "func make() -> point { return 1; }\n"));
        var workspace = new Workspace(buffers);

        var edit = await new RenameHandler(buffers, workspace).Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier(DocumentUri.FromFileSystemPath(DeclaringPath)),
            Position = new Position(0, 6),
            NewName = "Point"
        }, CancellationToken.None);

        Assert.NotNull(edit?.Changes);
        Assert.True(edit!.Changes!.ContainsKey(DocumentUri.FromFileSystemPath(DeclaringPath)), "declaration not renamed");
        Assert.True(edit.Changes.ContainsKey(DocumentUri.FromFileSystemPath(UsingPath)), "use not renamed");
        Assert.All(edit.Changes.Values, edits => Assert.Single(edits));
    }

    // A declaration document is read-only, so renaming in it changes nothing, even though its buffer exists.
    [Fact]
    public async Task Rename_LeavesAVirtualDocumentUnchanged()
    {
        var buffers = new BufferManager();
        var parser = new DocumentParser(buffers, _ => []);
        var virtualUri = DocumentUri.Parse("socordia-metadata:/System.Collections.IList.scs?doc%3Dc%3A%5Cuse.scs");
        buffers.MarkVirtual(virtualUri);
        buffers.AddOrUpdateBuffer(virtualUri, parser.Parse("virtual.scs", "module M;\ninterface IList { }\n"));
        var workspace = new Workspace(buffers);

        var edit = await new RenameHandler(buffers, workspace).Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier(virtualUri),
            Position = new Position(1, 10),
            NewName = "Other"
        }, CancellationToken.None);

        Assert.Null(edit);
    }

    // A local `let` keeps its name on the statement, not as an identifier node, so its declaration is renamed too.
    [Fact]
    public async Task Rename_ChangesTheDeclarationOfATypedLocal()
    {
        const string source = "func main() -> none {\n    let count: i32 = 1;\n    let y = count + 1;\n}\n";
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(DeclaringPath, source);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(DeclaringPath), unit);
        var workspace = new Workspace(buffers);

        var edit = await new RenameHandler(buffers, workspace).Handle(new RenameParams
        {
            TextDocument = new TextDocumentIdentifier(DocumentUri.FromFileSystemPath(DeclaringPath)),
            Position = new Position(1, 8),
            NewName = "total"
        }, CancellationToken.None);

        var edits = edit!.Changes!.Values.SelectMany(e => e).ToList();
        Assert.Equal(2, edits.Count);
        Assert.Contains(edits, e => e.Range.Start.Line == 1 && e.Range.Start.Character == 8);
        Assert.Contains(edits, e => e.Range.Start.Line == 2 && e.Range.Start.Character == 12);
    }

    // A use in a file the editor has not opened is renamed too: the project is loaded before the search.
    [Fact]
    public async Task Rename_ReachesAUseInAFileThatIsNotOpen()
    {
        var folder = Path.Combine(Path.GetTempPath(), "rename_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var declaringPath = Path.Combine(folder, "shapes.scs");
            var usingPath = Path.Combine(folder, "use.scs");
            File.WriteAllText(usingPath, "func make() -> point { return 1; }\n");

            var buffers = new BufferManager();
            var parser = new DocumentParser(buffers, _ => []);
            buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(declaringPath), parser.Parse(declaringPath, "class point { }\n"));
            var workspace = new Workspace(buffers);

            var edit = await new RenameHandler(buffers, workspace).Handle(new RenameParams
            {
                TextDocument = new TextDocumentIdentifier(DocumentUri.FromFileSystemPath(declaringPath)),
                Position = new Position(0, 6),
                NewName = "Point"
            }, CancellationToken.None);

            Assert.NotNull(edit?.Changes);
            Assert.True(edit!.Changes!.ContainsKey(DocumentUri.FromFileSystemPath(usingPath)), "unopened use not renamed");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // A declaration in a library project is also renamed in a consuming project that is not open in the editor.
    [Fact]
    public async Task Rename_ReachesAUseInAReferencingProject()
    {
        var folder = Path.Combine(Path.GetTempPath(), "rename_ref_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(folder, "lib"));
        Directory.CreateDirectory(Path.Combine(folder, "app"));
        try
        {
            var declaringPath = Path.Combine(folder, "lib", "shapes.scs");
            var usingPath = Path.Combine(folder, "app", "use.scs");
            File.WriteAllText(Path.Combine(folder, "lib", "lib.scsproj"), "<Project Sdk=\"Socordia.Sdk/0.2.1\" />");
            File.WriteAllText(Path.Combine(folder, "app", "app.scsproj"),
                "<Project Sdk=\"Socordia.Sdk/0.2.1\"><ItemGroup><ProjectReference Include=\"..\\lib\\lib.scsproj\" /></ItemGroup></Project>");
            File.WriteAllText(usingPath, "func make() -> point { return 1; }\n");

            var buffers = new BufferManager();
            var parser = new DocumentParser(buffers, _ => []);
            buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(declaringPath), parser.Parse(declaringPath, "class point { }\n"));
            var workspace = new Workspace(buffers);

            var edit = await new RenameHandler(buffers, workspace).Handle(new RenameParams
            {
                TextDocument = new TextDocumentIdentifier(DocumentUri.FromFileSystemPath(declaringPath)),
                Position = new Position(0, 6),
                NewName = "Point"
            }, CancellationToken.None);

            Assert.NotNull(edit?.Changes);
            Assert.True(edit!.Changes!.ContainsKey(DocumentUri.FromFileSystemPath(usingPath)),
                "use in the referencing project was not renamed");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
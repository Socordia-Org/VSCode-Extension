using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Socordia.Semantics.Modules;
using Xunit;

namespace Socordia.LSP.Tests;

// Semantic module resolution and explicit no-op file rename behavior grounded in Socordia's compiler rules:
// only explicit `module` declarations define a module name (filenames never invent implicit modules).
public class FileRenameHandlerTests
{
    private static Workspace CreateWorkspace(params (string Path, string Text)[] documents)
    {
        var buffers = new BufferManager();
        var parser = new DocumentParser(buffers, _ => []);
        foreach (var (path, text) in documents)
        {
            var normalized = text.Replace("\r\n", "\n");
            var uri = DocumentUri.FromFileSystemPath(path);
            buffers.SetText(uri, normalized);
            buffers.AddOrUpdateBuffer(uri, parser.Parse(path, normalized));
        }

        return new Workspace(buffers);
    }

    [Fact]
    public async Task ExplicitModuleFileRename_IsANoOp()
    {
        const string oldPath = @"C:\project\math.scs";
        const string newPath = @"C:\project\calculus.scs";

        var handler = new FileRenameHandler();
        var edit = await handler.Handle(new WillRenameFilesParams
        {
            Files = new Container<FileRename>(new FileRename
            {
                OldUri = (Uri)DocumentUri.FromFileSystemPath(oldPath),
                NewUri = (Uri)DocumentUri.FromFileSystemPath(newPath)
            })
        }, CancellationToken.None);

        Assert.Null(edit);
    }

    [Fact]
    public async Task FileWithoutExplicitModule_DoesNotInventFilenameModuleOnRename()
    {
        const string oldPath = @"C:\project\math.scs";
        const string newPath = @"C:\project\algebra.scs";

        var handler = new FileRenameHandler();
        var edit = await handler.Handle(new WillRenameFilesParams
        {
            Files = new Container<FileRename>(new FileRename
            {
                OldUri = (Uri)DocumentUri.FromFileSystemPath(oldPath),
                NewUri = (Uri)DocumentUri.FromFileSystemPath(newPath)
            })
        }, CancellationToken.None);

        Assert.Null(edit);
    }

    [Fact]
    public void ModuleResolution_DoesNotMatchSimilarNames()
    {
        Assert.True(ModuleResolution.MatchesExactOrPrefix("math", "math"));
        Assert.True(ModuleResolution.MatchesExactOrPrefix("math.vec", "math"));
        Assert.False(ModuleResolution.MatchesExactOrPrefix("mathematics", "math"));
        Assert.False(ModuleResolution.MatchesExactOrPrefix("mymath", "math"));
    }

    [Fact]
    public void SemanticModel_ModuleQueries_DoNotInventFilenameModule_AndDistinguishSimilarNames()
    {
        const string filePath = @"C:\project\math.scs";
        const string otherPath = @"C:\project\mathematics.scs";
        const string consumer = @"C:\project\app.scs";

        var workspace = CreateWorkspace(
            (filePath, "func helper() { }\n"),
            (otherPath, "module mathematics;\nfunc m() { }\n"),
            (consumer, "module App;\nimport math;\nimport mathematics;\nfunc run() { }\n"));

        var consumerUnit = workspace.UnitsFor(consumer).Single(u => u.Document.Name == consumer);
        var model = workspace.Semantics.ModelFor(consumerUnit);

        var declared = model.GetDeclaredModule();
        Assert.Equal("App", declared?.Name);

        var mathUnit = workspace.UnitsFor(filePath).Single(u => u.Document.Name == filePath);
        Assert.Null(workspace.Semantics.ModelFor(mathUnit).GetDeclaredModule());

        var imports = model.GetImports();
        Assert.Equal(2, imports.Count);
        Assert.Null(model.ResolveImportTarget(imports[0]));
        Assert.Equal(otherPath, model.ResolveImportTarget(imports[1])?.Document.Name);
    }
}

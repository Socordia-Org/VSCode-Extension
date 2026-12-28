using Newtonsoft.Json.Linq;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Analysis;
using Socordia.LSP.Configuration;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;
using Range = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Socordia.LSP.Tests;

// The severity of a rule is set through one quick fix that opens the level picker. Two findings of the same rule on the
// same line share that entry, and the entry carries the command and arguments the editor needs to run it.
public class CodeActionSeverityTests
{
    [Fact]
    public async Task OrganizeImports_OffersOnlyAnEditForTheImportBlock()
    {
        const string text = "import System.Text;\r\nimport System.IO;\r\n\r\nfunc main() {}\r\n";
        var path = Path.Combine(Path.GetTempPath(), "organize.scs");
        var uri = DocumentUri.FromFileSystemPath(path);
        var buffers = new BufferManager();
        buffers.AddOrUpdateBuffer(uri, new DocumentParser(buffers, _ => []).Parse(path, text));
        var registry = new AnalyzerRegistry();
        var severities = new DiagnosticSeverityResolver(new EditorConfigOptionsProvider(new EditorConfigReader()));
        var handler = new CodeActionHandler(buffers, new Workspace(buffers), new AnalysisRunner(registry, severities), registry);

        var result = await handler.Handle(new CodeActionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = uri },
            Range = new Range(3, 0, 3, 0),
            Context = new CodeActionContext { Only = new Container<CodeActionKind>(CodeActionKind.SourceOrganizeImports) }
        }, CancellationToken.None);

        var action = Assert.Single(result!).CodeAction!;
        Assert.Equal(CodeActionKind.SourceOrganizeImports, action.Kind);
        var edit = Assert.Single(action.Edit!.Changes![uri]);
        Assert.Equal(0, edit.Range.Start.Line);
        Assert.Equal(1, edit.Range.End.Line);
        Assert.Equal("import System.IO;\r\nimport System.Text;", edit.NewText);
    }

    [Fact]
    public async Task SeverityAction_IsOfferedOncePerRule_AndRunsTheConfigureCommand()
    {
        const string text = """
            func Run() {
                return 2 + 3;
            }
            """;

        var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"socordia_severity_{Guid.NewGuid():N}")).FullName;
        var path = Path.Combine(directory, "main.scs");

        try
        {
            File.WriteAllText(path, text);
            File.WriteAllText(Path.Combine(directory, ".editorconfig"),
                "root = true\n[*.scs]\nsocordia_diagnostic.SOC012.severity = warning\n");

            var buffers = new BufferManager();
            var parser = new DocumentParser(buffers, _ => []);
            var uri = DocumentUri.FromFileSystemPath(path);
            buffers.AddOrUpdateBuffer(uri, parser.Parse(path, text));

            var workspace = new Workspace(buffers);
            var registry = new AnalyzerRegistry();
            var severities = new DiagnosticSeverityResolver(
                new EditorConfigOptionsProvider(new EditorConfigReader()));
            var handler = new CodeActionHandler(buffers, workspace, new AnalysisRunner(registry, severities), registry);

            var line = text[..text.IndexOf("return 2 + 3", StringComparison.Ordinal)].Count(c => c == '\n');
            var request = new CodeActionParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = uri },
                Range = new Range(line, 0, line, 0),
                Context = new CodeActionContext()
            };

            var actions = (await handler.Handle(request, CancellationToken.None))!.ToArray();
            var action = Assert.Single(actions,
                candidate => candidate.CodeAction?.Title == "Set SOC012 severity in .editorconfig...");

            Assert.Null(action.CodeAction!.Edit);
            Assert.Equal(CodeActionKind.QuickFix, action.CodeAction.Kind);

            var command = action.CodeAction.Command;
            Assert.NotNull(command);
            Assert.Equal("socordia.configureSeverity", command!.Name);
            Assert.Equal("Set SOC012 severity in .editorconfig...", command.Title);

            var arguments = Assert.IsType<JArray>(command.Arguments);
            Assert.Collection(arguments,
                argument => Assert.Equal(uri.ToString(), argument.Value<string>()),
                argument => Assert.Equal("SOC012", argument.Value<string>()),
                argument => Assert.Equal("warning", argument.Value<string>()));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}

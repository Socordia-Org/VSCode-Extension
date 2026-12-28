using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// The server publishes diagnostics either by push or by pull, never both, because the editor shows the two in
// separate collections.
public class SettingsInitializerTests
{
    private static FeatureSettings Initialize(ClientCapabilities capabilities)
    {
        var features = new FeatureSettings();
        var initializer = new SettingsInitializer(new AnalysisSettings(), new EditorSettings(), features,
            new UiCulture(), new Workspace(new BufferManager()));
        var request = new InitializeParams { Capabilities = capabilities };

        initializer.OnInitialized(null!, request, new InitializeResult(), CancellationToken.None).GetAwaiter().GetResult();

        return features;
    }

    [Fact]
    public void PullDiagnostics_AreDisabledWhenClientDoesNotSupportThem()
    {
        var features = Initialize(new ClientCapabilities());

        Assert.False(features.PullDiagnostics);
    }

    [Fact]
    public void PullDiagnostics_AreEnabledWhenClientSupportsThem()
    {
        var capabilities = new ClientCapabilities
        {
            TextDocument = new TextDocumentClientCapabilities
            {
                Diagnostic = new DiagnosticClientCapabilities()
            }
        };

        var features = Initialize(capabilities);

        Assert.True(features.PullDiagnostics);
    }

    [Fact]
    public void DiagnosticRefresh_IsReadFromClientCapabilities()
    {
        var capabilities = new ClientCapabilities
        {
            TextDocument = new TextDocumentClientCapabilities
            {
                Diagnostic = new DiagnosticClientCapabilities()
            },
            Workspace = new WorkspaceClientCapabilities
            {
                Diagnostics = new DiagnosticWorkspaceClientCapabilities { RefreshSupport = true }
            }
        };

        var features = Initialize(capabilities);

        Assert.True(features.SupportsDiagnosticRefresh);
    }
}

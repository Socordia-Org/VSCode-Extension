using Socordia.LSP.Analysis;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using OmniSharp.Extensions.LanguageServer.Server;

namespace Socordia.LSP.Core;

// Copies the editor's settings into the server's settings once, when the server has initialized.
public sealed class SettingsInitializer(AnalysisSettings settings, EditorSettings editor, FeatureSettings features, UiCulture ui,
    Workspace workspace)
    : IOnLanguageServerInitialized
{
    public Task OnInitialized(ILanguageServer server, InitializeParams request, InitializeResult response,
        CancellationToken cancellationToken)
    {
        var folders = request.WorkspaceFolders?.Where(folder => folder.Uri.Scheme == "file")
            .Select(folder => folder.Uri.GetFileSystemPath()).ToList();
        workspace.InitializeWorkspaceFolders(folders ??
            (request.RootUri is { Scheme: "file" } root ? [root.GetFileSystemPath()] : []));

        var analysis = AnalysisSettings.FromInitializationOptions(request.InitializationOptions);
        settings.ReferencesCodeLens = analysis.ReferencesCodeLens;
        settings.TestsCodeLens = analysis.TestsCodeLens;
        settings.GeneratedCodeLens = analysis.GeneratedCodeLens;

        features.ReadFrom(request.InitializationOptions);

        // The editor shows push and pull diagnostics in separate collections, so only use pull when the client
        // supports it and the feature is enabled; otherwise every problem would appear twice.
        features.PullDiagnostics = features.PullDiagnostics
            && request.Capabilities?.TextDocument?.Diagnostic.IsSupported == true;
        features.SupportsDiagnosticRefresh =
            request.Capabilities?.Workspace?.Diagnostics.Value?.RefreshSupport == true;

        editor.VariableTypeHints = EditorSettings.FromInitializationOptions(request.InitializationOptions)
            .VariableTypeHints;

        // The words the server shows are read in the language the editor runs in, as the C# extension does.
        if (request.Locale is { Length: > 0 } locale)
            ui.Locale = locale;

        return Task.CompletedTask;
    }
}

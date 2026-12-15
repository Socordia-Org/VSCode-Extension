using Socordia.LSP.Analysis;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using OmniSharp.Extensions.LanguageServer.Server;

namespace Socordia.LSP.Core;

// Copies the editor's settings into the server's settings once, when the server has initialized.
public sealed class SettingsInitializer(AnalysisSettings settings, EditorSettings editor, FeatureSettings features, UiCulture ui)
    : IOnLanguageServerInitialized
{
    public Task OnInitialized(ILanguageServer server, InitializeParams request, InitializeResult response,
        CancellationToken cancellationToken)
    {
        var analysis = AnalysisSettings.FromInitializationOptions(request.InitializationOptions);
        settings.ReferencesCodeLens = analysis.ReferencesCodeLens;
        settings.TestsCodeLens = analysis.TestsCodeLens;

        features.ReadFrom(request.InitializationOptions);

        editor.VariableTypeHints = EditorSettings.FromInitializationOptions(request.InitializationOptions)
            .VariableTypeHints;

        // The words the server shows are read in the language the editor runs in, as the C# extension does.
        if (request.Locale is { Length: > 0 } locale)
            ui.Locale = locale;

        return Task.CompletedTask;
    }
}

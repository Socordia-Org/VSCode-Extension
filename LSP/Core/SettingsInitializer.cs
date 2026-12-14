using Socordia.LSP.Analysis;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using OmniSharp.Extensions.LanguageServer.Server;

namespace Socordia.LSP.Core;

// Copies the editor's settings into the analysis settings once, when the server has initialized.
public sealed class SettingsInitializer(AnalysisSettings settings, UiCulture ui) : IOnLanguageServerInitialized
{
    public Task OnInitialized(ILanguageServer server, InitializeParams request, InitializeResult response,
        CancellationToken cancellationToken)
    {
        var read = AnalysisSettings.FromInitializationOptions(request.InitializationOptions);

        settings.DisabledRules.Clear();
        foreach (var rule in read.DisabledRules)
            settings.DisabledRules.Add(rule);

        // The words the server shows are read in the language the editor runs in, as the C# extension does.
        if (request.Locale is { Length: > 0 } locale)
            ui.Locale = locale;

        return Task.CompletedTask;
    }
}

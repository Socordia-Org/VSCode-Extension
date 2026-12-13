using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using OmniSharp.Extensions.LanguageServer.Server;
using Socordia.LSP.Analysis;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;

namespace Socordia.LSP;

public static class Program
{
    public static async Task Main(string[] args)
    {
        var server = await LanguageServer.From(options =>
            options
                .WithInput(Console.OpenStandardInput())
                .WithOutput(Console.OpenStandardOutput())
                .WithLoggerFactory(new LoggerFactory())
                .AddDefaultLoggingProvider()
                .WithServices(ConfigureServices)
                .WithHandler<TextDocumentSyncHandler>()
                .WithHandler<CompletionHandler>()
                .WithHandler<HoverHandler>()
                .WithHandler<RenameHandler>()
                .WithHandler<DefinitionHandler>()
                .WithHandler<DocumentSymbolHandler>()
                .WithHandler<ReferencesHandler>()
                .WithHandler<WorkspaceSymbolHandler>()
                .WithHandler<PrepareRenameHandler>()
                .WithHandler<FoldingRangeHandler>()
                .WithHandler<DocumentFormattingHandler>()
                .WithHandler<SemanticTokensHandler>()
                .WithHandler<SignatureHelpHandler>()
                .WithHandler<CodeActionHandler>()
                .WithServerInfo(new ServerInfo { Name = "Socordia LSP", Version = "1.0.0.0" })
        );

        await server.WasShutDown;
    }

    private static void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton<BufferManager>();
        services.AddSingleton<TextDocumentSyncHandler>();
        services.AddSingleton<Workspace>();
        services.AddSingleton<SymbolResolver>();
        services.AddSingleton<AnalyzerRegistry>();
        services.AddSingleton<AnalysisSettings>();
        services.AddSingleton<AnalysisRunner>();
        services.AddSingleton<IOnLanguageServerInitialized, SettingsInitializer>();
    }
}

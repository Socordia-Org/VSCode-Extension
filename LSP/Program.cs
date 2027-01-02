using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using OmniSharp.Extensions.LanguageServer.Protocol.Server;
using OmniSharp.Extensions.LanguageServer.Server;
using Socordia.LSP.Analysis;
using Socordia.LSP.Configuration;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;

namespace Socordia.LSP;

public static class Program
{
    public static async Task Main(string[] args)
    {
        ModuleNamesLink.Connect();
        Console.Error.WriteLine($"Socordia language server, compiler {CompilerInfo.Version}");
        var server = await CreateServer(Console.OpenStandardInput(), Console.OpenStandardOutput());

        await server.WasShutDown;
    }

    // The server wired to the given streams. The editor passes the console; a test drives it in memory.
    public static Task<LanguageServer> CreateServer(Stream input, Stream output)
    {
        return LanguageServer.From(options =>
            options
                .WithInput(input)
                .WithOutput(output)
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
                .WithHandler<SelectionRangeHandler>()
                .WithHandler<LinkedEditingRangeHandler>()
                .WithHandler<CallHierarchyHandler>()
                .WithHandler<DeclarationHandler>()
                .WithHandler<DocumentHighlightHandler>()
                .WithHandler<DocumentLinkHandler>()
                .WithHandler<DocumentRangeFormattingHandler>()
                .WithHandler<ExecuteCommandHandler>()
                .WithHandler<FileRenameHandler>()
                .WithHandler<FormatOnSaveHandler>()
                .WithHandler<ImplementationHandler>()
                .WithHandler<InlineValueHandler>()
                .WithHandler<OnTypeFormattingHandler>()
                .WithHandler<PullDiagnosticsHandler>()
                .WithHandler<TypeDefinitionHandler>()
                .WithHandler<TypeHierarchyHandler>()
                .WithHandler<WorkspaceFolderChangeHandler>()
                .WithHandler<CodeActionHandler>()
                .WithHandler<CodeLensHandler>()
                .WithHandler<InlayHintHandler>()
                .WithHandler<EditorConfigChangeHandler>()
                .WithHandler<MetadataSourceHandler>()
                .WithHandler<GeneratedSourceHandler>()
                .WithHandler<MixinExpansionTraceHandler>()
                .WithHandler<IlSourceHandler>()
                .WithHandler<SolutionTreeHandler>()
                .WithHandler<ListTemplatesHandler>()
                .WithHandler<AddProjectHandler>()
                .WithHandler<PackageReferencesHandler>()
                .WithHandler<ReloadProjectsHandler>()
                .WithServerInfo(new ServerInfo { Name = "Socordia LSP", Version = "1.0.0.0" }));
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
        services.AddSingleton<UiCulture>();
        services.AddSingleton<EditorSettings>();
        services.AddSingleton<FeatureSettings>();
        services.AddSingleton<DiagnosticsSource>();
        services.AddSingleton<WorkspaceProgress>();
        services.AddSingleton<IEditorConfigReader, EditorConfigReader>();
        services.AddSingleton<IEditorConfigOptionsProvider, EditorConfigOptionsProvider>();
        services.AddSingleton<DiagnosticSeverityResolver>();
        services.AddSingleton<IOnLanguageServerInitialized, SettingsInitializer>();
    }
}

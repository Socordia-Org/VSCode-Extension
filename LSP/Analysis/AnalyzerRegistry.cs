using System.Collections.Concurrent;
using System.Reflection;
using Socordia.LSP.Core;

namespace Socordia.LSP.Analysis;

// Finds analyzers and code fixes in the assemblies a project references, the way Roslyn loads analyzer DLLs.
// Built-in analyzers are always present; user assemblies add their own rules and fixes.
public sealed class AnalyzerRegistry
{
    private readonly List<IDiagnosticAnalyzer> _analyzers = [];
    private readonly List<ICodeFixProvider> _fixes = [];
    private readonly List<IRefactoringProvider> _refactorings = [];
    private readonly ConcurrentDictionary<string, Lazy<Providers>> _loaded = new(Workspace.Paths);

    public IReadOnlyList<IDiagnosticAnalyzer> Analyzers => _analyzers;
    public IReadOnlyList<ICodeFixProvider> Fixes => _fixes;
    public IReadOnlyList<IRefactoringProvider> Refactorings => _refactorings;

    private sealed record Providers(IReadOnlyList<IDiagnosticAnalyzer> Analyzers,
        IReadOnlyList<ICodeFixProvider> Fixes, IReadOnlyList<IRefactoringProvider> Refactorings);

    public AnalyzerRegistry()
    {
        _analyzers.AddRange(BuiltIn.All);
        // Editor-only: the compiler reports the same error itself, so the build does not run this rule.
        _analyzers.Add(new LanguageVersionAnalyzer());
        _fixes.Add(new MissingImportCodeFix());
        _fixes.Add(new TypeNameCodeFix());
        _fixes.Add(new DuplicateImportCodeFix());
        _fixes.Add(new UnusedImportCodeFix());
        _fixes.Add(new UnusedLocalCodeFix());
        _fixes.Add(new UnreachableCodeCodeFix());
        _fixes.Add(new AddDocCommentCodeFix());
        _fixes.Add(new MixedOperatorsCodeFix());
        _fixes.Add(new UnusedParameterCodeFix());
        _fixes.Add(new UnsortedImportsCodeFix());
        _fixes.Add(new ExtraBlankLinesCodeFix());
        _fixes.Add(new TrailingWhitespaceCodeFix());
        _fixes.Add(new NamingPrefixCodeFix());
        _fixes.Add(new ImplementInterfaceCodeFix());
        _fixes.Add(new ImplementBaseClassCodeFix());
        _fixes.Add(new ImplementBlockCodeFix());
        _fixes.Add(new EmptyBlockCodeFix());
        _fixes.Add(new AsyncWithoutAwaitCodeFix());
        _fixes.Add(new AwaitOutsideAsyncCodeFix());
        _fixes.Add(new PreferCancellationTokenOverloadCodeFix());
        _fixes.Add(new ExhaustivenessCodeFix());
        _fixes.Add(new SuppressMessageCodeFix());
        _fixes.Add(new PrimaryConstructorFix());

        _refactorings.Add(new SortImportsRefactoring());
        _refactorings.Add(new CallChainToPipeRefactoring());
        _refactorings.Add(new BreakChainedCallsRefactoring());
    }

    public IEnumerable<IDiagnosticAnalyzer> AnalyzersFor(IEnumerable<string> paths) =>
        _analyzers.Concat(ProjectProviders(paths).SelectMany(providers => providers.Analyzers));

    public IEnumerable<ICodeFixProvider> FixesFor(string diagnosticId, IEnumerable<string>? paths = null) =>
        _fixes.Concat(ProjectProviders(paths ?? []).SelectMany(providers => providers.Fixes))
            .Where(fix => fix.FixableDiagnosticIds.Contains(diagnosticId));

    public IEnumerable<IRefactoringProvider> RefactoringsFor(IEnumerable<string> paths) =>
        _refactorings.Concat(ProjectProviders(paths).SelectMany(providers => providers.Refactorings));

    private IEnumerable<Providers> ProjectProviders(IEnumerable<string> paths)
    {
        foreach (var path in paths.Distinct(Workspace.Paths))
        {
            if (File.Exists(path))
                yield return _loaded.GetOrAdd(path, p => new Lazy<Providers>(() => LoadAssembly(p))).Value;
        }
    }

    private static Providers LoadAssembly(string path)
    {
        var analyzers = new List<IDiagnosticAnalyzer>();
        var fixes = new List<ICodeFixProvider>();
        var refactorings = new List<IRefactoringProvider>();
        try
        {
            foreach (var type in SafeTypes(Assembly.LoadFrom(path)))
            {
                if (type.IsAbstract || type.IsInterface ||
                    !(typeof(IDiagnosticAnalyzer).IsAssignableFrom(type) || typeof(ICodeFixProvider).IsAssignableFrom(type) ||
                      typeof(IRefactoringProvider).IsAssignableFrom(type)))
                    continue;

                var provider = Create(type);
                if (provider is IDiagnosticAnalyzer analyzer)
                    analyzers.Add(analyzer);
                if (provider is ICodeFixProvider fix)
                    fixes.Add(fix);
                if (provider is IRefactoringProvider refactoring)
                    refactorings.Add(refactoring);
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Cannot load analyzer assembly {path}: {ex.Message}");
        }

        return new Providers(analyzers, fixes, refactorings);
    }

    private static IEnumerable<Type> SafeTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.OfType<Type>();
        }
    }

    private static object? Create(Type type)
    {
        try
        {
            return type.GetConstructor(Type.EmptyTypes) is null ? null : Activator.CreateInstance(type);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Cannot create analyzer provider {type.FullName}: {ex.Message}");
            return null;
        }
    }
}

using System.Reflection;

namespace Socordia.LSP.Analysis;

// Finds analyzers and code fixes in the assemblies a project references, the way Roslyn loads analyzer DLLs.
// Built-in analyzers are always present; user assemblies add their own rules and fixes.
public sealed class AnalyzerRegistry
{
    private readonly List<IDiagnosticAnalyzer> _analyzers = [];
    private readonly List<ICodeFixProvider> _fixes = [];
    private readonly List<IRefactoringProvider> _refactorings = [];
    private readonly HashSet<string> _loaded = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<IDiagnosticAnalyzer> Analyzers => _analyzers;
    public IReadOnlyList<ICodeFixProvider> Fixes => _fixes;
    public IReadOnlyList<IRefactoringProvider> Refactorings => _refactorings;

    public AnalyzerRegistry()
    {
        _analyzers.Add(new MissingImportAnalyzer());
        _fixes.Add(new MissingImportCodeFix());

        _analyzers.Add(new DuplicateImportAnalyzer());
        _fixes.Add(new DuplicateImportCodeFix());
        _analyzers.Add(new UnusedImportAnalyzer());
        _fixes.Add(new UnusedImportCodeFix());
        _analyzers.Add(new MissingReturnTypeAnalyzer());
        _analyzers.Add(new UnusedLocalAnalyzer());
        _fixes.Add(new UnusedLocalCodeFix());
        _analyzers.Add(new UnreachableCodeAnalyzer());
        _fixes.Add(new UnreachableCodeCodeFix());
        _analyzers.Add(new MissingDocCommentAnalyzer());
        _fixes.Add(new AddDocCommentCodeFix());
        _analyzers.Add(new MixedOperatorsAnalyzer());
        _fixes.Add(new MixedOperatorsCodeFix());

        _analyzers.Add(new UnusedParameterAnalyzer());
        _fixes.Add(new UnusedParameterCodeFix());
        _analyzers.Add(new EmptyBlockAnalyzer());
        _analyzers.Add(new ShadowedLocalAnalyzer());
        _analyzers.Add(new MagicNumberAnalyzer());
        _analyzers.Add(new ModuleNameAnalyzer());
        _analyzers.Add(new UnusedFunctionAnalyzer());

        _analyzers.Add(new UnsortedImportsAnalyzer());
        _fixes.Add(new UnsortedImportsCodeFix());
        _analyzers.Add(new ExtraBlankLinesAnalyzer());
        _fixes.Add(new ExtraBlankLinesCodeFix());
        _analyzers.Add(new TrailingWhitespaceAnalyzer());
        _analyzers.Add(new NamingPrefixAnalyzer());
        _fixes.Add(new NamingPrefixCodeFix());
        _fixes.Add(new TrailingWhitespaceCodeFix());

        _refactorings.Add(new SortImportsRefactoring());
    }

    // Loads the analyzers and fixes of every assembly that is not loaded yet, so each DLL is read only once.
    public void LoadAll(IEnumerable<string> assemblyPaths)
    {
        foreach (var path in assemblyPaths)
        {
            if (_loaded.Add(path))
                LoadAssembly(path);
        }
    }

    // Loads every analyzer and fix type from an assembly. A DLL that does not load is skipped, so one bad
    // library does not stop the others.
    private void LoadAssembly(string path)
    {
        Assembly assembly;
        try
        {
            assembly = Assembly.LoadFrom(path);
        }
        catch (Exception)
        {
            return;
        }

        foreach (var type in SafeTypes(assembly))
        {
            if (type.IsAbstract || type.IsInterface)
                continue;

            if (typeof(IDiagnosticAnalyzer).IsAssignableFrom(type) && Create(type) is IDiagnosticAnalyzer analyzer)
                _analyzers.Add(analyzer);

            if (typeof(ICodeFixProvider).IsAssignableFrom(type) && Create(type) is ICodeFixProvider fix)
                _fixes.Add(fix);

            if (typeof(IRefactoringProvider).IsAssignableFrom(type) && Create(type) is IRefactoringProvider refactoring)
                _refactorings.Add(refactoring);
        }
    }

    // Returns the fixes registered for a diagnostic identifier.
    public IEnumerable<ICodeFixProvider> FixesFor(string diagnosticId) =>
        _fixes.Where(f => f.FixableDiagnosticIds.Contains(diagnosticId));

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
        return type.GetConstructor(Type.EmptyTypes) is null ? null : Activator.CreateInstance(type);
    }
}

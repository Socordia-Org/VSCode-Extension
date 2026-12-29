using System.Collections.Concurrent;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.Semantics;
using Socordia.Semantics.Binding;
using Socordia.Semantics.Library;
using Socordia.Semantics.Symbols;
using Socordia.Semantics.Types;

namespace Socordia.LSP.Core;

// A free function as the editor shows it: its signature and the module that declares it.
public sealed record FunctionSignature(string Name, IReadOnlyList<string> Parameters, string? ReturnType, string? Module,
    string? Documentation = null, string? TypeHeader = null, string? TypeParameters = null)
{
    public IReadOnlyList<ArgumentParameter> ArgumentParameters { get; init; } = [];

    // The source function the signature was read from, or null for a library method. Its parameters keep their attributes.
    public FunctionDefinition? Source { get; init; }

    // The syntax each parameter is marked with through StringSyntax, by parameter position. Library methods fill it from
    // their metadata, so the same completion works for both.
    public IReadOnlyDictionary<int, string> StringSyntaxes { get; init; } = new Dictionary<int, string>();

    public int ParameterCount => Parameters.Count;

    public IReadOnlyList<string> ParameterNames => Parameters.Select(ParameterName).ToList();

    private static string ParameterName(string parameter)
    {
        var colon = parameter.IndexOf(':');
        var name = (colon < 0 ? parameter : parameter[..colon]).Trim();
        return name.StartsWith("out ", StringComparison.Ordinal) ? name[4..].Trim() : name;
    }

    // A constructor is shown under its type, with the type's parameters and their defaults, such as
    // `class Cache<K, V = string>(size: i32)`. A generic function is shown with its type parameters, such as
    // `func pick<T, U = string>(first: T)`. Any other function is shown as `func name(...)`.
    public string Declaration => TypeHeader is not null
        ? $"{TypeHeader}({string.Join(", ", Parameters)})"
        : $"func {Name}{TypeParameters}({string.Join(", ", Parameters)})"
          + (ReturnType is null ? string.Empty : $": {ReturnType}");

    public string Detail => $"({string.Join(", ", Parameters)}): {ReturnType ?? "?"}";
}

// Finds free functions for the editor: the ones declared in the open documents and the ones a referenced assembly
// carries for a module. A module's free functions are the public static methods of its `Globals` type.
public static class FunctionCatalog
{
    public static IEnumerable<FunctionSignature> FromOpenUnits(CompilationUnit current,
        IEnumerable<CompilationUnit> units, string? name = null)
    {
        var all = units.ToList();
        var currentModule = ModuleNames.Of(current);
        var imports = ModuleNames.ImportedModules(current, all);

        foreach (var unit in all)
        {
            if (!IsVisible(current, unit, currentModule, imports))
                continue;

            var module = ModuleNames.Of(unit);

            foreach (var function in unit.Declarations.Children.OfType<FunctionDefinition>())
            {
                if (function.Parent is not RootBlock)
                    continue;

                if (name is not null && function.Signature.Name.Name != name)
                    continue;

                yield return Of(function.Signature, module, function);
            }
        }
    }

    // Functions of another document are visible when they belong to the same module, to the global namespace, or
    // to a module the current document imports.
    public static bool IsVisible(CompilationUnit current, CompilationUnit declaring, string? currentModule,
        IReadOnlySet<string> imports)
    {
        if (ReferenceEquals(current, declaring))
            return true;

        var module = ModuleNames.Of(declaring);
        if (string.IsNullOrEmpty(module))
            return true;

        if (string.Equals(module, currentModule, StringComparison.Ordinal))
            return true;

        return imports.Contains(module);
    }

    // Free functions of the imported modules in the referenced assemblies. Only assemblies that carry a `Globals`
    // type for one of the modules are loaded, so unrelated references are skipped after reading their metadata.
    public static IEnumerable<FunctionSignature> FromAssemblies(IEnumerable<string> assemblies,
        IEnumerable<string> modules, string? name = null)
    {
        var wanted = modules.ToHashSet(StringComparer.Ordinal);
        if (wanted.Count == 0)
            yield break;

        foreach (var assembly in assemblies.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!GlobalsModulesOf(assembly).Overlaps(wanted))
                continue;

            foreach (var signature in FunctionsOf(assembly))
            {
                if (signature.Module is null || !wanted.Contains(signature.Module))
                    continue;

                if (name is not null && signature.Name != name)
                    continue;

                yield return signature;
            }
        }
    }

    // The top-level names a module declares, from the open documents and the referenced assemblies. An unused-import
    // rule uses it to see that a module is used through one of its names, not only through the path's last segment.
    public static IEnumerable<string> NamesInModule(IEnumerable<CompilationUnit> units, IEnumerable<string> assemblies,
        string module)
    {
        foreach (var unit in units)
        {
            if (!string.Equals(ModuleNames.Of(unit), module, StringComparison.Ordinal))
                continue;

            foreach (var declaration in unit.Declarations.Children.OfType<Declaration>())
            {
                if (declaration is ModuleDeclaration or ImportStatement)
                    continue;

                if (DeclarationNames.Of(declaration) is { Length: > 0 } declarationName)
                {
                    yield return declarationName;

                    if (declarationName.EndsWith("Attribute", StringComparison.Ordinal)
                        && declarationName.Length > "Attribute".Length)
                        yield return declarationName[..^"Attribute".Length];
                }
            }
        }

        foreach (var signature in FromAssemblies(assemblies, [module]))
            yield return signature.Name;

        foreach (var typeName in Utils.TypeNamesInNamespace(module, assemblies))
            yield return typeName;
    }

    public static FunctionSignature FromDeclaration(FunctionDefinition function, string? module) =>
        Of(function.Signature, module, function) with { Source = function };

    // The editor shape of overload symbols from the semantic model: source functions and constructors, print aliases
    // and reflected library methods all become the signature help and named argument completion show.
    public static IEnumerable<FunctionSignature> FromSymbols(IEnumerable<Symbol> symbols)
    {
        foreach (var symbol in symbols)
        {
            if (symbol.Declaration is FunctionDefinition function)
            {
                var module = symbol.Unit is null ? null : ModuleNames.Of(symbol.Unit);
                var signature = FromDeclaration(function, module);

                if (function is ConstructorDefinition && function.Parent is ClassDeclaration type)
                    signature = signature with { TypeHeader = SymbolFormat.TypeHeader(type) };

                yield return signature;
                continue;
            }

            if (symbol.ClrMember is ConstructorInfo constructor && constructor.DeclaringType is { } declaring)
            {
                var parameters = constructor.GetParameters();
                yield return new FunctionSignature(declaring.Name,
                    parameters.Select(ParameterText).ToList(), null,
                    declaring.Namespace ?? symbol.ContainingType?.Display,
                    TypeHeader: ReflectionTypeHeader(declaring))
                {
                    ArgumentParameters = ReflectionParameters(parameters),
                    StringSyntaxes = ReflectionStringSyntaxes(parameters)
                };
                continue;
            }

            if (symbol.ClrMember is MethodInfo method)
            {
                var methodType = method.DeclaringType;
                var module = methodType is { Name: "Globals" }
                    ? methodType.Namespace
                    : symbol.ClrType?.FullName ?? symbol.ContainingType?.Display;
                yield return FromMethod(method, symbol.Name, module);
            }
        }
    }

    public static CompletionItem ToCompletionItem(FunctionSignature signature)
    {
        var documentation = !string.IsNullOrEmpty(signature.Module)
            ? DocumentationFor(signature.Declaration, signature.Module)
            : null;

        return new CompletionItem
        {
            Label = signature.Name,
            Kind = CompletionItemKind.Function,
            Detail = signature.Detail,
            LabelDetails = new CompletionItemLabelDetails
            {
                Detail = signature.Detail,
                Description = signature.Module
            },
            Documentation = documentation,
            SortText = CompletionSortText.Library
        };
    }

    // The markdown block for one or more overloads, with the module(s) they come from.
    public static string Markup(IEnumerable<FunctionSignature> signatures)
    {
        var list = signatures.DistinctBy(signature => (signature.Detail, signature.Module)).ToList();
        var text = $"```scs\n{string.Join("\n", list.Select(signature => signature.Declaration))}\n```";

        var modules = list
            .Select(signature => signature.Module)
            .Where(module => !string.IsNullOrEmpty(module))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (modules.Count == 1)
            text += $"\n\nModule: `{modules[0]}`";
        else if (modules.Count > 1)
            text += "\n\nModules: " + string.Join(", ", modules.Select(module => $"`{module}`"));

        return text;
    }

    public static StringOrMarkupContent DocumentationFor(string declaration, string? module)
    {
        var value = $"```scs\n{declaration}\n```";
        if (!string.IsNullOrEmpty(module))
            value += $"\n\nModule: `{module}`";

        return new StringOrMarkupContent(new MarkupContent
        {
            Kind = MarkupKind.Markdown,
            Value = value
        });
    }

    private static FunctionSignature Of(Signature signature, string? module, Declaration? declaration = null)
    {
        var parameters = signature.Parameters.ToList();

        return new(
            signature.Name.Name,
            parameters.Select(SymbolFormat.Parameter).ToList(),
            SymbolFormat.ReturnType(signature),
            module,
            DocTextOf(declaration),
            TypeParameters: SymbolFormat.TypeParameterList(signature.TypeParameters,
                signature.TypeParameterDefaults.Select(defaultType => defaultType?.ToString()).ToList()))
        {
            ArgumentParameters = parameters.Select(ParameterShape).ToList()
        };
    }

    private static ArgumentParameter ParameterShape(ParameterDeclaration parameter) =>
        new(parameter.Name, isRequired: parameter.DefaultValue is null && !parameter.IsParams, isParams: parameter.IsParams);

    // The text of the XML doc comment of a declaration, or null when it has none.
    private static string? DocTextOf(Declaration? declaration) => DocComments.Text(declaration);

    private static readonly ConcurrentDictionary<string, (DateTime Stamp, IReadOnlySet<string> Modules)> GlobalsCache =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly ConcurrentDictionary<string, (DateTime Stamp, IReadOnlyList<FunctionSignature> Functions)> FunctionCache =
        new(StringComparer.OrdinalIgnoreCase);

    private static IReadOnlySet<string> GlobalsModulesOf(string assembly)
    {
        if (!TryReadStamp(assembly, out var stamp))
            return EmptyModules;

        if (GlobalsCache.TryGetValue(assembly, out var cached) && cached.Stamp == stamp)
            return cached.Modules;

        var modules = ReadGlobalsModules(assembly);
        GlobalsCache[assembly] = (stamp, modules);
        return modules;
    }

    private static IReadOnlyList<FunctionSignature> FunctionsOf(string assembly)
    {
        if (!TryReadStamp(assembly, out var stamp))
            return [];

        if (FunctionCache.TryGetValue(assembly, out var cached) && cached.Stamp == stamp)
            return cached.Functions;

        var functions = ReadFunctions(assembly);
        FunctionCache[assembly] = (stamp, functions);
        return functions;
    }

    private static bool TryReadStamp(string assembly, out DateTime stamp)
    {
        try
        {
            stamp = File.GetLastWriteTimeUtc(assembly);
            return File.Exists(assembly);
        }
        catch (Exception)
        {
            stamp = default;
            return false;
        }
    }

    // Reads only the type table, so an assembly without a Globals type for the module is never loaded.
    private static IReadOnlySet<string> ReadGlobalsModules(string assembly)
    {
        try
        {
            using var stream = File.OpenRead(assembly);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata)
                return EmptyModules;

            var reader = pe.GetMetadataReader();
            var modules = new HashSet<string>(StringComparer.Ordinal);

            foreach (var handle in reader.TypeDefinitions)
            {
                var type = reader.GetTypeDefinition(handle);
                if (!reader.StringComparer.Equals(type.Name, "Globals"))
                    continue;

                var module = reader.GetString(type.Namespace);
                if (module.Length > 0)
                    modules.Add(module);
            }

            return modules;
        }
        catch (Exception)
        {
            return EmptyModules;
        }
    }

    private static IReadOnlyList<FunctionSignature> ReadFunctions(string assembly)
    {
        try
        {
            var types = ExportedTypes(Assembly.LoadFrom(assembly));

            return types
                .Where(type => type.Name == "Globals" && type.Namespace is not null)
                .SelectMany(type => type
                    .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                    .Where(method => !method.IsSpecialName && !method.IsAbstract &&
                                     !method.Name.StartsWith('<'))
                    .Select(method => SignatureOf(method, type.Namespace)))
                .ToList();
        }
        catch (Exception)
        {
            // A library that cannot be loaded contributes no functions, but must not stop completion.
            return [];
        }
    }

    private static IEnumerable<Type> ExportedTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetExportedTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            return exception.Types.Where(type => type is not null)!;
        }
    }

    // The constructors of a library type, shown under the type with its type parameters, such as
    // `class Cache<K, V>(size: i32)`. A type that cannot be read contributes none.
    public static IEnumerable<FunctionSignature> ConstructorsOf(Type type, string? module)
    {
        var header = ReflectionTypeHeader(type);

        return type.GetConstructors(BindingFlags.Public | BindingFlags.Instance)
            .Select(constructor =>
            {
                var parameters = constructor.GetParameters();
                return new FunctionSignature(
                    type.Name, parameters.Select(ParameterText).ToList(), null, module,
                    TypeHeader: header)
                {
                    ArgumentParameters = ReflectionParameters(parameters),
                    StringSyntaxes = ReflectionStringSyntaxes(parameters)
                };
            });
    }

    // `class Cache<K, V>`: the kind and name of a library type with its type parameters. The arity suffix of the
    // metadata name (`Cache`2`) is not shown.
    private static string ReflectionTypeHeader(Type type)
    {
        var kind = type.IsValueType ? "struct" : type.IsInterface ? "interface" : "class";
        var name = NameText.StripArity(type.Name);

        // A constructed type such as Cache<int, string> is shown by its definition, so the names are the parameters.
        var definition = type.IsGenericType ? type.GetGenericTypeDefinition() : type;
        var defaults = TypeParameterDefaultsOf(definition);
        var parameters = definition.IsGenericTypeDefinition
            ? definition.GetGenericArguments().Select(argument => defaults.TryGetValue(argument.Name, out var text)
                ? $"{argument.Name} = {text}"
                : argument.Name)
            : [];

        var list = string.Join(", ", parameters);
        return list.Length == 0 ? $"{kind} {name}" : $"{kind} {name}<{list}>";
    }

    // The defaults the compiler wrote as TypeParameterDefaultAttribute on a library type, keyed by the parameter's name.
    // The attribute is read by its name, so the library needs no reference to Socordia.Runtime.
    private static Dictionary<string, string> TypeParameterDefaultsOf(Type definition)
    {
        var defaults = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var data in definition.GetCustomAttributesData())
        {
            if (data.AttributeType.FullName != "Socordia.Core.CompilerService.TypeParameterDefaultAttribute")
                continue;

            if (data.ConstructorArguments is [{ Value: string parameter }, { Value: string text }])
                defaults[parameter] = text;
        }

        return defaults;
    }

    // A reflection method under another name, such as an alias of a library method.
    public static FunctionSignature FromMethod(MethodInfo method, string name, string? module) =>
        SignatureOf(method, module) with { Name = name };

    private static FunctionSignature SignatureOf(MethodInfo method, string? module)
    {
        var parameterInfos = method.GetParameters();
        var parameters = parameterInfos
            .Select((parameter, index) => ParameterText(parameter, index))
            .ToList();

        // A generic method is shown with its type parameters and their defaults, read the same way as those of a type.
        var names = method.IsGenericMethodDefinition
            ? method.GetGenericArguments().Select(argument => argument.Name).ToList()
            : [];
        var defaults = method.IsGenericMethodDefinition
            ? method.GetGenericArguments().Select(argument => DefaultTextOf(method, argument.Name)).ToList()
            : new List<string?>();

        return new FunctionSignature(method.Name, parameters, ReflectionTypeName(method.ReturnType), module,
            TypeParameters: SymbolFormat.TypeParameterList(names, defaults))
        {
            ArgumentParameters = ReflectionParameters(parameterInfos),
            StringSyntaxes = ReflectionStringSyntaxes(parameterInfos)
        };
    }

    // The syntax names of the StringSyntax marks in the metadata, by parameter position. Only the parameters that carry
    // the mark appear in the result.
    private static IReadOnlyDictionary<int, string> ReflectionStringSyntaxes(IReadOnlyList<ParameterInfo> parameters)
    {
        var syntaxes = new Dictionary<int, string>();
        for (var index = 0; index < parameters.Count; index++)
        {
            var mark = parameters[index].GetCustomAttributesData().FirstOrDefault(data =>
                data.AttributeType.FullName == "System.Diagnostics.CodeAnalysis.StringSyntaxAttribute");
            if (mark is { ConstructorArguments.Count: > 0, ConstructorArguments: var arguments }
                && arguments[0].Value is string syntax)
            {
                syntaxes[index] = syntax;
            }
        }

        return syntaxes;
    }

    private static IReadOnlyList<ArgumentParameter> ReflectionParameters(IReadOnlyList<ParameterInfo> parameters) =>
        parameters.Select((parameter, index) =>
        {
            var isParams = parameter.IsDefined(typeof(ParamArrayAttribute), inherit: false);
            var isRequired = !parameter.IsOptional && !parameter.HasDefaultValue && !isParams;

            return new ArgumentParameter(parameter.Name ?? "arg" + (index + 1), isRequired, isParams: isParams);
        }).ToList();

    // The default text of a type parameter of a method, as its TypeParameterDefaultAttribute gives it, or null.
    private static string? DefaultTextOf(MethodInfo method, string parameter)
    {
        foreach (var data in method.GetCustomAttributesData())
        {
            if (data.AttributeType.FullName != "Socordia.Core.CompilerService.TypeParameterDefaultAttribute")
                continue;

            if (data.ConstructorArguments is [{ Value: string name }, { Value: string text }] && name == parameter)
                return text;
        }

        return null;
    }

    private static string ParameterText(ParameterInfo parameter, int index)
    {
        var prefix = parameter.ParameterType.IsByRef
            ? parameter.IsOut ? "out " : "ref "
            : string.Empty;

        return $"{prefix}{parameter.Name ?? "arg" + (index + 1)}: {ReflectionTypeName(parameter.ParameterType)}";
    }

    private static string ReflectionTypeName(Type type)
    {
        if (type.IsByRef)
            return ReflectionTypeName(type.GetElementType()!);

        if (type.IsArray)
            return ReflectionTypeName(type.GetElementType()!) + "[]";

        return PrimitiveTypeNames.TryGetName(type, out var name) ? name : type.Name;
    }

    private static readonly IReadOnlySet<string> EmptyModules = new HashSet<string>(StringComparer.Ordinal);
}

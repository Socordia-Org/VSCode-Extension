using System.Reflection;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.CodeAnalysis.AST.TypeNames;

namespace Socordia.LSP.Core;

// Completion inside a generic argument list: `List<|>`, `Box<|>::new(...)`, `Identity<|>(...)`, `obj.Map<|>(...)`
// and `includes Producer<|>` offer the types that fit there. When the generic declaration has a `where` clause for
// that position, only types satisfying its constraints are offered.
public static class GenericTypeCompletion
{
    internal static readonly (string Name, bool IsValueType)[] PrimitiveTypes =
    [
        ("i8", true), ("u8", true), ("i16", true), ("u16", true),
        ("i32", true), ("u32", true), ("i64", true), ("u64", true),
        ("f16", true), ("f32", true), ("f64", true),
        ("char", true), ("bool", true), ("string", false), ("obj", false)
    ];

    private static readonly HashSet<string> DeclarationKeywords = new(StringComparer.Ordinal)
    {
        "func", "class", "struct", "interface", "mixin", "enum", "union", "delegate"
    };

    private sealed record Context(
        string Name,
        string? Qualifier,
        bool StaticQualifier,
        bool IncludeMixin,
        bool PreferCall,
        int ArgumentIndex);

    private sealed record Candidate(
        string Label,
        CompletionItemKind Kind,
        string Detail,
        bool IsValueType,
        bool IsEnum,
        bool IsInterface,
        bool IsAbstract,
        bool IsUnmanaged,
        bool HasParameterlessConstructor,
        ClassDeclaration? SourceDeclaration,
        Type? ClrType);

    private abstract record ConstraintTarget;
    private sealed record SourceTarget(IReadOnlyList<string> TypeParameters,
        IReadOnlyList<GenericConstraintClause> Clauses, int ArgumentIndex) : ConstraintTarget;
    private sealed record ReflectionTarget(Type Parameter) : ConstraintTarget;

    public static bool IsGenericArgumentList(string text, int offset) => TryGetContext(text, offset, out _);

    public static IEnumerable<CompletionItem> GetItems(CompilationUnit? current, IEnumerable<CompilationUnit> units,
        string text, int offset, IEnumerable<string> assemblies)
    {
        if (!TryGetContext(text, offset, out var context))
            return [];

        var allUnits = OrderUnits(current, units);
        var currentUnit = current ?? allUnits.FirstOrDefault();
        var allAssemblies = assemblies.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var target = FindConstraintTarget(context, allUnits, allAssemblies);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var items = new List<CompletionItem>();

        foreach (var candidate in Candidates(currentUnit, allUnits, allAssemblies))
        {
            if (!seen.Add(candidate.Label))
                continue;

            if (target is not null && !Satisfies(candidate, target, allUnits))
                continue;

            items.Add(new CompletionItem
            {
                Label = candidate.Label,
                Kind = candidate.Kind,
                Detail = candidate.Detail
            });
        }

        return items.OrderBy(item => item.Label, StringComparer.OrdinalIgnoreCase);
    }

    private static List<CompilationUnit> OrderUnits(CompilationUnit? current, IEnumerable<CompilationUnit> units)
    {
        var all = units.Distinct().ToList();
        if (current is not null)
        {
            all.Remove(current);
            all.Insert(0, current);
        }

        return all;
    }

    private static bool TryGetContext(string text, int offset, out Context context)
    {
        context = null!;
        var caret = Math.Clamp(offset, 0, text.Length);

        // Find the unmatched `<` before the caret. A `<` only starts a generic argument list when the name touches
        // it, which keeps `if (a < b)` from looking like a generic argument list.
        var depth = 0;
        var open = -1;
        for (var i = caret - 1; i >= 0; i--)
        {
            var c = text[i];
            if (c == '>')
            {
                depth++;
                continue;
            }

            if (c == '<')
            {
                if (depth == 0)
                {
                    open = i;
                    break;
                }

                depth--;
                continue;
            }

            if (depth == 0 && c is ';' or '{' or '}')
                return false;
        }

        if (open <= 0 || !IsIdentifierChar(text[open - 1]))
            return false;

        // Between the opening `<` and the caret only type-name characters, commas and nested brackets may stand.
        for (var i = open + 1; i < caret; i++)
        {
            if (!IsTypeArgumentChar(text[i]))
                return false;
        }

        // Find the closing `>` to tell a call from a type and to reject a caret that is already past the list.
        depth = 0;
        var close = -1;
        for (var i = open + 1; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '<')
            {
                depth++;
            }
            else if (c == '>')
            {
                if (depth == 0)
                {
                    close = i;
                    break;
                }

                depth--;
            }
            else if (depth == 0 && c is ';' or '{' or '}')
            {
                break;
            }
        }

        if (close >= 0 && caret > close)
            return false;

        var nameStart = open;
        while (nameStart > 0 && IsIdentifierChar(text[nameStart - 1]))
            nameStart--;

        if (nameStart == open)
            return false;

        var name = text[nameStart..open];
        string? qualifier = null;
        var staticQualifier = false;

        if (nameStart >= 2 && text[nameStart - 1] == ':' && text[nameStart - 2] == ':')
        {
            staticQualifier = true;
            qualifier = QualifiedNameBefore(text, nameStart - 2);
        }
        else if (nameStart >= 1 && text[nameStart - 1] == '.')
        {
            qualifier = QualifiedNameBefore(text, nameStart - 1);
        }

        var statementStart = Math.Max(text.LastIndexOfAny(['\n', ';', '{', '}'], Math.Max(nameStart - 1, 0)) + 1, 0);
        var prefix = text[statementStart..nameStart];
        var prefixWords = prefix.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(word => word.TrimEnd(',', ':', '.'))
            .Where(word => word.Length > 0)
            .ToList();
        var includeMixin = prefixWords.Contains("includes", StringComparer.Ordinal);

        // A generic declaration introduces parameter names (`func Foo<T>`, `class Box<T>`), not type arguments.
        // A type used in a signature after `func` (`func use(value: Box<T>)`) is not a declaration header.
        var lastPrefixWord = prefixWords.Count > 0 ? prefixWords[^1] : string.Empty;
        if (!includeMixin && DeclarationKeywords.Contains(lastPrefixWord))
            return false;

        var preferCall = false;
        if (close >= 0)
        {
            var next = close + 1;
            while (next < text.Length && char.IsWhiteSpace(text[next]))
                next++;

            preferCall = next < text.Length && text[next] == '(';
        }

        var argumentIndex = ArgumentIndexAt(text, open, caret);
        context = new Context(name, qualifier, staticQualifier, includeMixin, preferCall, argumentIndex);
        return true;
    }

    private static int ArgumentIndexAt(string text, int open, int caret)
    {
        var index = 0;
        var angles = 0;
        var squares = 0;
        var parens = 0;

        for (var i = open + 1; i < caret; i++)
        {
            switch (text[i])
            {
                case '<':
                    angles++;
                    break;
                case '>':
                    if (angles > 0) angles--;
                    break;
                case '[':
                    squares++;
                    break;
                case ']':
                    if (squares > 0) squares--;
                    break;
                case '(':
                    parens++;
                    break;
                case ')':
                    if (parens > 0) parens--;
                    break;
                case ',' when angles == 0 && squares == 0 && parens == 0:
                    index++;
                    break;
            }
        }

        return index;
    }

    private static string? QualifiedNameBefore(string text, int endExclusive)
    {
        var start = endExclusive;
        while (start > 0)
        {
            var tokenEnd = start;
            while (start > 0 && IsIdentifierChar(text[start - 1]))
                start--;

            if (start == tokenEnd)
                break;

            if (start > 0 && text[start - 1] == '.')
            {
                start--;
                continue;
            }

            break;
        }

        var name = text[start..endExclusive].Trim();
        return name.Length == 0 ? null : name;
    }

    private static bool IsIdentifierChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    private static bool IsTypeArgumentChar(char c) =>
        IsIdentifierChar(c) || c is '.' or ',' or ' ' or '\t' or '\r' or '\n' or '<' or '>' or '[' or ']' or '?';

    private static ConstraintTarget? FindConstraintTarget(Context context, IReadOnlyList<CompilationUnit> units,
        IReadOnlyList<string> assemblies)
    {
        if (context.IncludeMixin)
        {
            return FindSourceMixin(context, units) is { } mixin && mixin.TypeParameters.Count > context.ArgumentIndex
                ? new SourceTarget(mixin.TypeParameters, [], context.ArgumentIndex)
                : null;
        }

        if (context.PreferCall)
        {
            if (FindSourceFunction(context, units) is { } function
                && function.Signature.TypeParameters.Count > context.ArgumentIndex)
            {
                return new SourceTarget(function.Signature.TypeParameters, function.Signature.GenericConstraints,
                    context.ArgumentIndex);
            }

            if (FindLibraryMethod(context, assemblies) is { } method)
                return new ReflectionTarget(method.GetGenericArguments()[context.ArgumentIndex]);

            return null;
        }

        if (FindSourceType(context, units) is { } type && type.TypeParameters.Count > context.ArgumentIndex)
        {
            return new SourceTarget(type.TypeParameters, type.GenericConstraints, context.ArgumentIndex);
        }

        if (FindLibraryType(context, assemblies) is { } libraryType
            && libraryType.GetGenericArguments().Length > context.ArgumentIndex)
        {
            return new ReflectionTarget(libraryType.GetGenericArguments()[context.ArgumentIndex]);
        }

        // Without a closing `>` the text does not say yet whether it is a call or a type. Try the other forms too.
        if (FindSourceFunction(context, units) is { } fallbackFunction
            && fallbackFunction.Signature.TypeParameters.Count > context.ArgumentIndex)
        {
            return new SourceTarget(fallbackFunction.Signature.TypeParameters,
                fallbackFunction.Signature.GenericConstraints, context.ArgumentIndex);
        }

        if (FindLibraryMethod(context, assemblies) is { } fallbackMethod)
            return new ReflectionTarget(fallbackMethod.GetGenericArguments()[context.ArgumentIndex]);

        return null;
    }

    private static MixinDeclaration? FindSourceMixin(Context context, IReadOnlyList<CompilationUnit> units) =>
        units.SelectMany(unit => unit.Declarations.Children.OfType<MixinDeclaration>())
            .FirstOrDefault(mixin => mixin.Name == context.Name);

    private static FunctionDefinition? FindSourceFunction(Context context, IReadOnlyList<CompilationUnit> units) =>
        units.SelectMany(unit => Descendants(unit.Declarations).OfType<FunctionDefinition>())
            .FirstOrDefault(function => function.Signature.Name.Name == context.Name
                                        && function.Signature.TypeParameters.Count > context.ArgumentIndex);

    private static ClassDeclaration? FindSourceType(Context context, IReadOnlyList<CompilationUnit> units) =>
        units.SelectMany(unit => unit.Declarations.Children.OfType<ClassDeclaration>())
            .FirstOrDefault(type => type.Name == context.Name && type.TypeParameters.Count > context.ArgumentIndex);

    private static Type? FindLibraryType(Context context, IReadOnlyList<string> assemblies)
    {
        var candidates = Socordia.LSP.Utils.LibraryTypesNamed(context.Name, assemblies)
            .Where(type => type.IsGenericTypeDefinition && type.GetGenericArguments().Length > context.ArgumentIndex)
            .ToList();

        if (candidates.Count == 0)
            return null;

        if (!string.IsNullOrEmpty(context.Qualifier))
        {
            var exact = candidates.FirstOrDefault(type => FullNameMatches(type, context.Qualifier));
            if (exact is not null)
                return exact;
        }

        return candidates[0];
    }

    private static MethodInfo? FindLibraryMethod(Context context, IReadOnlyList<string> assemblies)
    {
        if (string.IsNullOrEmpty(context.Qualifier))
            return null;

        var simpleType = SimpleName(context.Qualifier);
        var types = Socordia.LSP.Utils.LibraryTypesNamed(simpleType, assemblies);
        var exact = types.FirstOrDefault(type => FullNameMatches(type, context.Qualifier));
        IEnumerable<Type> candidates = exact is null ? types : [exact];

        foreach (var type in candidates)
        {
            var methods = type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance
                                          | BindingFlags.FlattenHierarchy)
                .Where(method => method.Name == context.Name && method.IsGenericMethodDefinition
                                 && method.GetGenericArguments().Length > context.ArgumentIndex)
                .Where(method => !context.StaticQualifier || method.IsStatic);

            var match = methods.FirstOrDefault();
            if (match is not null)
                return match;
        }

        return null;
    }

    private static bool FullNameMatches(Type type, string? qualifier)
    {
        if (string.IsNullOrEmpty(qualifier))
            return false;

        var fullName = type.FullName ?? type.Name;
        return fullName == qualifier || fullName.StartsWith(qualifier + "`", StringComparison.Ordinal);
    }

    private static IEnumerable<Candidate> Candidates(CompilationUnit? current, IReadOnlyList<CompilationUnit> units,
        IReadOnlyList<string> assemblies)
    {
        foreach (var (name, isValueType) in PrimitiveTypes)
        {
            yield return new Candidate(name, CompletionItemKind.TypeParameter, "primitive", isValueType, false, false,
                false, isValueType, isValueType, null, PrimitiveClrType(name));
        }

        foreach (var candidate in SourceCandidates(units))
            yield return candidate;

        var currentModule = current is null ? null : ModuleNames.Of(current);
        IEnumerable<string> imports = current is null
            ? []
            : ModuleNames.ImportedModules(current, units, assemblies);

        foreach (var type in Socordia.LSP.Utils.KnownLibraryTypes(assemblies))
        {
            if (type.IsNested || type.IsGenericTypeDefinition)
                continue;

            if (!string.IsNullOrEmpty(type.Namespace) && type.Namespace != currentModule
                && !imports.Contains(type.Namespace))
            {
                continue;
            }

            var kind = type.IsInterface ? CompletionItemKind.Interface
                : type.IsEnum ? CompletionItemKind.Enum
                : type.IsValueType ? CompletionItemKind.Struct
                : CompletionItemKind.Class;
            var isValueType = type.IsValueType;
            var isInterface = type.IsInterface;
            var isAbstract = type.IsAbstract;
            var hasParameterless = isValueType
                                   || (!isAbstract && type.GetConstructor(Type.EmptyTypes) is not null);

            yield return new Candidate(type.Name.Split('`')[0], kind, type.Namespace ?? "library", isValueType,
                type.IsEnum, isInterface, isAbstract, isValueType && IsUnmanagedClr(type), hasParameterless, null, type);
        }
    }

    private static IEnumerable<Candidate> SourceCandidates(IReadOnlyList<CompilationUnit> units)
    {
        foreach (var unit in units)
        {
            foreach (var declaration in unit.Declarations.Children)
            {
                switch (declaration)
                {
                    case InterfaceDeclaration interfaceDeclaration when interfaceDeclaration.TypeParameters.Count == 0:
                        yield return new Candidate(interfaceDeclaration.Name, CompletionItemKind.Interface, "interface",
                            false, false, true, true, false, false, interfaceDeclaration, null);
                        break;

                    case StructDeclaration structDeclaration when structDeclaration.TypeParameters.Count == 0:
                        yield return new Candidate(structDeclaration.Name, CompletionItemKind.Struct, "struct", true,
                            false, false, false, IsUnmanagedSource(structDeclaration, units, []), true, structDeclaration,
                            null);
                        break;

                    case ClassDeclaration classDeclaration when classDeclaration.TypeParameters.Count == 0:
                        var hasParameterless = !classDeclaration.HasModifier(Modifier.Abstract)
                                               && CanBeConstructedParameterless(classDeclaration, units, []);
                        yield return new Candidate(classDeclaration.Name, CompletionItemKind.Class, "class", false, false,
                            false, classDeclaration.HasModifier(Modifier.Abstract), false, hasParameterless, classDeclaration,
                            null);
                        break;

                    case EnumDeclaration enumDeclaration:
                        yield return new Candidate(enumDeclaration.Name, CompletionItemKind.Enum, "enum", true, true,
                            false, false, true, true, null, null);
                        break;

                    case UnionDeclaration unionDeclaration:
                        yield return new Candidate(unionDeclaration.Name, CompletionItemKind.Struct, "union", true,
                            false, false, false, true, true, null, null);
                        break;
                }
            }
        }
    }

    private static bool CanBeConstructedParameterless(ClassDeclaration type, IReadOnlyList<CompilationUnit> units,
        HashSet<string> visited)
    {
        if (type is InterfaceDeclaration)
            return false;

        if (type is StructDeclaration)
            return true;

        if (!visited.Add(type.Name))
            return true;

        var constructors = type.Children.OfType<ConstructorDefinition>().Concat(
            units.SelectMany(unit => unit.Declarations.Children.OfType<ImplementationDeclaration>())
                .Where(implementation => SimpleName(implementation.Target.ToString()) == type.Name)
                .SelectMany(implementation => implementation.Members.OfType<ConstructorDefinition>()))
            .ToList();

        if (constructors.Count > 0)
        {
            visited.Remove(type.Name);
            return constructors.Any(constructor => !constructor.Signature.Parameters.Any());
        }

        if (type.PrimaryParameters.Count > 0
            || type.Children.OfType<VariableStatement>().Any(field => !field.HasModifier(Modifier.Static)))
        {
            visited.Remove(type.Name);
            return false;
        }

        var baseDeclaration = BaseClassOf(type, units);
        var result = baseDeclaration is null || CanBeConstructedParameterless(baseDeclaration, units, visited);
        visited.Remove(type.Name);
        return result;
    }

    private static ClassDeclaration? BaseClassOf(ClassDeclaration type, IReadOnlyList<CompilationUnit> units)
    {
        IEnumerable<TypeName> candidates = type.Implementations;
        if (type.BaseType is not null)
            candidates = candidates.Prepend(type.BaseType);

        foreach (var candidate in candidates)
        {
            var name = SimpleName(candidate.ToString());
            var declaration = units.SelectMany(unit => unit.Declarations.Children.OfType<ClassDeclaration>())
                .FirstOrDefault(declaration => declaration.Name == name);
            if (declaration is not null && declaration is not InterfaceDeclaration)
                return declaration;
        }

        return null;
    }

    private static bool IsUnmanagedSource(ClassDeclaration type, IReadOnlyList<CompilationUnit> units,
        HashSet<string> visited)
    {
        if (!visited.Add(type.Name))
            return true;

        if (type.PrimaryParameters.Any(parameter => !IsUnmanagedSourceType(parameter.Type, units, visited)))
            return false;

        return type.Children.OfType<VariableStatement>()
            .Where(field => !field.HasModifier(Modifier.Static))
            .All(field => IsUnmanagedSourceType(field.Type, units, visited));
    }

    private static bool IsUnmanagedSourceType(AstNode? typeNode, IReadOnlyList<CompilationUnit> units,
        HashSet<string> visited)
    {
        if (typeNode is null)
            return true;

        var name = SimpleName(typeNode.ToString());
        if (name is "string" or "obj" or "String" or "Object" or "none")
            return false;

        if (PrimitiveTypes.Any(primitive => primitive.Name == name))
            return PrimitiveTypes.First(primitive => primitive.Name == name).IsValueType;

        foreach (var declaration in units.SelectMany(unit => unit.Declarations.Children))
        {
            switch (declaration)
            {
                case EnumDeclaration enumDeclaration when enumDeclaration.Name == name:
                    return true;
                case StructDeclaration structDeclaration when structDeclaration.Name == name:
                    return IsUnmanagedSource(structDeclaration, units, visited);
                case UnionDeclaration unionDeclaration when unionDeclaration.Name == name:
                    return true;
                case ClassDeclaration classDeclaration when classDeclaration.Name == name
                                                            && classDeclaration is not InterfaceDeclaration:
                    return false;
            }
        }

        return false;
    }

    private static bool IsUnmanagedClr(Type type, HashSet<Type>? visited = null)
    {
        visited ??= [];
        if (!type.IsValueType)
            return false;

        if (type.IsPrimitive || type.IsEnum)
            return true;

        if (type.IsGenericParameter)
            return false;

        if (!visited.Add(type))
            return true;

        try
        {
            return type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .All(field => IsUnmanagedClr(field.FieldType, visited));
        }
        finally
        {
            visited.Remove(type);
        }
    }

    private static bool Satisfies(Candidate candidate, ConstraintTarget target, IReadOnlyList<CompilationUnit> units)
    {
        return target switch
        {
            SourceTarget source => SatisfiesSourceParameter(candidate, source,
                source.TypeParameters[source.ArgumentIndex], units, []),
            ReflectionTarget reflection => SatisfiesReflectionParameter(candidate, reflection.Parameter, units, []),
            _ => true
        };
    }

    private static bool SatisfiesSourceParameter(Candidate candidate, SourceTarget target, string parameterName,
        IReadOnlyList<CompilationUnit> units, HashSet<string> visited)
    {
        if (!visited.Add(parameterName))
            return true;

        var clause = target.Clauses.FirstOrDefault(clause => clause.Parameter == parameterName);
        if (clause is not null)
        {
            foreach (var constraint in clause.Constraints)
            {
                if (!SatisfiesSourceConstraint(candidate, constraint, target, units, visited))
                    return false;
            }
        }

        visited.Remove(parameterName);
        return true;
    }

    private static bool SatisfiesSourceConstraint(Candidate candidate, GenericConstraint constraint,
        SourceTarget target, IReadOnlyList<CompilationUnit> units, HashSet<string> visited)
    {
        switch (constraint.Kind)
        {
            case GenericConstraintKind.Class:
                return !candidate.IsValueType;
            case GenericConstraintKind.Struct:
                return candidate.IsValueType;
            case GenericConstraintKind.Unmanaged:
                return candidate.IsValueType && candidate.IsUnmanaged;
            case GenericConstraintKind.New:
                return candidate.HasParameterlessConstructor;
            case GenericConstraintKind.NotNull:
            case GenericConstraintKind.Default:
                return true;
            case GenericConstraintKind.Type when constraint.Type is not null:
                var simple = SimpleName(constraint.Type.ToString());
                if (target.TypeParameters.Contains(simple))
                    return SatisfiesSourceParameter(candidate, target, simple, units, visited);

                return SatisfiesConstraintType(candidate, simple, units);
            default:
                return true;
        }
    }

    private static bool SatisfiesConstraintType(Candidate candidate, string simpleName,
        IReadOnlyList<CompilationUnit> units)
    {
        if (simpleName is "obj" or "object" or "Object")
            return true;

        return CandidateTypeNames(candidate, units).Contains(simpleName);
    }

    private static bool SatisfiesReflectionParameter(Candidate candidate, Type parameter,
        IReadOnlyList<CompilationUnit> units, HashSet<Type> visited)
    {
        if (!visited.Add(parameter))
            return true;

        var attributes = parameter.GenericParameterAttributes;
        if (attributes.HasFlag(GenericParameterAttributes.ReferenceTypeConstraint) && candidate.IsValueType)
            return false;

        if (attributes.HasFlag(GenericParameterAttributes.NotNullableValueTypeConstraint) && !candidate.IsValueType)
            return false;

        if (attributes.HasFlag(GenericParameterAttributes.DefaultConstructorConstraint)
            && !candidate.HasParameterlessConstructor)
        {
            return false;
        }

        foreach (var constraint in parameter.GetGenericParameterConstraints())
        {
            if (constraint.IsGenericParameter)
            {
                if (!SatisfiesReflectionParameter(candidate, constraint, units, visited))
                    return false;
            }
            else if (!SatisfiesReflectionConstraint(candidate, constraint, units))
            {
                return false;
            }
        }

        visited.Remove(parameter);
        return true;
    }

    private static bool SatisfiesReflectionConstraint(Candidate candidate, Type constraint,
        IReadOnlyList<CompilationUnit> units)
    {
        if (candidate.ClrType is null)
            return CandidateTypeNames(candidate, units).Contains(StripArity(constraint.Name));

        if (constraint.IsGenericType)
        {
            var definition = constraint.GetGenericTypeDefinition();
            return EnumerateClrTypes(candidate.ClrType)
                .Any(type => type == definition
                             || (type.IsGenericType && type.GetGenericTypeDefinition() == definition));
        }

        return constraint.IsAssignableFrom(candidate.ClrType)
               || CandidateTypeNames(candidate, units).Contains(StripArity(constraint.Name));
    }

    private static HashSet<string> CandidateTypeNames(Candidate candidate, IReadOnlyList<CompilationUnit> units)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);

        if (candidate.SourceDeclaration is not null)
            AddSourceTypeNames(candidate.SourceDeclaration, units, names, []);

        if (candidate.ClrType is not null)
        {
            foreach (var type in EnumerateClrTypes(candidate.ClrType))
                names.Add(StripArity(type.Name));
        }

        if (candidate.IsValueType)
            names.Add("ValueType");

        return names;
    }

    private static void AddSourceTypeNames(ClassDeclaration type, IReadOnlyList<CompilationUnit> units,
        HashSet<string> names, HashSet<string> visited)
    {
        if (!visited.Add(type.Name))
            return;

        names.Add(type.Name);

        foreach (var implementation in type.Implementations)
        {
            var name = SimpleName(implementation.ToString());
            if (name.Length == 0)
                continue;

            names.Add(name);
            var next = units.SelectMany(unit => unit.Declarations.Children.OfType<ClassDeclaration>())
                .FirstOrDefault(candidate => candidate.Name == name);
            if (next is not null)
                AddSourceTypeNames(next, units, names, visited);
        }

        if (type.BaseType is not null)
        {
            var name = SimpleName(type.BaseType.ToString());
            if (name.Length > 0)
            {
                names.Add(name);
                var next = units.SelectMany(unit => unit.Declarations.Children.OfType<ClassDeclaration>())
                    .FirstOrDefault(candidate => candidate.Name == name);
                if (next is not null)
                    AddSourceTypeNames(next, units, names, visited);
            }
        }
    }

    private static IEnumerable<Type> EnumerateClrTypes(Type type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            yield return current;
            foreach (var @interface in current.GetInterfaces())
                yield return @interface;
        }
    }

    private static Type? PrimitiveClrType(string name) => name switch
    {
        "i8" => typeof(sbyte),
        "u8" => typeof(byte),
        "i16" => typeof(short),
        "u16" => typeof(ushort),
        "i32" => typeof(int),
        "u32" => typeof(uint),
        "i64" => typeof(long),
        "u64" => typeof(ulong),
        "f16" => typeof(Half),
        "f32" => typeof(float),
        "f64" => typeof(double),
        "char" => typeof(char),
        "bool" => typeof(bool),
        "string" => typeof(string),
        "obj" => typeof(object),
        _ => null
    };

    private static string SimpleName(string? typeName)
    {
        if (string.IsNullOrWhiteSpace(typeName))
            return string.Empty;

        var name = typeName.Trim();
        var angle = name.IndexOf('<');
        if (angle >= 0)
            name = name[..angle];
        var colon = name.LastIndexOf("::", StringComparison.Ordinal);
        if (colon >= 0)
            name = name[(colon + 2)..];
        var dot = name.LastIndexOf('.');
        if (dot >= 0)
            name = name[(dot + 1)..];
        return name.Trim();
    }

    private static string StripArity(string name)
    {
        var tick = name.IndexOf('`');
        return tick >= 0 ? name[..tick] : name;
    }

    private static IEnumerable<AstNode> Descendants(AstNode node)
    {
        foreach (var child in node.Children)
        {
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }
}

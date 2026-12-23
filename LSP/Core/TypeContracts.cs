using System.Reflection;
using System.Text.RegularExpressions;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.TypeNames;
using Socordia.LSP.Analysis;
using Socordia.Semantics.Types;

namespace Socordia.LSP.Core;

// Resolves the contracts of interfaces and base classes for the analyzer: source declarations from the open documents,
// then the types of the referenced assemblies.
public sealed class WorkspaceTypeContracts : ITypeContractProvider
{
    private readonly IReadOnlyList<CompilationUnit> _units;
    private readonly IReadOnlyList<string> _assemblies;

    public WorkspaceTypeContracts(IEnumerable<CompilationUnit> units, IEnumerable<string> assemblies)
    {
        _units = units.ToList();
        _assemblies = assemblies.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public TypeContract? Resolve(TypeName typeName, CompilationUnit context) =>
        SourceContracts.Resolve(typeName, context, _units) ?? ClrContracts.Resolve(typeName, _assemblies);
}

internal static class ClrContracts
{
    public static TypeContract? Resolve(TypeName typeName, IReadOnlyList<string> assemblies)
    {
        var simple = TypeNameText.SimpleNameOrText(typeName);
        var writtenArgs = TypeNameText.GenericArguments(typeName).Select(argument => argument.ToString()).ToList();
        var @namespace = TypeNameText.NamespaceOf(typeName);

        var candidates = Utils.LibraryTypesNamed(simple, assemblies)
            .Where(type => @namespace is null || string.Equals(type.Namespace, @namespace, StringComparison.Ordinal))
            .ToList();
        var type = candidates.FirstOrDefault(candidate => Arity(candidate) == writtenArgs.Count);
        if (type is null)
            return null;

        return FromType(type, writtenArgs);
    }

    private static int Arity(Type type) =>
        type.IsGenericType ? type.GetGenericArguments().Length : 0;

    private static TypeContract FromType(Type type, IReadOnlyList<string> writtenArgs)
    {
        if (type.IsEnum)
        {
            var values = type.GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(field => field.Name != "value__")
                .Select(field => field.Name)
                .ToList();
            return new TypeContract(type.Name, ContractKind.Enum, [], values);
        }

        if (UnionCases(type) is { } unionCases)
            return new TypeContract(type.Name, ContractKind.Union, [], unionCases);

        var kind = type.IsInterface ? ContractKind.Interface
            : type.IsValueType ? ContractKind.Struct
            : type.IsClass ? ContractKind.Class
            : ContractKind.Other;

        var members = new List<ContractMember>();
        if (kind == ContractKind.Interface)
        {
            CollectInterface(type, GenericMap(type, writtenArgs), members, new HashSet<Type>());
        }
        else if (kind == ContractKind.Class && type.FullName != "System.Object")
        {
            var map = GenericMap(type, writtenArgs);
            for (var current = type; current is not null && current != typeof(object); current = current.BaseType)
            {
                foreach (var method in current.GetMethods(
                             BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance
                             | BindingFlags.DeclaredOnly))
                {
                    if (method.IsConstructor || method.IsSpecialName || method.IsStatic || method.IsGenericMethodDefinition)
                        continue;

                    if (!(method.IsAbstract || method.IsVirtual) || method.IsFinal || method.IsPrivate)
                        continue;

                    members.Add(FromMethod(method, map, AccessOf(method)));
                }
            }
        }

        return new TypeContract(type.Name, kind, ContractSignature.Distinct(members));
    }

    private static IReadOnlyList<string>? UnionCases(Type type)
    {
        if (!type.IsValueType)
            return null;

        var hasUnionAttribute = type.GetCustomAttributesData()
            .Any(attribute => attribute.AttributeType.FullName == "System.Runtime.CompilerServices.UnionAttribute");
        if (!hasUnionAttribute)
            return null;

        var cases = type.GetConstructors(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(constructor => constructor.GetParameters())
            .Where(parameters => parameters.Length == 1)
            .Select(parameters => Regex.Replace(parameters[0].ParameterType.Name, @"`\d+", string.Empty))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        return cases.Count > 0 ? cases : null;
    }

    private static Dictionary<string, string> GenericMap(Type type, IReadOnlyList<string> writtenArgs)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!type.IsGenericType)
            return map;

        var parameters = type.GetGenericTypeDefinition().GetGenericArguments();
        for (var index = 0; index < Math.Min(parameters.Length, writtenArgs.Count); index++)
            map[parameters[index].Name] = writtenArgs[index];

        return map;
    }

    private static void CollectInterface(Type iface, Dictionary<string, string> outerMap,
        List<ContractMember> members, HashSet<Type> visited)
    {
        if (!visited.Add(iface))
            return;

        var map = new Dictionary<string, string>(outerMap, StringComparer.Ordinal);
        if (iface.IsGenericType)
        {
            var parameters = iface.GetGenericTypeDefinition().GetGenericArguments();
            var arguments = iface.GetGenericArguments();
            for (var index = 0; index < Math.Min(parameters.Length, arguments.Length); index++)
                map[parameters[index].Name] = ClrTypeText(arguments[index], outerMap);
        }

        foreach (var method in iface.GetMethods(
                     BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            if (method.IsStatic || method.IsSpecialName || method.IsGenericMethodDefinition)
                continue;

            members.Add(FromMethod(method, map, "public"));
        }

        foreach (var inherited in iface.GetInterfaces())
            CollectInterface(inherited, map, members, visited);
    }

    private static ContractMember FromMethod(MethodInfo method, Dictionary<string, string> map, string access)
    {
        var parameters = new List<ContractParameter>();
        var index = 0;
        foreach (var parameter in method.GetParameters())
        {
            var parameterType = parameter.ParameterType.IsByRef
                ? parameter.ParameterType.GetElementType()!
                : parameter.ParameterType;
            var isParams = parameter.GetCustomAttributes(typeof(ParamArrayAttribute), false).Length > 0;
            parameters.Add(new ContractParameter(parameter.Name ?? $"arg{index}",
                ClrTypeText(parameterType, map), parameter.IsOut, isParams));
            index++;
        }

        return new ContractMember(method.Name, parameters, ClrTypeText(method.ReturnType, map),
            method.IsAbstract, method.IsVirtual && !method.IsAbstract, method.IsStatic, access);
    }

    private static string AccessOf(MethodInfo method)
    {
        if (method.IsPublic)
            return "public";

        if (method.IsFamily || method.IsFamilyOrAssembly)
            return "protected";

        if (method.IsAssembly || method.IsFamilyAndAssembly)
            return "internal";

        return "public";
    }

    private static string ClrTypeText(Type type, Dictionary<string, string> map)
    {
        if (type.IsGenericParameter)
            return map.TryGetValue(type.Name, out var replacement) ? replacement : type.Name;

        if (type.IsByRef)
            return ClrTypeText(type.GetElementType()!, map);

        if (type.IsArray)
            return ClrTypeText(type.GetElementType()!, map) + "[" + new string(',', type.GetArrayRank() - 1) + "]";

        if (PrimitiveTypeNames.TryGetName(type, out var primitive))
            return primitive;

        if (type.IsGenericType)
        {
            var definition = type.GetGenericTypeDefinition();
            var arguments = string.Join(", ", type.GetGenericArguments().Select(argument => ClrTypeText(argument, map)));
            return $"{WithoutArity(definition)}<{arguments}>";
        }

        return WithoutArity(type);
    }

    private static string WithoutArity(Type type)
    {
        var full = (type.FullName ?? type.Name).Replace('+', '.');
        return Regex.Replace(full, @"`\d+", string.Empty);
    }
}

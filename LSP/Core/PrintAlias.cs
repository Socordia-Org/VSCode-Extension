using System.Reflection;

namespace Socordia.LSP.Core;

// `print` and `println` are aliases the compiler resolves to `System.Console::Write` and `System.Console::WriteLine`.
// The editor offers the aliases with the signatures of the methods they stand for.
public static class PrintAlias
{
    private static readonly (string Alias, Type Target, string Method)[] Aliases =
    [
        ("print", typeof(Console), "Write"),
        ("println", typeof(Console), "WriteLine")
    ];

    private static readonly Lazy<IReadOnlyDictionary<string, IReadOnlyList<FunctionSignature>>> Signatures = new(() =>
        Aliases.ToDictionary(
            alias => alias.Alias,
            alias => (IReadOnlyList<FunctionSignature>)alias.Target
                .GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(method => method.Name == alias.Method && !method.IsSpecialName &&
                                 !method.IsGenericMethodDefinition)
                .Select(method => FunctionCatalog.FromMethod(method, alias.Alias, alias.Target.FullName))
                .OrderBy(signature => signature.ParameterCount)
                .DistinctBy(signature => signature.Detail)
                .ToList(),
            StringComparer.Ordinal));

    public static bool IsAlias(string name) => Signatures.Value.ContainsKey(name);

    public static IReadOnlyList<FunctionSignature> SignaturesOf(string name) =>
        Signatures.Value.TryGetValue(name, out var signatures) ? signatures : [];

    public static IEnumerable<FunctionSignature> All() => Signatures.Value.Values.SelectMany(signatures => signatures);
}

using System.Text.RegularExpressions;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.CodeAnalysis.AST.TypeNames;

namespace Socordia.LSP.Core;

// `receiver.` offers the members of the receiver's type: its fields and its functions, including the ones an
// implement block adds to it. The receiver's type is read from the declaration that binds it.
public static partial class MemberCompletion
{
    [GeneratedRegex(@"([A-Za-z_][A-Za-z0-9_]*)\.([A-Za-z0-9_]*)$")]
    private static partial Regex MemberAccess();

    public static bool TryGetReceiver(string text, int offset, out string receiver)
    {
        receiver = string.Empty;

        var before = text[..Math.Clamp(offset, 0, text.Length)];
        var match = MemberAccess().Match(before);

        if (!match.Success)
            return false;

        receiver = match.Groups[1].Value;
        return true;
    }

    public static IEnumerable<CompletionItem> GetItems(string receiver, IReadOnlyList<AstNode> matchings,
        IEnumerable<CompilationUnit> units, CompilationUnit current, int offset)
    {
        var typeName = TypeNameOf(receiver, matchings, current, offset);

        if (typeName is null)
            return [];

        var type = FindType(units, typeName);

        if (type is null)
            return [];

        var fields = type.Children
            .OfType<VariableStatement>()
            .Select(field => new CompletionItem
            {
                Label = field.Name,
                Kind = CompletionItemKind.Field,
                Detail = "field"
            });

        var functions = FunctionsOf(type, units, typeName)
            .Where(function => function is not ConstructorDefinition and not DestructorDefinition and not FinalizerDefinition)
            .Select(function => new CompletionItem
            {
                Label = function.Signature.Name.Name,
                Kind = CompletionItemKind.Method,
                Detail = "method"
            });

        return fields.Concat(functions).DistinctBy(item => item.Label);
    }

    // The type the receiver is declared with, from the innermost binding: parameter, local, then field.
    private static string? TypeNameOf(string receiver, IReadOnlyList<AstNode> matchings, CompilationUnit current,
        int offset)
    {
        for (var i = matchings.Count - 1; i >= 0; i--)
        {
            switch (matchings[i])
            {
                case FunctionDefinition function:
                    var parameter = function.Signature.Parameters.FirstOrDefault(p => p.Name == receiver);
                    if (parameter is not null)
                        return SimpleName(parameter.Type);

                    // Blocks carry no span, so locals are searched in the enclosing function's body.
                    var local = LocalOf(function, receiver, offset);
                    if (local is not null)
                        return SimpleName(local.Type);
                    break;

                case ClassDeclaration type:
                    var field = type.Children.OfType<VariableStatement>().FirstOrDefault(v => v.Name == receiver);
                    if (field is not null)
                        return SimpleName(field.Type);
                    break;
            }
        }

        return null;
    }

    // The last local with that name that is declared before the cursor, so a later shadowing does not apply.
    private static VariableStatement? LocalOf(FunctionDefinition function, string receiver, int offset)
    {
        return DeclaredLocals((AstNode?)function.Body ?? function)
            .Where(local => local.Name == receiver && (local.Span is not { } span || span.Start <= offset))
            .LastOrDefault();
    }

    private static IEnumerable<VariableStatement> DeclaredLocals(AstNode node)
    {
        foreach (var child in node.Children)
        {
            if (child is null)
                continue;

            if (child is VariableStatement local)
                yield return local;

            foreach (var nested in DeclaredLocals(child))
                yield return nested;
        }
    }

    // `unit mA` and `Lib.Box` both name the last part for the lookup, which is the type name itself.
    private static string? SimpleName(TypeName? type) => type switch
    {
        UnitTypeName unit => unit.Unit.Name,
        SimpleTypeName simple => simple.Name,
        QualifiedTypeName qualified => qualified.Type.ToString(),
        null => null,
        _ => type.ToString()
    };

    private static ClassDeclaration? FindType(IEnumerable<CompilationUnit> units, string name)
    {
        return units
            .SelectMany(unit => unit.Declarations.Children.OfType<ClassDeclaration>())
            .FirstOrDefault(type => type.Name == name);
    }

    // The functions of the type are its members plus the members an implement block adds to it.
    private static IEnumerable<FunctionDefinition> FunctionsOf(ClassDeclaration type, IEnumerable<CompilationUnit> units,
        string typeName)
    {
        var declared = type.Children.OfType<FunctionDefinition>();

        var implemented = units
            .SelectMany(unit => unit.Declarations.Children.OfType<ImplementationDeclaration>())
            .Where(implementation => implementation.Target.ToString() == typeName)
            .SelectMany(implementation => implementation.Members.OfType<FunctionDefinition>());

        return declared.Concat(implemented);
    }
}

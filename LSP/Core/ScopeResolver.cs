using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.AST.Expressions;
using Socordia.CodeAnalysis.AST.Patterns;
using Socordia.CodeAnalysis.AST.Statements;
using Socordia.CodeAnalysis.AST.Statements.Loops;

namespace Socordia.LSP.Core;

public static class ScopeResolver
{
    // Finds the declaration a name refers to at the given offset. Local scopes win over outer ones,
    // so a parameter or let binding shadows a top-level declaration with the same name.
    public static AstNode? Resolve(RootBlock root, AstNode? cursorNode, string name)
    {
        if (cursorNode is Identifier self && self.Name == name && PatternScopes.DeclaringPatternOf(self) is not null)
            return self;

        // The root block has no parent, and asking for it throws, so the walk stops at the last node with one.
        for (var node = cursorNode; node is not null; node = node.HasParent ? node.Parent : null)
        {
            var found = node switch
            {
                FunctionDefinition function => FromSignature(function.Signature, name),
                ClassDeclaration type => FromType(type, name),
                ForStatement loop => loop.VarExpr is Identifier variable && variable.Name == name ? variable : null,
                CatchStatement catchStatement =>
                    catchStatement.ExceptionValueName.Name == name ? catchStatement.ExceptionValueName : null,
                MatchArm arm when !PatternScopes.IsWithin(arm.Pattern, cursorNode) =>
                    PatternScopes.BindingNamed(PatternScopes.Bindings(arm.Pattern), name),
                IfStatement ifStatement when PatternScopes.IsWithin(ifStatement.Body, cursorNode) =>
                    FirstPatternBinding(PatternScopes.PositivePatterns(ifStatement.Condition), name),
                BinaryOperatorExpression { Operator: "&&" or "and" } binary
                    when PatternScopes.IsWithin(binary.Right, cursorNode) && PatternScopes.IsInIfCondition(binary) =>
                    FirstPatternBinding(PatternScopes.PositivePatterns(binary.Left), name),
                Block block => FromBlock(block, cursorNode, name),
                _ => null
            };

            if (found is not null) return found;
        }

        // Top-level declarations are visible throughout the file, regardless of where they are written.
        return root.Children.OfType<Declaration>().FirstOrDefault(declaration => Workspace.NameOf(declaration) == name);
    }

    // Returns the deepest node whose span contains the offset.
    public static AstNode? Innermost(AstNode node, int offset)
    {
        foreach (var child in node.Children)
        {
            var inner = Innermost(child, offset);
            if (inner is not null) return inner;
        }

        return node.Span is { } span && offset >= span.Start && offset <= span.End ? node : null;
    }

    private static AstNode? FromSignature(Signature signature, string name)
    {
        return signature.Parameters.FirstOrDefault(parameter => parameter.Name == name);
    }

    private static Identifier? FirstPatternBinding(IEnumerable<Pattern> patterns, string name)
    {
        return patterns.Select(pattern => PatternScopes.BindingNamed(PatternScopes.Bindings(pattern), name))
            .FirstOrDefault(binding => binding is not null);
    }

    // Fields and methods of the type that contains the cursor are visible by their bare name inside its members.
    private static AstNode? FromType(ClassDeclaration type, string name)
    {
        return type.Children.OfType<Declaration>().FirstOrDefault(declaration => Workspace.NameOf(declaration) == name);
    }

    // Only bindings declared before the cursor are visible, which matches how the language reads top to bottom.
    private static AstNode? FromBlock(Block block, AstNode? cursorNode, string name)
    {
        var cursorStart = cursorNode?.Span?.Start ?? int.MaxValue;

        return block.Children.OfType<Declaration>()
            .Where(declaration => declaration.Span is { } span && span.Start <= cursorStart)
            .Where(declaration => Workspace.NameOf(declaration) == name)
            .LastOrDefault();
    }
}

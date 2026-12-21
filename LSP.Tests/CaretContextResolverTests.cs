using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

public class CaretContextResolverTests
{
    private static CaretContext Resolve(string textWithCaret)
    {
        var normalized = textWithCaret.Replace("\r\n", "\n");
        var offset = normalized.IndexOf('|');
        var text = normalized.Remove(offset, 1);

        var buffers = new BufferManager();
        var matchings = new List<AstNode>();

        // The server drops the tree when parsing throws, so text-only contexts such as an import line still resolve
        // with no buffer.
        CompilationUnit? unit = null;
        try
        {
            unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\main.scs", text);
            Collect(unit.Declarations, offset, matchings);
        }
        catch (Exception)
        {
            // The document has no tree at this point, which the resolver is expected to handle.
        }

        var before = text[..offset];
        var position = new Position(before.Count(c => c == '\n'), offset - before.LastIndexOf('\n') - 1);

        return CaretContextResolver.Resolve(text, offset, position, matchings, unit);
    }

    private static void Collect(AstNode node, int offset, List<AstNode> matchings)
    {
        if (node.Span is { } span && offset >= span.Start && offset <= span.End)
            matchings.Add(node);

        foreach (var child in node.Children)
            Collect(child, offset, matchings);
    }

    // The namespace check needs the assemblies of the project, so the core libraries are passed in as the editor does.
    private static CaretContext ResolveWithAssemblies(string textWithCaret)
    {
        var normalized = textWithCaret.Replace("\r\n", "\n");
        var offset = normalized.IndexOf('|');
        var text = normalized.Remove(offset, 1);

        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\main.scs", text);

        var before = text[..offset];
        var position = new Position(before.Count(c => c == '\n'), offset - before.LastIndexOf('\n') - 1);

        return CaretContextResolver.Resolve(text, offset, position, [], unit,
            [typeof(System.Console).Assembly.Location]);
    }

    [Fact]
    public void DotAfterANamespace_IsNamespaceAccess()
    {
        Assert.Equal(CaretContextKind.NamespaceAccess, ResolveWithAssemblies("let x = System.|").Kind);
    }

    [Fact]
    public void DotAfterAValue_StaysMemberAccess()
    {
        Assert.Equal(CaretContextKind.MemberAccess,
            ResolveWithAssemblies("let text = \"a\";\nlet n = text.|").Kind);
    }

    [Fact]
    public void InsideString_IsNone()
    {
        Assert.Equal(CaretContextKind.None, Resolve("""let x = "|";""").Kind);
    }

    [Fact]
    public void InsideComment_IsNone()
    {
        Assert.Equal(CaretContextKind.None, Resolve("// |").Kind);
    }

    [Fact]
    public void ImportLine_IsImport()
    {
        Assert.Equal(CaretContextKind.Import, Resolve("import |").Kind);
    }

    [Fact]
    public void GenericArgumentList_IsGenericArgument()
    {
        var context = Resolve("""
            class Box<T> { }
            func use(value: Box<|>) -> none { }
            """);

        Assert.Equal(CaretContextKind.GenericArgument, context.Kind);
    }

    [Fact]
    public void MacroCall_IsMacro()
    {
        Assert.Equal(CaretContextKind.Macro, Resolve("func f() -> none { #| }").Kind);
    }

    [Fact]
    public void Annotation_IsAttribute()
    {
        Assert.Equal(CaretContextKind.Attribute, Resolve("@| class C { }").Kind);
    }

    [Fact]
    public void AfterUnitKeyword_IsUnitTypePosition()
    {
        var context = Resolve("""
            unit meter of i32;
            func f(x: unit |) -> none { }
            """);

        Assert.Equal(CaretContextKind.UnitTypePosition, context.Kind);
    }

    [Fact]
    public void IncludesClause_IsMixinReference()
    {
        Assert.Equal(CaretContextKind.MixinReference, Resolve("class C includes | { }").Kind);
    }

    [Fact]
    public void MixinIncludesClause_IsStillMixinReference()
    {
        Assert.Equal(CaretContextKind.MixinReference, Resolve("mixin M includes | { }").Kind);
    }

    // Inside a mixin the template tokens, the target kinds, the requirements and the rule selectors are completed.
    [Fact]
    public void MixinTemplateToken_IsMixinTemplate()
    {
        Assert.Equal(CaretContextKind.MixinTemplate, Resolve("mixin M\n{\n    $|\n}").Kind);
    }

    [Fact]
    public void MixinTargetKinds_IsMixinTemplate()
    {
        Assert.Equal(CaretContextKind.MixinTemplate, Resolve("mixin M for |\n{\n}").Kind);
    }

    [Fact]
    public void MixinRequirements_IsMixinTemplate()
    {
        Assert.Equal(CaretContextKind.MixinTemplate, Resolve("mixin M requires |\n{\n}").Kind);
    }

    [Fact]
    public void MixinBodyRequirements_IsMixinTemplate()
    {
        Assert.Equal(CaretContextKind.MixinTemplate, Resolve("mixin M\n{\n    requires |\n}").Kind);
    }

    // The name of a type is followed by the mixins its `includes` clause can name, before the keyword is written.
    [Fact]
    public void AfterTypeName_IsMixinReference()
    {
        Assert.Equal(CaretContextKind.MixinReference, Resolve("class C |{ }").Kind);
    }

    // A mixin reference may name its type arguments, as in `includes Holds<i32>`.
    [Fact]
    public void IncludesClauseWithTypeArguments_IsMixinReference()
    {
        Assert.Equal(CaretContextKind.MixinReference, Resolve("class C includes Holds<i32>| { }").Kind);
    }

    [Fact]
    public void Receiver_IsMemberAccess()
    {
        Assert.Equal(CaretContextKind.MemberAccess, Resolve("func f() -> none { self.| }").Kind);
    }

    [Fact]
    public void StaticMember_IsStaticMemberAccess()
    {
        Assert.Equal(CaretContextKind.StaticMemberAccess, Resolve("func f() -> none { System.Console::| }").Kind);
    }

    [Fact]
    public void TopLevel_IsRoot()
    {
        Assert.Equal(CaretContextKind.Root, Resolve("|").Kind);
    }

    [Fact]
    public void FunctionBody_IsStatements()
    {
        Assert.Equal(CaretContextKind.Statements, Resolve("func f() -> none { | }").Kind);
    }

    [Fact]
    public void ClassBody_IsMembers()
    {
        Assert.Equal(CaretContextKind.Members, Resolve("class C { | }").Kind);
    }

    [Fact]
    public void EnumBody_IsValue()
    {
        Assert.Equal(CaretContextKind.Value, Resolve("enum E { | }").Kind);
    }
}

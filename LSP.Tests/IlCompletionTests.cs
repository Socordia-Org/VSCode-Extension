using OmniSharp.Extensions.LanguageServer.Protocol;
using Socordia.LSP.Handlers;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// Inside an `il { ... }` block the caret sits on an opcode (line start) or its operand (after the opcode).
public class IlCompletionTests
{
    private static CaretContext Resolve(string textWithCaret)
    {
        var normalized = textWithCaret.Replace("\r\n", "\n");
        var offset = normalized.IndexOf('|');
        var text = normalized.Remove(offset, 1);

        var buffers = new BufferManager();
        var matchings = new List<AstNode>();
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
        {
            matchings.Add(node);
        }

        foreach (var child in node.Children)
        {
            Collect(child, offset, matchings);
        }
    }

    [Fact]
    public void MissingBranchTarget_IsAnEditorDiagnosticOnTheOperand()
    {
        const string text = "func f() { il { br missing } }";
        var unit = new DocumentParser(new BufferManager(), _ => []).Parse(@"C:\project\main.scs", text);
        var message = Assert.Single(DiagnosticsFilter.OfDocument(unit), m => m.Text.Contains("'missing'"));
        Assert.NotNull(message.Range);
    }

    [Fact]
    public async Task Hover_ShowsStackEffectAndOperandKindForDottedOpcode()
    {
        const string text = "func f(a: i32) -> i32 { il { ldarg.s a; ret } }";
        var uri = DocumentUri.FromFileSystemPath(@"C:\project\main.scs");
        var buffers = new BufferManager();
        buffers.AddOrUpdateBuffer(uri, new DocumentParser(buffers, _ => []).Parse(uri.GetFileSystemPath(), text));
        var workspace = new Workspace(buffers);
        var handler = new HoverHandler(buffers, workspace, new SymbolResolver(buffers, workspace));
        var opcode = text.IndexOf("ldarg.s", StringComparison.Ordinal);
        var hover = await handler.Handle(new HoverParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = uri },
            Position = new Position(0, opcode + "ldarg.".Length)
        }, CancellationToken.None);

        Assert.NotNull(hover);
        Assert.Contains("Push1", hover.Contents.MarkupContent!.Value);
        Assert.Contains("Parameter name or index", hover.Contents.MarkupContent.Value);
        Assert.Equal(opcode, hover.Range!.Start.Character);
    }

    [Fact]
    public void CaretAtInstructionStart_IsOpcodeContext()
    {
        var context = Resolve("""
            func f(a: i32) -> i32
            {
                il {
                    |
                    ret
                }
            }
            """);

        Assert.Equal(CaretContextKind.IlOpcode, context.Kind);
    }

    [Fact]
    public void CaretAfterOpcode_IsOperandContext()
    {
        var context = Resolve("""
            func f(a: i32) -> i32
            {
                il {
                    ldarg |
                    ret
                }
            }
            """);

        Assert.Equal(CaretContextKind.IlOperand, context.Kind);
    }

    [Fact]
    public void CaretOutsideBlock_IsNotIlContext()
    {
        var context = Resolve("""
            func f(a: i32) -> i32
            {
                let x: i32 = |
                return x;
            }
            """);

        Assert.NotEqual(CaretContextKind.IlOpcode, context.Kind);
        Assert.NotEqual(CaretContextKind.IlOperand, context.Kind);
    }

    [Theory]
    [InlineData("func f() { il {   conv.u| } }")]
    [InlineData("func f() { il { nop; loop: conv.u| } }")]
    [InlineData("func f() { il { constrained. i32 conv.u| } }")]
    public void PartialDottedOpcode_ReplacesTheWholeMnemonic(string source)
    {
        var offset = source.IndexOf('|');
        var text = source.Remove(offset, 1);
        Assert.Equal(CaretContextKind.IlOpcode, Resolve(source).Kind);

        var item = Assert.Single(IlCompletion.GetItems(text, offset, null, [], []), item => item.Label == "conv.u8");
        var edit = Assert.IsType<TextEdit>(item.TextEdit!.TextEdit);
        Assert.Equal(text.IndexOf("conv.u", StringComparison.Ordinal), edit.Range.Start.Character);
        Assert.Equal(offset, edit.Range.End.Character);
        Assert.Equal("conv.u8", edit.NewText.TrimEnd());
    }

    [Fact]
    public void OperandCompletion_OffersTypesAndInlineLabelsWithoutATree()
    {
        const string typeText = "func f() { il { box ";
        Assert.Contains(IlCompletion.GetItems(typeText, typeText.Length, null, [], []), item => item.Label == "i32");

        const string labelText = "func f() { il { head: nop; br ";
        Assert.Contains(IlCompletion.GetItems(labelText, labelText.Length, null, [], []), item => item.Label == "head");
    }

    [Fact]
    public void MemberOperandCompletion_UsesTheDeclaredType()
    {
        const string source = "func f() { il { call System.Console:: } }";
        var offset = source.IndexOf("::", StringComparison.Ordinal) + 2;
        var unit = new DocumentParser(new BufferManager(), _ => []).Parse(@"C:\project\main.scs", source);
        var assemblies = new[] { typeof(Console).Assembly.Location };
        var model = new Socordia.Semantics.SemanticCompilation([unit], assemblies).GetModel(unit, offset: offset);
        Assert.Contains(IlCompletion.GetItems(source, offset, unit, [unit], assemblies, model),
            item => item.Label == "WriteLine");
    }

    [Theory]
    [InlineData("func trail { ldarg | }")]
    [InlineData("// il {\nfunc f() { ldarg | }")]
    public void OtherCode_IsNotMistakenForAnInlineBlock(string source)
    {
        var offset = source.IndexOf('|');
        Assert.Equal(IlCompletion.Position.None, IlCompletion.At(source.Remove(offset, 1), offset).Kind);
    }

    [Fact]
    public void OpcodeItems_ContainMnemonicsAndPrefixes()
    {
        var labels = IlCompletion.OpcodeItems("").Select(item => item.Label).ToList();

        Assert.Contains("ldarg.0", labels);
        Assert.Contains("conv.u8", labels);
        Assert.Contains("tail.", labels);
    }

    [Fact]
    public void OperandItems_ForLdarg_AreParameters()
    {
        var labels = IlCompletion.OperandItems("ldarg", [], ["a", "b"], ["local"])
            .Select(item => item.Label).ToList();

        Assert.Equal(["a", "b"], labels);
    }

    [Fact]
    public void OperandItems_ForBranch_AreLabels()
    {
        var labels = IlCompletion.OperandItems("brtrue", ["loop", "done"], ["a"], [])
            .Select(item => item.Label).ToList();

        Assert.Equal(["loop", "done"], labels);
    }
}

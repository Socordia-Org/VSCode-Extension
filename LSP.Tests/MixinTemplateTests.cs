using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.LSP.Core;
using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// Template completion and hover work from the text, so they stay available while the declaration does not parse yet.
public class MixinTemplateTests
{
    private const string Path = @"C:\project\main.scs";

    private static (string Text, Position Position) Marked(string textWithCaret)
    {
        var normalized = textWithCaret.Replace("\r\n", "\n");
        var offset = normalized.IndexOf('^');
        Assert.True(offset >= 0, "The text does not contain a caret marker.");

        var text = normalized.Remove(offset, 1);
        var before = text[..offset];
        var position = new Position(before.Count(c => c == '\n'), offset - before.LastIndexOf('\n') - 1);
        return (text, position);
    }

    private static async Task<IReadOnlyList<string>> CompletionLabels(string textWithCaret)
    {
        var (text, position) = Marked(textWithCaret);
        var buffers = new BufferManager();
        var uri = DocumentUri.FromFileSystemPath(Path);
        buffers.SetText(uri, text);
        var workspace = new Workspace(buffers);

        var list = await new CompletionHandler(buffers, workspace).Handle(new CompletionParams
        {
            TextDocument = new TextDocumentIdentifier { Uri = uri },
            Position = position
        }, CancellationToken.None);

        return [.. list.Items.Select(item => item.Label ?? string.Empty)];
    }

    private static async Task<string> HoverAt(string text, string needle)
    {
        var index = text.IndexOf(needle, StringComparison.Ordinal);
        Assert.True(index >= 0, $"The text does not contain '{needle}'.");

        var target = index + 1;
        var before = text[..target];
        var position = new Position(before.Count(c => c == '\n'), target - before.LastIndexOf('\n') - 1);
        var uri = DocumentUri.FromFileSystemPath(Path);
        var buffers = new BufferManager();
        buffers.SetText(uri, text);
        var workspace = new Workspace(buffers);

        var hover = await new HoverHandler(buffers, workspace, new SymbolResolver(buffers, workspace)).Handle(
            new HoverParams
            {
                TextDocument = new TextDocumentIdentifier { Uri = uri },
                Position = position
            }, CancellationToken.None);

        return hover?.Contents?.MarkupContent?.Value ?? string.Empty;
    }

    [Fact]
    public async Task AfterDollar_OffersTemplateTokens()
    {
        var labels = await CompletionLabels("""
            mixin Tag
            {
                $^
            }
            """);

        Assert.Contains("$fields", labels);
        Assert.Contains("$if", labels);
        Assert.Contains("$factory", labels);
        Assert.Contains("$doc", labels);
        Assert.Contains("$pascal", labels);
    }

    [Fact]
    public async Task AfterFor_OffersTargetKinds()
    {
        var labels = await CompletionLabels("""
            public mixin Tag for ^
            {
            }
            """);

        Assert.Contains("class", labels);
        Assert.Contains("struct", labels);
        Assert.Contains("union", labels);
        Assert.Contains("enum", labels);
        Assert.Contains("interface", labels);
    }

    [Fact]
    public async Task InHeaderRequires_OffersRequirementKeywords()
    {
        var labels = await CompletionLabels("""
            public mixin Tag requires ^
            {
            }
            """);

        Assert.Contains("func", labels);
        Assert.Contains("prop", labels);
        Assert.Contains("let", labels);
    }

    [Fact]
    public async Task InBodyRequires_OffersRequirementKeywords()
    {
        var labels = await CompletionLabels("""
            public mixin Tag
            {
                requires ^
            }
            """);

        Assert.Contains("func", labels);
        Assert.Contains("prop", labels);
        Assert.Contains("let", labels);
    }

    [Fact]
    public async Task AfterTransformPipe_OffersTransforms()
    {
        var labels = await CompletionLabels("""
            mixin Tag
            {
                $fields { $name|^ }
            }
            """);

        Assert.Contains("pascal", labels);
        Assert.Contains("gensym", labels);
        Assert.Contains("upper", labels);
    }

    [Fact]
    public async Task InLoopArguments_OffersLoopOptions()
    {
        var labels = await CompletionLabels("""
            mixin Tag
            {
                $fields(where: true, ^) { }
            }
            """);

        Assert.Contains("where:", labels);
        Assert.Contains("order:", labels);
        Assert.Contains("descending:", labels);
        Assert.Contains("separator:", labels);
    }

    [Fact]
    public async Task InRuleSelector_OffersSelectors()
    {
        var labels = await CompletionLabels("""
            mixin Tag
            {
                $rule(text, ^) { }
            }
            """);

        Assert.Contains("?class", labels);
        Assert.Contains("*[]", labels);
        Assert.Contains("*", labels);
    }

    [Fact]
    public async Task InsideString_OffersNoTemplateTokens()
    {
        var labels = await CompletionLabels("""
            mixin Tag
            {
                let text = "$^";
            }
            """);

        Assert.Empty(labels);
    }

    [Fact]
    public async Task DollarOutsideMixin_OffersNoTemplateTokens()
    {
        var labels = await CompletionLabels("let value = $^");

        Assert.Empty(labels);
    }

    [Fact]
    public async Task HoverDollarToken_ShowsDocumentation()
    {
        var hover = await HoverAt("""
            mixin Tag
            {
                $fields { }
            }
            """, "$fields");

        Assert.Contains("Repeats the block once per field", hover);
    }

    [Fact]
    public async Task HoverTransform_ShowsDocumentation()
    {
        var hover = await HoverAt("""
            mixin Tag
            {
                $fields { $name|pascal }
            }
            """, "|pascal");

        Assert.Contains("Converts", hover);
    }

    [Fact]
    public async Task HoverLoopOption_ShowsDocumentation()
    {
        var hover = await HoverAt("""
            mixin Tag
            {
                $fields(where: true) { }
            }
            """, "where:");

        Assert.Contains("Keeps only the members", hover);
    }

    [Fact]
    public async Task HoverRuleSelector_ShowsDocumentation()
    {
        var hover = await HoverAt("""
            mixin Tag
            {
                $rule(text, ?class) { }
            }
            """, "?class");

        Assert.Contains("A class target", hover);
    }

    [Fact]
    public async Task HoverFactoryDirective_ShowsDocumentation()
    {
        var hover = await HoverAt("""
            mixin Tag
            {
                $factory Create(X: i32) { }
            }
            """, "$factory");

        Assert.Contains("Generates a static factory method", hover);
    }

    [Fact]
    public async Task HoverDocDirective_ShowsDocumentation()
    {
        var hover = await HoverAt("""
            mixin Tag
            {
                $doc("<summary>Text</summary>")
            }
            """, "$doc");

        Assert.Contains("Generates a doc comment", hover);
    }

    [Fact]
    public async Task HoverTemplateTokenInComment_IsEmpty()
    {
        var hover = await HoverAt("""
            mixin Tag
            {
                // $fields
            }
            """, "$fields");

        Assert.Equal(string.Empty, hover);
    }

    private const string ScriptedMixin = """
        mixin Paths for class
        {
            $let walk = $quote(type: type) {
                BODY
            };

            implement SELF { $splice(walk, SELF) }
            $fields { LOOP }
        }
        """;

    [Theory]
    [InlineData("$for m in ^")]
    [InlineData("$if !isK^")]
    [InlineData("$if true { } $else if ^")]
    [InlineData("$let found = member(type, count(^")]
    [InlineData("$(^)")]
    [InlineData("$splice(walk, ^)")]
    public async Task InScriptExpression_OffersScriptFunctions(string body)
    {
        var labels = await CompletionLabels(ScriptedMixin.Replace("BODY", body));

        Assert.Contains("members", labels);
        Assert.Contains("isKnownType", labels);
        Assert.Contains("isKind", labels);
        Assert.Contains("baseTypes", labels);
        Assert.Contains("hasMember", labels);
        Assert.Contains("hasMethod", labels);
        Assert.Contains("method", labels);
        Assert.Contains("hasModifier", labels);
        Assert.Contains("memberAccess", labels);
    }

    [Fact]
    public async Task AfterDollarInScriptedMember_OffersScriptItemsOnly()
    {
        var labels = await CompletionLabels(ScriptedMixin.Replace("BODY", "$^"));

        Assert.Contains("$members", labels);
        Assert.Contains("$for", labels);
        Assert.Contains("$splice", labels);
        Assert.DoesNotContain("$fields", labels);
    }

    [Theory]
    [InlineData("BODY", "let value: ^")]
    [InlineData("BODY", "$let x = \"a\"; ^")]
    [InlineData("LOOP", "$if ^")]
    public async Task OutsideScriptExpression_OffersNoScriptFunctions(string slot, string code)
    {
        var labels = await CompletionLabels(ScriptedMixin.Replace(slot, code));

        Assert.DoesNotContain("memberIgnoringCase", labels);
    }
}

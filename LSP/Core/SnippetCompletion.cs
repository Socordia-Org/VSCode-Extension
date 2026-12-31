using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;

namespace Socordia.LSP.Core;

// Language snippets offered through completion, so every editor using the language server gets them and the snippet
// text stays in one place. The placement rules match the keyword completion: declarations at the top level, statements
// in a body, members in a type or implement block.
public static class SnippetCompletion
{
    private const string FunctionText = "func ${1:name}(${2:parameters})\n{\n\t$0\n}";

    public static IEnumerable<CompletionItem> ItemsFor(IReadOnlyList<AstNode> matchings, string text, int offset)
    {
        if (!KeywordCompletion.TryGetSnippetContext(matchings, text, offset, out var placement))
            yield break;

        var items = placement switch
        {
            CompletionPlacement.Root => RootItems(),
            CompletionPlacement.Statements => StatementItems(),
            CompletionPlacement.Members => MemberItems(),
            _ => []
        };

        foreach (var item in items)
            yield return item;
    }

    private static IEnumerable<CompletionItem> RootItems() =>
    [
        Snippet("module", "Snippet: module declaration", "module ${1:Name};"),
        Snippet("using", "Snippet: using alias", "using ${1:Alias} = ${2:Namespace.Type};"),
        Snippet("func", "Snippet: function", FunctionText),
        Snippet("fn", "Snippet: function", FunctionText),
        Snippet("main", "Snippet: main function", "func main()\n{\n\t$0\n}"),
        Snippet("funcstatic", "Snippet: static function", "static func ${1:name}(${2:parameters})\n{\n\t$0\n}"),
        Snippet("fnstatic", "Snippet: static function", "static func ${1:name}(${2:parameters})\n{\n\t$0\n}"),
        Snippet("class", "Snippet: class", "class ${1:Name}\n{\n\t$0\n}"),
        Snippet("singleton", "Snippet: static class", "static class ${1:Name}\n{\n\t$0\n}"),
        Snippet("struct", "Snippet: struct", "struct ${1:Name}\n{\n\t$0\n}"),
        Snippet("interface", "Snippet: interface", "interface ${1:IName}\n{\n\t$0\n}"),
        Snippet("implement", "Snippet: implement block", "implement ${1:Type}\n{\n\t$0\n}"),
        Snippet("enum", "Snippet: enum", "enum ${1:Name}\n{\n\t$0\n}"),
        Snippet("union", "Snippet: union of types", "union ${1:Name}(${2:First}, ${3:Second});"),
        Snippet("unit", "Snippet: unit declaration", "unit ${1:name} of ${2:f64};"),
        Snippet("macro", "Snippet: macro", "macro ${1:name}(${2:parameter: expr})\n{\n\t<[ $0 ]>;\n}")
    ];

    private static IEnumerable<CompletionItem> StatementItems() =>
    [
        Snippet("let", "Snippet: variable declaration", "let ${1:name}: ${2:i32} = ${3:value};"),
        Snippet("let", "Snippet: inferred variable declaration", "let ${1:name} = ${2:value};"),
        Snippet("if", "Snippet: if statement", "if ${1:condition}\n{\n\t$0\n}"),
        Snippet("for", "Snippet: for loop over a range", "for ${1:i} in ${2:0}..${3:10}\n{\n\t$0\n}"),
        Snippet("for", "Snippet: for loop over values", "for ${1:element} in ${2:values}\n{\n\t$0\n}"),
        Snippet("while", "Snippet: while loop", "while ${1:condition}\n{\n\t$0\n}"),
        Snippet("switch", "Snippet: switch statement", "switch ${1:value}\n{\n\tcase ${2:value}:\n\t\t$0\n}"),
        Snippet("match", "Snippet: match statement", "match (${1:value})\n{\n\tcase ${2:pattern}:\n\t\t$0\n\tdefault:\n\t\t${3:return;}\n}"),
        Snippet("matche", "Snippet: match expression", "match ${1:value}\n{\n\t${2:_} => ${3:result},\n}"),
        Snippet("matchx", "Snippet: match expression", "match ${1:value}\n{\n\t${2:_} => ${3:result},\n}"),
        Snippet("cw", "Snippet: write to the console", "System.Console::WriteLine(${1:output});"),
        Snippet("il", "Snippet: inline IL statement", "il {\n\t$0\n}"),
        Snippet("il ->", "Snippet: typed inline IL expression", "il -> ${1:i32} {\n\t$0\n}")
    ];

    private static IEnumerable<CompletionItem> MemberItems() =>
    [
        Snippet("let", "Snippet: field", "let ${1:Name}: ${2:i32};"),
        Snippet("func", "Snippet: member function", FunctionText),
        Snippet("fn", "Snippet: member function", FunctionText),
        Snippet("prop", "Snippet: property", "prop ${1:Name}: ${2:i32}\n{\n\tget;\n\tset;\n}"),
        Snippet("constructor", "Snippet: constructor", "constructor(${1:parameters})\n{\n\t$0\n}"),
        Snippet("ctor", "Snippet: constructor", "constructor(${1:parameters})\n{\n\t$0\n}"),
        Snippet("pconstructor", "Snippet: public constructor", "public constructor(${1:parameters})\n{\n\t$0\n}"),
        Snippet("pctor", "Snippet: public constructor", "public constructor(${1:parameters})\n{\n\t$0\n}"),
        Snippet("destructor", "Snippet: destructor", "destructor\n{\n\t$0\n}"),
        Snippet("dtor", "Snippet: destructor", "destructor\n{\n\t$0\n}"),
        Snippet("finalizer", "Snippet: finalizer", "finalizer\n{\n\t$0\n}"),
        Snippet("override", "Snippet: override member", "override func ${1:Name}(${2:parameters})\n{\n\t$0\n}"),
        Snippet("abstract", "Snippet: abstract member", "abstract func ${1:Name}(${2:parameters}) -> ${3:i32};"),
        Snippet("virtual", "Snippet: virtual member", "virtual func ${1:Name}(${2:parameters})\n{\n\t$0\n}")
    ];

    private static CompletionItem Snippet(string label, string detail, string insertText) => new()
    {
        Label = label,
        Kind = CompletionItemKind.Snippet,
        Detail = detail,
        FilterText = label,
        InsertText = insertText,
        InsertTextFormat = InsertTextFormat.Snippet,
        SortText = CompletionSortText.Document
    };
}

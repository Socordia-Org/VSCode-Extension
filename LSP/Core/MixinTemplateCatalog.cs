using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Socordia.LSP.Core;

// The names the mixin template language knows, with the text the editor shows when they are completed or hovered.
internal sealed record MixinTemplateEntry(
    string Label,
    string Detail,
    string Documentation,
    CompletionItemKind Kind = CompletionItemKind.Keyword,
    string? InsertText = null,
    string? FilterText = null);

internal static class MixinTemplateCatalog
{
    public static readonly IReadOnlyList<MixinTemplateEntry> Directives =
    [
        new("$if", "condition", """
            ```scs
            $if <condition> { ... }
            ```

            Keeps the block when the compile-time condition is true.
            """, InsertText: "$if "),
        new("$when", "condition", """
            ```scs
            $when <condition> { ... }
            ```

            Another spelling of `$if` for a compile-time condition.
            """, InsertText: "$when "),
        new("$else", "branch", """
            ```scs
            $else if <condition> { ... }
            $else { ... }
            ```

            The branch that runs when the preceding `$if` or `$when` did not match.
            """, InsertText: "$else "),
        new("$let", "variable", """
            ```scs
            $let name = <expression>;
            ```

            Stores a compile-time value. Read it as `$name`.
            """, InsertText: "$let "),
        new("$const", "variable", """
            ```scs
            $const name = <expression>;
            ```

            Like `$let`, but the variable cannot be reassigned.
            """, InsertText: "$const "),
        new("$init", "constructor", """
            ```scs
            $init { ... }
            $init(x: i32) { ... }
            ```

            Generates a constructor around the block. An optional header before the block becomes the parameter list.
            """, InsertText: "$init "),
        new("$factory", "factory method", """
            ```scs
            $factory Create(X: i32) { ... }
            $factory Origin { ... }
            ```

            Generates a static factory method returning an instance of the target type. The header names the method and optionally declares its parameters; without parentheses an empty parameter list is added.
            """, InsertText: "$factory "),
        new("$rule", "rule declaration", """
            ```scs
            $rule(side, selector) { ... }
            ```

            Declares the code a `$code` call of `side` uses for the members matching `selector`. Rules are removed from the generated members.
            """, InsertText: "$rule("),
        new("$code", "rule call", """
            ```scs
            $code(side, expression)
            ```

            Replaced by the body of the rule of `side` that fits the declared type of the member the loop repeats for.
            """, InsertText: "$code("),
        new("$doc", "doc comment", """
            ```scs
            $doc("<summary>Text</summary>")
            ```

            Generates a doc comment for the next member. Placeholders inside the text are expanded, and plain text without XML markup is wrapped in `<summary>`.
            """, InsertText: "$doc(\"")
    ];

    public static readonly IReadOnlyList<MixinTemplateEntry> Loops =
    [
        new("$fields", "member loop", """
            ```scs
            $fields { ... }
            $fields(", ") { $name }
            $fields(where: $name != "X", order: $name, descending: true) { ... }
            ```

            Repeats the block once per field. Inside it `$field` is the field name and `$fieldType` its type. As a function, `$fields()` returns the number of fields.
            """, InsertText: "$fields"),
        new("$properties", "member loop", """
            ```scs
            $properties { ... }
            $properties(where: $name != "X") { ... }
            ```

            Repeats the block once per property. Inside it `$property` is the property name and `$propertyType` its type. As a function, `$properties()` returns the number of properties.
            """, InsertText: "$properties"),
        new("$methods", "member loop", """
            ```scs
            $methods { ... }
            ```

            Repeats the block once per method. Inside it `$method` is the current method. As a function, `$methods()` returns the number of methods.
            """, InsertText: "$methods"),
        new("$parameters", "member loop", """
            ```scs
            $parameters { ... }
            ```

            Repeats the block once per parameter of the enclosing method, or of the target outside one. Inside it `$parameter` is the current parameter.
            """, InsertText: "$parameters"),
        new("$constructors", "member loop", """
            ```scs
            $constructors { ... }
            ```

            Repeats the block once per constructor. Inside it `$constructor` is the current constructor. As a function, `$constructors()` returns the number of constructors.
            """, InsertText: "$constructors"),
        new("$indexers", "member loop", """
            ```scs
            $indexers { ... }
            ```

            Repeats the block once per indexer. Inside it `$indexer` is the current indexer.
            """, InsertText: "$indexers"),
        new("$attributes", "member loop", """
            ```scs
            $attributes { ... }
            ```

            Repeats the block once per attribute. Inside it `$attribute` is the current attribute and `$attributes` holds them all. As a function, `$attributes()` returns the number of attributes.
            """, InsertText: "$attributes"),
        new("$constants", "member loop", """
            ```scs
            $constants { ... }
            ```

            Repeats the block once per constant, enum member or union case type. Inside it `$constant` is the current constant. As a function, `$constants()` returns the number of constants.
            """, InsertText: "$constants")
    ];

    public static readonly IReadOnlyList<MixinTemplateEntry> Functions =
    [
        new("$has", "predicate", """
            ```scs
            $has(field, Name)
            $has(method, Name)
            ```

            True when the target has a member of the given kind and name. Singular and plural kind names both work.
            """, CompletionItemKind.Function, "$has("),
        new("$hasAttribute", "predicate", """
            ```scs
            $hasAttribute(Name)
            ```

            True when the target or member has an attribute of that name.
            """, CompletionItemKind.Function, "$hasAttribute("),
        new("$implements", "predicate", """
            ```scs
            $implements(IFoo)
            ```

            True when the target implements the interface.
            """, CompletionItemKind.Function, "$implements("),
        new("$is", "predicate", """
            ```scs
            $is(class)
            $is(enum)
            ```

            True when the target is of the given kind: `class`, `struct`, `enum`, `union` or `interface`.
            """, CompletionItemKind.Function, "$is("),
        new("$isMutable", "predicate", """
            ```scs
            $isMutable()
            $isMutable(field, Count)
            ```

            True when the target type is mutable, or when the named member is mutable. A class and a `mut struct` are mutable; a plain `struct`, `enum`, `union`, `interface` and referenced value type are not. In a member loop, bare `$isMutable` is the mutability of the current member.
            """, CompletionItemKind.Function, "$isMutable("),
        new("$isStatic", "predicate", """
            ```scs
            $isStatic()
            $isStatic(field, Count)
            $isStatic(method, Run)
            ```

            True when the target type is static, or when the named member is static. In a member loop, bare `$isStatic` is the staticness of the current member, so a loop can be filtered with `where: $isStatic`.
            """, CompletionItemKind.Function, "$isStatic("),
        new("$param", "predicate", """
            ```scs
            $param(Name)
            ```

            True when the enclosing method or the target has a parameter of that name.
            """, CompletionItemKind.Function, "$param(")
    ];

    public static readonly IReadOnlyList<MixinTemplateEntry> Values =
    [
        new("$type", "target type", """
            ```scs
            $type
            $type.StartsWith("Prefix")
            ```

            The name of the target type. Inside a member loop it is the type of the current member.
            """, CompletionItemKind.Variable),
        new("$target", "target type", """
            The target type name. The same value as `$type` outside a member loop.
            """, CompletionItemKind.Variable),
        new("$targetName", "target type", """
            The name of the target type.
            """, CompletionItemKind.Variable),
        new("$kind", "target kind", """
            The kind of the target: `class`, `struct`, `enum`, `union` or `interface`. Inside a member loop it is the kind of the current member.
            """, CompletionItemKind.Variable),
        new("$SELF", "target type", """
            The target type itself. The same value as `$type`.
            """, CompletionItemKind.Variable),
        new("$name", "member name", """
            The name of the current member in a member loop.
            """, CompletionItemKind.Variable),
        new("$memberType", "member type", """
            The declared type of the current member in a member loop.
            """, CompletionItemKind.Variable),
        new("$index", "loop index", """
            The zero-based index of the current member in a member loop.
            """, CompletionItemKind.Variable),
        new("$count", "loop count", """
            The number of members the loop repeats for.
            """, CompletionItemKind.Variable),
        new("$first", "loop flag", """
            True for the first member of a member loop.
            """, CompletionItemKind.Variable),
        new("$last", "loop flag", """
            True for the last member of a member loop.
            """, CompletionItemKind.Variable),
        new("$isReadOnly", "member flag", """
            True when the current member is read-only.
            """, CompletionItemKind.Variable),
        new("$field", "field", """
            Inside `$fields`: the name of the current field. Inside a `$rule` body: the field the rule was requested for.
            """, CompletionItemKind.Variable),
        new("$fieldType", "field type", """
            Inside a `$rule` body: the declared type of the field the rule was requested for.
            """, CompletionItemKind.Variable),
        new("$property", "property", """
            Inside `$properties`: the name of the current property. Inside a `$rule` body: the property the rule was requested for.
            """, CompletionItemKind.Variable),
        new("$propertyType", "property type", """
            Inside a `$rule` body: the declared type of the property the rule was requested for.
            """, CompletionItemKind.Variable),
        new("$method", "method", """
            Inside `$methods`: the current method.
            """, CompletionItemKind.Variable),
        new("$parameter", "parameter", """
            Inside `$parameters`: the current parameter.
            """, CompletionItemKind.Variable),
        new("$constructor", "constructor", """
            Inside `$constructors`: the current constructor.
            """, CompletionItemKind.Variable),
        new("$indexer", "indexer", """
            Inside `$indexers`: the current indexer.
            """, CompletionItemKind.Variable),
        new("$attribute", "attribute", """
            Inside `$attributes`: the current attribute.
            """, CompletionItemKind.Variable),
        new("$constant", "constant", """
            Inside `$constants`: the current constant, enum member or union case type.
            """, CompletionItemKind.Variable),
        new("$elementType", "element type", """
            Inside a command: the element type of an array member, otherwise the declared type itself.
            """, CompletionItemKind.Variable),
        new("$value", "rule value", """
            Inside a `$rule` body: the expression passed to `$code`.
            """, CompletionItemKind.Variable)
    ];

    public static readonly IReadOnlyList<MixinTemplateEntry> Transforms =
    [
        Transform("upper", "Uppercase.", "Converts the text to uppercase."),
        Transform("lower", "Lowercase.", "Converts the text to lowercase."),
        Transform("pascal", "PascalCase.", "Converts `my_field` and `my-field` to `MyField`."),
        Transform("camel", "camelCase.", "Converts `my_field` and `my-field` to `myField`."),
        Transform("snake", "snake_case.", "Converts a name to snake_case."),
        Transform("prefix", "Prefix.", "`$field|prefix(Get)` adds `Get` in front of the text.", "prefix(value)"),
        Transform("suffix", "Suffix.", "`$field|suffix(Value)` appends `Value` to the text.", "suffix(value)"),
        Transform("concat", "Concatenate.", "`$field|concat(A, B)` appends the arguments to the text.", "concat(...)"),
        Transform("length", "Text length.", "Returns the number of characters of the text."),
        Transform("trim", "Trim.", "Removes whitespace at both ends of the text."),
        Transform("replace", "Replace.", "`$field|replace(from, to)` replaces every occurrence of `from`.", "replace(from, to)"),
        Transform("gensym", "Unique name.", "`$gensym(temp)` appends a counter that is unique for each expansion.")
    ];

    public static readonly IReadOnlyList<MixinTemplateEntry> LoopOptions =
    [
        new("where:", "loop filter", """
            ```scs
            $fields(where: $name != "X") { ... }
            ```

            Keeps only the members for which the expression is true.
            """, CompletionItemKind.Property, "where: "),
        new("order:", "loop order", """
            ```scs
            $fields(order: $name) { ... }
            ```

            Sorts the members by the expression. Text is sorted lexicographically.
            """, CompletionItemKind.Property, "order: "),
        new("descending:", "loop order", """
            ```scs
            $fields(order: $name, descending: true) { ... }
            ```

            Reverses the order of an `order:` expression.
            """, CompletionItemKind.Property, "descending: "),
        new("separator:", "loop separator", """
            ```scs
            $fields(separator: ", ") { $name }
            ```

            Text written between the repetitions. It can also stand as the first positional argument.
            """, CompletionItemKind.Property, "separator: ")
    ];

    public static readonly IReadOnlyList<MixinTemplateEntry> RuleSelectors =
    [
        new("?class", "selector", "A class target.", CompletionItemKind.EnumMember),
        new("?struct", "selector", "A struct target.", CompletionItemKind.EnumMember),
        new("?enum", "selector", "An enum target.", CompletionItemKind.EnumMember),
        new("?union", "selector", "A union target.", CompletionItemKind.EnumMember),
        new("?interface", "selector", "An interface target.", CompletionItemKind.EnumMember),
        new("*[]", "selector", "Every array type.", CompletionItemKind.EnumMember),
        new("*:IFoo", "selector", "A type that implements the interface `IFoo`. Replace `IFoo` with the interface name.", CompletionItemKind.EnumMember, "*:"),
        new("*", "selector", "Every type that no more specific selector matched.", CompletionItemKind.EnumMember)
    ];

    public static readonly IReadOnlyList<MixinTemplateEntry> TargetKinds =
    [
        new("class", "target kind", "Applies to classes.", CompletionItemKind.Keyword),
        new("struct", "target kind", "Applies to structs.", CompletionItemKind.Keyword),
        new("union", "target kind", "Applies to unions.", CompletionItemKind.Keyword),
        new("enum", "target kind", "Applies to enums.", CompletionItemKind.Keyword),
        new("interface", "target kind", "Applies to interfaces.", CompletionItemKind.Keyword)
    ];

    public static readonly IReadOnlyList<MixinTemplateEntry> RequirementKeywords =
    [
        new("func", "requirement", """
            ```scs
            requires func Clone() -> Self;
            ```

            Requires a function with that signature.
            """, CompletionItemKind.Keyword, "func "),
        new("prop", "requirement", """
            ```scs
            requires prop Count: i32;
            ```

            Requires a property with that name and type.
            """, CompletionItemKind.Keyword, "prop "),
        new("let", "requirement", """
            ```scs
            requires let Value: string;
            ```

            Requires a field with that name and type.
            """, CompletionItemKind.Keyword, "let ")
    ];

    public static readonly IReadOnlyList<MixinTemplateEntry> DollarItems = BuildDollarItems();

    private static readonly Dictionary<string, MixinTemplateEntry> DollarByLabel =
        DollarItems.DistinctBy(entry => entry.Label).ToDictionary(entry => entry.Label, StringComparer.Ordinal);

    private static readonly Dictionary<string, MixinTemplateEntry> TransformsByName =
        Transforms.ToDictionary(entry => entry.Label, StringComparer.Ordinal);

    private static readonly Dictionary<string, MixinTemplateEntry> OptionsByName =
        LoopOptions.ToDictionary(entry => entry.Label.TrimEnd(':'), StringComparer.Ordinal);

    private static readonly Dictionary<string, MixinTemplateEntry> SelectorsByName =
        RuleSelectors.ToDictionary(entry => entry.Label, StringComparer.Ordinal);

    public static MixinTemplateEntry? Dollar(string label) => DollarByLabel.GetValueOrDefault(label);

    public static MixinTemplateEntry? Transform(string name) => TransformsByName.GetValueOrDefault(name);

    public static MixinTemplateEntry? Option(string name) => OptionsByName.GetValueOrDefault(name);

    public static MixinTemplateEntry? Selector(string text) => SelectorsByName.GetValueOrDefault(text);

    private static MixinTemplateEntry Transform(string name, string detail, string description, string? label = null)
    {
        var signature = label ?? name;
        return new MixinTemplateEntry(
            name,
            "transform · " + detail,
            $"""
            ```scs
            $field|{signature}
            ${signature}($field)
            ```

            {description}
            """,
            CompletionItemKind.Function);
    }

    private static IReadOnlyList<MixinTemplateEntry> BuildDollarItems()
    {
        var items = new List<MixinTemplateEntry>();
        items.AddRange(Directives);
        items.AddRange(Loops);
        items.AddRange(Functions);
        items.AddRange(Values);
        items.AddRange(Transforms.Select(transform => transform with
        {
            Label = "$" + transform.Label,
            InsertText = null,
            FilterText = "$" + transform.Label
        }));

        return [.. items.DistinctBy(entry => entry.Label)] ;
    }
}

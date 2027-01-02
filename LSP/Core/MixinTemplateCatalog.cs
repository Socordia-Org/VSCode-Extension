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
            """, InsertText: "$doc(\""),
        new("$quote", "quoted fragment", """
            ```scs
            $let body = $quote { ... };
            $let walk = $quote(type: type, prefix: string) { ... };
            ```

            Keeps template code under a name. A quote with parameters makes the mixin scripted.
            """, InsertText: "$quote"),
        new("$splice", "write a quote", """
            ```scs
            $splice(name, argument, ...)
            ```

            Writes a quoted fragment here, with the arguments bound to its parameters.
            """, InsertText: "$splice(")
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
        new("$hasMemberOf", "predicate", """
            ```scs
            $hasMemberOf(Type, "name")
            ```

            True when another type has a field or property of that name, including inherited ones.
            """, CompletionItemKind.Function, "$hasMemberOf("),
        new("$typeof", "member type", """
            ```scs
            $typeof(Type.member)
            ```

            The declared type of the last member of the path. `Type` can be a type parameter of the mixin.
            """, CompletionItemKind.Function, "$typeof("),
        new("$error", "diagnostic", """
            ```scs
            $error(text, at: attribute);
            ```

            Reports a compile error at the attribute of the target, or at the `includes` clause without `at:`.
            """, CompletionItemKind.Function, "$error("),
        new("$warning", "diagnostic", """
            ```scs
            $warning(text, at: attribute);
            ```

            Reports a warning at the attribute of the target, or at the `includes` clause without `at:`.
            """, CompletionItemKind.Function, "$warning("),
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
        new("of:", "other type", """
            ```scs
            $fields(of: Type) { ... }
            $parameters(of: Type) { ... }
            ```

            Repeats over the members of another type. Works with `$fields`, `$properties`, `$members` and `$parameters`.
            """, CompletionItemKind.Property, "of: "),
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

    // The `$` constructs that only a scripted mixin runs, besides `$let`, `$if` and `$else`.
    private static readonly IReadOnlyList<MixinTemplateEntry> ScriptOnlyDirectives =
    [
        new("$set", "assignment", """
            ```scs
            $set name = <expression>;
            ```

            Assigns a variable that an enclosing scope declared with `$let`.
            """, InsertText: "$set "),
        new("$for", "script loop", """
            ```scs
            $for item in <list> { ... }
            ```

            Repeats the block once per item of a list.
            """, InsertText: "$for "),
        new("$error", "diagnostic", """
            ```scs
            $error(text, at: attribute);
            ```

            Reports a compile error at the attribute, or at the `includes` clause without `at:`.
            """, CompletionItemKind.Function, "$error("),
        new("$warning", "diagnostic", """
            ```scs
            $warning(text, at: attribute);
            ```

            Reports a warning at the attribute, or at the `includes` clause without `at:`.
            """, CompletionItemKind.Function, "$warning(")
    ];

    // The compile-time functions of a script, written without `$` inside an expression.
    public static readonly IReadOnlyList<MixinTemplateEntry> ScriptFunctions =
    [
        Script("members", "members(T)", "The public fields and properties of a type, inherited ones first. Each has `name`, `type`, `canWrite` and `isStored`."),
        Script("member", "member(T, name)", "One member of a type by name, or none."),
        Script("memberIgnoringCase", "memberIgnoringCase(T, name)", "One member of a type by name, ignoring case, or none."),
        Script("memberType", "memberType(T, path)", "The declared type at the end of a dotted path of a type, or none when the path does not exist."),
        Script("constructors", "constructors(T)", "The public constructors of a type, written ones and those its mixins added. Each has `parameters`."),
        Script("declares", "declares(T, name)", "Whether a type of the compilation has a member or nested type of that name, whatever its visibility."),
        Script("constructionMembers", "constructionMembers(T)", "The names and types a generated constructor of a type of the compilation takes, private fields included."),
        Script("methods", "methods(T)", "The methods a type declared in this compilation declares. Each has `name`, `isStatic`, `returnType` and `parameters`."),
        Script("mixinOf", "mixinOf(T, mixin)", "The `typeArguments` and `arguments` of a mixin the type includes, or none."),
        Script("simpleName", "simpleName(T)", "The last segment of a type name without its type arguments."),
        Script("isKnownType", "isKnownType(T)", "Whether the type is known."),
        Script("isKind", "isKind(T, kind)", "Whether the type is a class, struct, interface, enum or union."),
        Script("baseTypes", "baseTypes(T)", "The direct base class and implemented interfaces of a type."),
        Script("namespaceOf", "namespaceOf(T)", "The namespace of a resolved type."),
        Script("fullNameOf", "fullNameOf(T)", "The fully qualified name of a resolved type."),
        Script("hasMember", "hasMember(T, name [, kind] [, access] [, static])", "Whether a type has a matching member, including inherited members."),
        Script("hasMethod", "hasMethod(T, name [, signature])", "Whether a type has a matching method, including inherited methods."),
        Script("method", "method(T, name [, signature])", "The reflected method when the method match is unambiguous."),
        Script("hasModifier", "hasModifier(T, member, modifier)", "Whether a member has a modifier such as static, abstract or override."),
        Script("memberAccess", "memberAccess(T, member)", "The accessibility of a member: public, internal, protected or private."),
        Script("isStruct", "isStruct(T)", "Whether the type is a struct."),
        Script("canBeNone", "canBeNone(T)", "Whether a value of the type can be none."),
        Script("isAssignable", "isAssignable(from, to)", "Whether `from` is `to` or derives from or implements it."),
        Script("isSameType", "isSameType(a, b)", "Whether two written type names name the same type."),
        Script("isArray", "isArray(T)", "Whether the type is an array."),
        Script("isImmutableArray", "isImmutableArray(T)", "Whether the type is an immutable array."),
        Script("elementOf", "elementOf(T)", "The element type of an array or a list."),
        Script("wideningMethod", "wideningMethod(from, to)", "The `System.Convert` method of a lossless numeric conversion, or none."),
        Script("literal", "literal(text, T)", "The text as a literal of the type, or none when it is no value of it."),
        Script("attributes", "attributes(name)", "The attributes of the type the mixin is applied to, of that name, or all without an argument."),
        Script("argument", "argument(attribute, index)", "The argument at that place of an attribute, empty past the end."),
        Script("list", "list(...)", "A list of the arguments."),
        Script("append", "append(list, item)", "The list with the item added."),
        Script("item", "item(list, index)", "The item at that place of a list."),
        Script("count", "count(list)", "The number of items of a list."),
        Script("contains", "contains(list, item)", "Whether the list holds the item."),
        Script("join", "join(list, separator)", "The items as text with the separator between them."),
        Script("split", "split(text, separator)", "The parts of a text."),
        Script("startsWith", "startsWith(text, prefix)", "Whether the text starts with the prefix."),
        Script("local", "local()", "A new name for a local of the generated code."),
        Script("error", "error(text, at: attribute)", "Reports a compile error and evaluates to none."),
        Script("warning", "warning(text, at: attribute)", "Reports a warning and evaluates to none.")
    ];

    // What can follow `$` in a scripted member. Template loops and predicates are not run there.
    public static readonly IReadOnlyList<MixinTemplateEntry> ScriptDollarItems =
    [
        .. Directives.Where(entry => entry.Label is "$let" or "$const" or "$if" or "$else" or "$quote" or "$splice"),
        .. ScriptOnlyDirectives,
        .. ScriptFunctions
            .Where(entry => entry.Label is not ("error" or "warning"))
            .Select(entry => entry with { Label = "$" + entry.Label, InsertText = "$" + entry.InsertText })
    ];

    public static MixinTemplateEntry? ScriptDollar(string label) =>
        ScriptDollarItems.FirstOrDefault(entry => entry.Label == label);

    private static MixinTemplateEntry Script(string name, string signature, string description) =>
        new(name, "script · " + signature,
            $"""
            ```scs
            {signature}
            ```

            {description}
            """,
            CompletionItemKind.Function, name + "(");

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

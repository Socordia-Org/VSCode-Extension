using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.LSP.Core;
using Socordia.Semantics.Binding;

namespace Socordia.LSP.Handlers;

public class SignatureHelpHandler(BufferManager bufferManager, Workspace workspace) : SignatureHelpHandlerBase
{
    public override Task<SignatureHelp?> Handle(SignatureHelpParams request, CancellationToken cancellationToken)
    {
        var uri = request.TextDocument.Uri;
        var buffer = bufferManager.GetBuffer(uri);

        if (buffer is null)
            return Task.FromResult<SignatureHelp?>(null);

        var offset = workspace.OffsetAt(uri, request.Position);

        var (callee, activeParameter, calleeStart) = FindCall(buffer.Document.Text, offset);
        if (callee is null)
            return Task.FromResult<SignatureHelp?>(null);

        // `includes Holds<i32>(...)` gives the arguments of a mixin, whose parameters are declared by the mixin.
        if (MixinReferenceBefore(buffer.Document.Text, calleeStart) is { } mixinName)
            return MixinSignatureHelp(mixinName, activeParameter, buffer.Document.Name);

        var receiver = ReceiverBefore(buffer.Document.Text, calleeStart);

        // Every overload of the callee is read from the shared semantic model. A member call resolves through the
        // receiver's type, `Type::new(...)` through the type's constructors, and a free call through the visible
        // functions and compiler aliases. Library metadata is the fallback where the semantic index has no entry.
        var assemblies = workspace.AssembliesFor(buffer.Document.Name).ToList();
        var constructorType = receiver is null ? TypeBeforeConstructorCall(buffer.Document.Text, calleeStart) : null;
        var overloads = SemanticOverloads.ForCall(bufferManager, workspace, buffer, assemblies, offset, callee,
            receiver, constructorType);

        if (overloads.Count == 0)
            return Task.FromResult<SignatureHelp?>(null);

        var callInfo = NamedArgumentCompletion.TryGetCallInfo(buffer.Document.Text, offset, out var info)
            ? info
            : null;

        // Prefer an overload that fits the named arguments already written, then one that has a parameter for the
        // argument being typed.
        var activeSignature = callInfo is null ? -1 : overloads.FindIndex(signature => FitsNamed(signature, callInfo));
        if (activeSignature < 0)
            activeSignature = overloads.FindIndex(signature => signature.ParameterCount > activeParameter);
        if (activeSignature < 0)
            activeSignature = overloads.Count - 1;

        var signatures = overloads.Select(signature => new SignatureInformation
        {
            Label = signature.Declaration,
            Parameters = new Container<ParameterInformation>(
                [.. signature.Parameters.Select(label => new ParameterInformation { Label = label })]),
            Documentation = DocumentationOf(signature)
        }).ToList();

        var activeParameterInSignature = Math.Min(
            ActiveParameterIn(overloads[activeSignature], callInfo, activeParameter),
            Math.Max(overloads[activeSignature].ParameterCount - 1, 0));

        return Task.FromResult<SignatureHelp?>(new SignatureHelp
        {
            ActiveSignature = activeSignature,
            ActiveParameter = activeParameterInSignature,
            Signatures = Container.From(signatures)
        });
    }

    private static bool FitsNamed(FunctionSignature signature, NamedArgumentCallInfo info)
    {
        var argumentNames = new List<string?>(info.PositionalCount + info.NamedArguments.Count + 1);
        argumentNames.AddRange(Enumerable.Repeat<string?>(null, info.PositionalCount));
        argumentNames.AddRange(info.NamedArguments);
        if (info.CurrentNamedArgument is { } current)
            argumentNames.Add(current);

        return ArgumentBinder.TryBindNames(signature.ArgumentParameters, argumentNames, allowMissingRequired: true,
            out _, out _);
    }

    private static int ActiveParameterIn(FunctionSignature signature, NamedArgumentCallInfo? info, int fallback)
    {
        if (info is null || signature.ParameterCount == 0)
            return fallback;

        var parameters = signature.ArgumentParameters;
        if (info.CurrentNamedArgument is { } current)
        {
            var index = parameters.ToList().FindIndex(parameter => parameter.Name == current);
            return index >= 0 ? index : fallback;
        }

        if (!info.AtArgumentNamePosition)
            return fallback;

        var argumentNames = new List<string?>(info.PositionalCount + info.NamedArguments.Count);
        argumentNames.AddRange(Enumerable.Repeat<string?>(null, info.PositionalCount));
        argumentNames.AddRange(info.NamedArguments);
        ArgumentBinder.TryBindNames(parameters, argumentNames, allowMissingRequired: true, out var binding, out _);

        var used = binding.ParameterOf.Where(index => index >= 0).ToHashSet();
        for (var i = 0; i < parameters.Count; i++)
            if (!used.Contains(i))
                return i;

        return fallback;
    }

    // The documentation under the signature: its XML doc comment when there is one, and the module it comes from.
    // The signature itself is the label above, so it is not repeated in the documentation.
    private static StringOrMarkupContent? DocumentationOf(FunctionSignature signature)
    {
        var text = string.IsNullOrEmpty(signature.Documentation) ? null : signature.Documentation;

        if (!string.IsNullOrEmpty(signature.Module))
            text = text is null ? $"Module: `{signature.Module}`" : $"{text}\n\nModule: `{signature.Module}`";

        return text is null
            ? null
            : new StringOrMarkupContent(new MarkupContent { Kind = MarkupKind.Markdown, Value = text });
    }
    // Returns the identifier before the innermost unclosed '(' and the number of commas between that '(' and the
    // cursor. The identifier's start is returned too, so a member call can find its receiver.
    private static (string? Callee, int ActiveParameter, int CalleeStart) FindCall(string text, int offset)
    {
        var depth = 0;
        var commas = 0;

        for (var i = Math.Min(offset, text.Length) - 1; i >= 0; i--)
        {
            var c = text[i];

            if (c == ')')
            {
                depth++;
            }
            else if (c == ',' && depth == 0)
            {
                commas++;
            }
            else if (c == '(')
            {
                if (depth > 0)
                {
                    depth--;
                    continue;
                }

                // The name comes before the `(`, and before it the type arguments of `Name<T>(` when there are some.
                var end = i;
                if (end > 0 && text[end - 1] == '>')
                    end = SkipTypeArguments(text, end);

                var start = end;
                while (start > 0 && (char.IsLetterOrDigit(text[start - 1]) || text[start - 1] == '_')) start--;

                return start < end ? (text[start..end], commas, start) : (null, 0, start);
            }
        }

        return (null, 0, 0);
    }

    // The receiver text before `receiver.Method(`, or null when the call is not a member call.
    private static string? ReceiverBefore(string text, int calleeStart)
    {
        var index = Math.Clamp(calleeStart, 0, text.Length);
        while (index > 0 && char.IsWhiteSpace(text[index - 1]))
            index--;

        if (index == 0 || text[index - 1] != '.')
            return null;

        var end = index - 1;
        var start = end;
        while (start > 0 && (char.IsLetterOrDigit(text[start - 1]) || text[start - 1] is '_' or '.'))
            start--;

        return start < end ? text[start..end] : null;
    }

    // The position where the type arguments before a `(` start, given the position of their closing `>`. Nested angle
    // brackets are matched; without a matching `<` the closing `>` is returned unchanged.
    private static int SkipTypeArguments(string text, int end)
    {
        var depth = 0;
        for (var i = end - 1; i >= 0; i--)
        {
            if (text[i] == '>')
                depth++;
            else if (text[i] == '<' && --depth == 0)
                return i;
        }

        return end;
    }

    // The mixin an `includes` clause names before the `(` at calleeStart, as in `includes Holds<i32>(`, or null when the
    // call is not part of an includes clause.
    private static string? MixinReferenceBefore(string text, int calleeStart)
    {
        // `FindCall` gives the start of the name, so the name runs from there to the first `<` or `(` after it.
        var start = Math.Clamp(calleeStart, 0, text.Length);
        var end = start;
        while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_'))
            end++;

        if (end == start)
            return null;

        var before = text[..start].TrimEnd();
        if (!before.EndsWith("includes", StringComparison.Ordinal))
            return null;

        return text[start..end];
    }

    // The signature help for a mixin reference: the parameters the mixin declares, from the open documents.
    private Task<SignatureHelp?> MixinSignatureHelp(string mixinName, int activeParameter, string documentName)
    {
        // A mixin the open documents declare is shown from its declaration. A mixin of a referenced library has no
        // declaration in the text, so its template gives the parameters and the type parameters with their defaults.
        var mixin = bufferManager.GetBuffers()
            .SelectMany(unit => unit.Declarations.Children.OfType<MixinDeclaration>())
            .FirstOrDefault(declaration => declaration.Name == mixinName);

        var shown = mixin is not null
            ? ShowOfDeclaration(mixin)
            : ShowOfLibraryMixin(mixinName, workspace.AssembliesFor(documentName));

        if (shown is null)
            return Task.FromResult<SignatureHelp?>(null);

        var (label, parameters) = shown.Value;

        return Task.FromResult<SignatureHelp?>(new SignatureHelp
        {
            ActiveSignature = 0,
            ActiveParameter = parameters.Count == 0 ? 0 : Math.Min(activeParameter, parameters.Count - 1),
            Signatures = Container.From(new[]
            {
                new SignatureInformation
                {
                    Label = label,
                    Parameters = new Container<ParameterInformation>(
                        [.. parameters.Select(parameter => new ParameterInformation { Label = parameter })])
                }
            })
        });
    }

    // A mixin of the open documents: its header with the type parameters and defaults, and its parameters.
    private static (string Label, List<string> Parameters)? ShowOfDeclaration(MixinDeclaration mixin)
    {
        var parameters = mixin.Signature.Parameters.Select(SymbolFormat.Parameter).ToList();
        var defaults = mixin.TypeParameterDefaults.Select(defaultType => defaultType?.ToString()).ToList();
        var label = $"mixin {mixin.Name}{SymbolFormat.TypeParameterList(mixin.TypeParameters, defaults)}" +
                    $"({string.Join(", ", parameters)})";

        return (label, parameters);
    }

    // A mixin of a referenced library: its template gives the type parameters with their defaults and the parameters,
    // which are formatted as the parameters of a declaration are.
    private static (string Label, List<string> Parameters)? ShowOfLibraryMixin(string mixinName,
        IEnumerable<string> assemblies)
    {
        var template = MixinCatalog.FromAssemblies(assemblies)
            .FirstOrDefault(candidate => candidate.Name == mixinName)
            ?.Template;

        if (template is null)
            return null;

        var parameters = template.Parameters.Select(parameter => $"{parameter.Name}: {parameter.Type}").ToList();
        var defaults = template.TypeParameterDefaults;
        var label = $"mixin {template.Name}{SymbolFormat.TypeParameterList(template.TypeParameters, defaults)}" +
                    $"({string.Join(", ", parameters)})";

        return (label, parameters);
    }

    // The name of the type before `::` in `Name<T, ...>::member(`, without its type arguments, or null when the call
    // has no `::` in front of it.
    private static string? TypeBeforeConstructorCall(string text, int calleeStart)
    {
        var index = Math.Clamp(calleeStart, 0, text.Length);
        while (index > 0 && char.IsWhiteSpace(text[index - 1]))
            index--;

        if (index < 2 || text[index - 1] != ':' || text[index - 2] != ':')
            return null;

        var end = index - 2;
        if (end > 0 && text[end - 1] == '>')
        {
            var depth = 0;
            for (var i = end - 1; i >= 0; i--)
            {
                if (text[i] == '>') depth++;
                else if (text[i] == '<' && --depth == 0)
                {
                    end = i;
                    break;
                }
            }
        }

        var start = end;
        while (start > 0 && (char.IsLetterOrDigit(text[start - 1]) || text[start - 1] == '_'))
            start--;

        return start < end ? text[start..end] : null;
    }

    protected override SignatureHelpRegistrationOptions CreateRegistrationOptions(SignatureHelpCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new SignatureHelpRegistrationOptions
            { DocumentSelector = TextDocumentSyncHandler.DocumentSelector, TriggerCharacters = Container.From("(") };
    }
}
using System.Text;
using OmniSharp.Extensions.LanguageServer.Protocol;
using Socordia.CodeAnalysis.AST;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.Mixins;
using Socordia.CodeAnalysis.Parsing;

namespace Socordia.LSP.Core;

// Builds an isolated compilation: expanding the editor's shared trees would mutate the workspace.
public static class ExpandedTypeRenderer
{
    private const string Scheme = "socordia-expanded";

    public static bool TryParse(string uri, out string target, out string document, out int offset)
    {
        target = document = string.Empty;
        offset = -1;
        if (!uri.StartsWith(Scheme + ":/", StringComparison.Ordinal))
            return false;
        var query = uri.IndexOf('?');
        if (query < 0)
            return false;
        var path = uri[(Scheme.Length + 2)..query];
        var slash = path.IndexOf('/');
        if (slash < 0 || !int.TryParse(path[..slash], out offset) || offset < 0 ||
            !path.EndsWith(".scs", StringComparison.Ordinal))
            return false;
        target = Uri.UnescapeDataString(path[(slash + 1)..^4]);
        var value = uri[(query + 1)..];
        if (!value.StartsWith("doc=", StringComparison.Ordinal))
            value = Uri.UnescapeDataString(value);
        if (!value.StartsWith("doc=", StringComparison.Ordinal))
            return false;
        document = Uri.UnescapeDataString(value[4..]);
        return target.Length > 0 && document.Length > 0;
    }

    public static string? Render(BufferManager buffers, Workspace workspace, string target, string document, int offset,
        CancellationToken cancellationToken)
    {
        var uri = DocumentUri.FromFileSystemPath(document);
        var current = buffers.GetText(uri) ?? (File.Exists(document) ? File.ReadAllText(document) : null);
        if (current is null)
            return null;

        var project = workspace.Projects.ProjectOf(document);
        var units = workspace.UnitsFor(document)
            .Where(unit => !Workspace.Paths.Equals(unit.Document.Name, document))
            .Where(unit => Workspace.Paths.Equals(workspace.Projects.ProjectOf(unit.Document.Name), project))
            .Select(unit =>
            {
                var path = unit.Document.Name;
                var text = buffers.GetText(DocumentUri.FromFileSystemPath(path)) ?? unit.Document.Text.ToString();
                return SafeParser.Parse(path, text);
            }).ToList();
        var primary = SafeParser.Parse(document, current);
        units.Insert(0, primary);

        var candidates = primary.Declarations.Children.OfType<Declaration>()
            .Where(declaration => NameOf(declaration) == target && declaration.Span is not null).ToList();
        var type = candidates.FirstOrDefault(declaration => declaration.Span!.Value.Start == offset)
            ?? (candidates.Count == 1 ? candidates[0] : null);
        if (type?.Span is not { } span || span.Start < 0 || span.End > current.Length)
            return "// Type not found. Reopen the preview from the declaration.\n";

        var original = current[span.Start..span.End];
        var originalAttributes = type.Attributes.ToHashSet(ReferenceEqualityComparer.Instance);
        var originalInterfaces = type is ClassDeclaration cls ? cls.Implementations.Count : 0;
        var module = ModuleNames.Of(primary);
        var qualified = string.IsNullOrEmpty(module) ? target : module + "." + target;
        var ambiguous = units.SelectMany(unit => unit.Declarations.Children.OfType<Declaration>())
            .Count(declaration => NameOf(declaration) == target) > 1;
        bool Targets(CompilationUnit unit, ImplementationDeclaration block)
        {
            var name = block.Target.ToString();
            if (name == qualified && name != target)
                return true;
            return name == target && (!ambiguous || ModuleNames.Of(unit) == module);
        }

        // The expander indexes declarations by simple name. Do not let a same-named type in another module or its
        // implementation blocks overwrite the selected target when building this isolated preview.
        foreach (var unit in units.Where(unit => !ReferenceEquals(unit, primary)))
        {
            foreach (var declaration in unit.Declarations.Children.OfType<Declaration>()
                         .Where(declaration => NameOf(declaration) == target).ToList())
                unit.Declarations.Children.Remove(declaration);
        }
        foreach (var unit in units)
        {
            foreach (var block in unit.Declarations.Children.OfType<ImplementationDeclaration>()
                         .Where(block => NameText.LastSegment(block.Target.ToString()) == target && !Targets(unit, block)).ToList())
                unit.Declarations.Children.Remove(block);
        }

        var messages = new List<Message>();
        var expander = new MixinExpander(messages)
        {
            CaptureGeneratedNodeSources = true,
            ReferenceAssemblies = workspace.AssembliesFor(document).ToArray()
        };
        foreach (var library in workspace.MacroSourcesFor(document).Select(LibrarySources.Parse).OfType<CompilationUnit>())
            expander.Collect(library);
        foreach (var unit in units)
            expander.Collect(unit);

        // Expansion is bounded in the same way as normal editor parsing.
        var expanded = SafeParser.Run(document, current, () =>
        {
            foreach (var unit in units)
            {
                cancellationToken.ThrowIfCancellationRequested();
                expander.Expand(unit, keepDeclarations: true);
            }
            return primary;
        });
        if (!ReferenceEquals(expanded, primary))
            return "// Expansion failed or was cancelled; the preview may not be available.\n";

        var output = new StringBuilder();
        output.Append("// Expanded type ").AppendLine(qualified);
        output.AppendLine("// Mixin expansion preview; generated implementations follow the type.");
        foreach (var attribute in type.Attributes.Where(attribute => !originalAttributes.Contains(attribute)))
            output.AppendLine(expander.GeneratedNodeSources.TryGetValue(attribute, out var attributeSource)
                ? attributeSource : MixinSourceText.AttributeText(attribute));
        string SourceOf(AstNode node, string? text)
        {
            if (node.Origin is not null && expander.GeneratedNodeSources.TryGetValue(node, out var generated))
                return generated;
            if (text is not null && node.Span is { } nodeSpan && nodeSpan.Start >= 0 && nodeSpan.End <= text.Length)
                return text[nodeSpan.Start..nodeSpan.End];
            return "// Generated member could not be rendered.";
        }

        var generatedMembers = type.Children.Where(node => node.Origin is not null).ToList();
        var tokens = new Lexer().Tokenize(primary.Document)
            .Where(token => token.Start >= span.Start && token.End <= span.End).ToList();
        var close = tokens.LastOrDefault(token => token.Type == TokenType.CloseCurly);
        var includes = type switch
        {
            ClassDeclaration c => c.Includes,
            EnumDeclaration e => e.Includes,
            UnionDeclaration u => u.Includes,
            _ => []
        };
        var includesKeyword = tokens.FirstOrDefault(token => token.Type == TokenType.Includes);
        var lastInclude = includes.LastOrDefault()?.Span;
        var header = original;
        if (includesKeyword is not null && lastInclude is { } includeSpan && includeSpan.End <= span.End)
            header = header.Remove(includesKeyword.Start - span.Start, includeSpan.End - includesKeyword.Start);

        if (type is ClassDeclaration expandedClass && expandedClass.Implementations.Count > originalInterfaces)
        {
            var where = tokens.FirstOrDefault(token => token.Type == TokenType.Where);
            var body = tokens.FirstOrDefault(token => token.Type == TokenType.OpenCurly);
            var insertion = includesKeyword?.Start ?? where?.Start ?? body?.Start ?? span.End;
            var added = string.Join(", ", expandedClass.Implementations.Skip(originalInterfaces));
            header = header.Insert(insertion - span.Start, (originalInterfaces > 0 ? ", " : " : ") + added + " ");
        }

        if (generatedMembers.Count > 0 && close is not null)
        {
            // The header may have changed length; the last closing brace still belongs to the type.
            var insertion = header.LastIndexOf('}');
            output.AppendLine(header[..insertion]);
            output.AppendLine("    // Generated members");
            foreach (var member in generatedMembers)
                output.Append("    ").AppendLine(SourceOf(member, null).Replace("\n", "\n    "));
            output.AppendLine(header[insertion..]);
        }
        else
        {
            output.AppendLine(header);
            foreach (var member in generatedMembers)
                output.AppendLine(SourceOf(member, null));
        }
        foreach (var unit in units)
        {
            var text = unit.Document.Text.ToString();
            foreach (var block in unit.Declarations.Children.OfType<ImplementationDeclaration>().Where(block => Targets(unit, block)))
            {
                var members = block.Members.ToList();
                if (members.Count == 0)
                    continue;
                output.AppendLine().Append("implement ").Append(target).AppendLine().AppendLine("{");
                foreach (var member in members)
                    output.Append("    ").AppendLine(SourceOf(member, text).Replace("\n", "\n    "));
                output.AppendLine("}");
            }
        }
        if (messages.Count > 0)
        {
            output.AppendLine().AppendLine("// Expansion diagnostics:");
            foreach (var message in messages)
                output.Append("// ").AppendLine(message.Text.Replace("\n", "\n// "));
        }
        return output.ToString();
    }

    private static string? NameOf(Declaration declaration) => declaration switch
    {
        ClassDeclaration type when type is not InterfaceDeclaration => type.Name,
        EnumDeclaration type => type.Name,
        UnionDeclaration type => type.Name,
        _ => null
    };
}

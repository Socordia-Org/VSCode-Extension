using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.LSP.Core;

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

        var (callee, activeParameter) = FindCall(buffer.Document.Text, offset);
        if (callee is null)
            return Task.FromResult<SignatureHelp?>(null);

        var cursorNode = ScopeResolver.Innermost(buffer.Declarations, offset);
        if (ScopeResolver.Resolve(buffer.Declarations, cursorNode, callee) is not FunctionDefinition definition)
            return Task.FromResult<SignatureHelp?>(null);

        var parameters = definition.Signature.Parameters.ToList();
        var parameterLabels = parameters.Select(p => $"{p.Name} : {p.Type}").ToList();

        var signature = new SignatureInformation
        {
            Label = $"{callee}({string.Join(", ", parameterLabels)})",
            Parameters = parameterLabels.Select(label => new ParameterInformation { Label = label }).ToArray(),
            ActiveParameter = Math.Min(activeParameter, Math.Max(parameters.Count - 1, 0))
        };

        return Task.FromResult<SignatureHelp?>(new SignatureHelp
        {
            ActiveSignature = 0,
            ActiveParameter = signature.ActiveParameter,
            Signatures = Container.From(signature)
        });
    }

    // Returns the identifier before the innermost unclosed '(' and the number of commas between that '(' and the cursor.
    private static (string? Callee, int ActiveParameter) FindCall(string text, int offset)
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

                var end = i;
                var start = end;
                while (start > 0 && (char.IsLetterOrDigit(text[start - 1]) || text[start - 1] == '_')) start--;

                return start < end ? (text[start..end], commas) : (null, 0);
            }
        }

        return (null, 0);
    }

    protected override SignatureHelpRegistrationOptions CreateRegistrationOptions(SignatureHelpCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new SignatureHelpRegistrationOptions
            { DocumentSelector = TextDocumentSyncHandler.DocumentSelector, TriggerCharacters = Container.From("(") };
    }
}
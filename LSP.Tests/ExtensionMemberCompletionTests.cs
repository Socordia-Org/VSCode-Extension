using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.AST.Declarations;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// The extension methods of a type of another assembly are the functions of the implement blocks on it. They are
// offered among the members of a receiver of that type, although the type itself is not declared in the document.
public class ExtensionMemberCompletionTests
{
    [Fact]
    public void MemberCompletion_OffersAnExtensionMethodOfAForeignType()
    {
        const string text = """
            import System;
            import System.Text;

            implement System.Text.StringBuilder
            {
                func Shout() -> string
                {
                    return self.ToString();
                }
            }

            func use(builder: StringBuilder)
            {
            }
            """;

        var buffers = new BufferManager();
        var document = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"extension_{Guid.NewGuid():N}.scs");
        var unit = new DocumentParser(buffers, _ => []).Parse(document, text);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(document), unit);

        // The receiver is the parameter `builder`, whose type is found through the function that declares it.
        var function = unit.Declarations.Children.OfType<FunctionDefinition>().Single();
        var items = MemberCompletion.GetItems("builder", [function], [unit], unit, text.Length).ToList();

        var shout = Assert.Single(items, item => item.Label == "Shout");
        Assert.Equal(CompletionItemKind.Method, shout.Kind);
    }
}

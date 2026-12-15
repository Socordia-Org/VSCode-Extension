using OmniSharp.Extensions.LanguageServer.Protocol;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

public class MacroCompletionTests
{
    [Fact]
    public void AfterHash_OffersBuiltInMacros()
    {
        const string source = "func main() { # }";
        var offset = source.IndexOf('#') + 1;
        var text = source;

        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\macros.scs", text);
        buffers.AddOrUpdateBuffer(DocumentUri.FromFileSystemPath(@"C:\project\macros.scs"), unit);

        Assert.True(MacroCompletion.IsMacroCall(text, offset));

        var labels = MacroCompletion.GetItems(buffers, unit, [])
            .Select(item => item.Label)
            .ToList();

        Assert.Contains("concatId", labels);
        Assert.Contains("generateId", labels);
        Assert.Contains("unroll", labels);
        Assert.Contains("nameof", labels);
    }
}

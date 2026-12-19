using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

public class NamespaceCompletionTests
{
    private static readonly string[] CoreAssemblies = [typeof(System.Console).Assembly.Location];

    [Fact]
    public void AfterSystem_OffersSubNamespacesAndTypes()
    {
        var labels = NamespaceCompletion.GetItems("System", CoreAssemblies).Select(item => item.Label).ToList();

        // `Collections` is a sub-namespace of System, `Console` a public type declared in System itself.
        Assert.Contains("Collections", labels);
        Assert.Contains("Console", labels);
    }

    [Fact]
    public void AfterSystem_TypesAreClasses()
    {
        var console = NamespaceCompletion.GetItems("System", CoreAssemblies).Single(item => item.Label == "Console");

        Assert.Equal(OmniSharp.Extensions.LanguageServer.Protocol.Models.CompletionItemKind.Class, console.Kind);
    }
}

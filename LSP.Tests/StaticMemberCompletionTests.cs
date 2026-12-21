using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Socordia.CodeAnalysis.Parsing;
using Socordia.LSP.Core;
using Xunit;

namespace Socordia.LSP.Tests;

// After `Type::` a referenced library type offers its static members, read from the library's metadata.
public class StaticMemberCompletionTests
{
    private static string ConsoleAssembly => typeof(System.Console).Assembly.Location;

    private static List<string> LabelsOf(string typeName)
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\main.scs", "func f() -> none { }\n");

        return StaticMemberCompletion.GetItems([unit], unit, typeName, [ConsoleAssembly])
            .Select(item => item.Label)
            .ToList();
    }

    [Fact]
    public void LibraryType_OffersItsStaticMethods()
    {
        Assert.Contains("WriteLine", LabelsOf("System.Console"));
    }

    // Only the static members are offered after `::`, so an instance member of the type is left out.
    [Fact]
    public void LibraryType_DoesNotOfferAnInstanceMember()
    {
        Assert.DoesNotContain("ToString", LabelsOf("System.Console"));
    }

    // A public static property is a static member, so it is offered as a property, not as a field.
    [Fact]
    public void LibraryType_OffersItsStaticPropertiesAsProperties()
    {
        var buffers = new BufferManager();
        var unit = new DocumentParser(buffers, _ => []).Parse(@"C:\project\main.scs", "func f() -> none { }\n");

        var items = StaticMemberCompletion.GetItems([unit], unit, "System.Console", [ConsoleAssembly]).ToList();

        var output = Assert.Single(items, item => item.Label == "Out");
        Assert.Equal(CompletionItemKind.Property, output.Kind);
    }

    [Fact]
    public void UnknownLibraryType_OffersNothing()
    {
        Assert.Empty(LabelsOf("System.NoSuchType"));
    }
}

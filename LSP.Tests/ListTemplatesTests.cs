using Socordia.LSP.Handlers;
using Xunit;

namespace Socordia.LSP.Tests;

// The template list is read from the table `dotnet new list` prints, which has a Short Name column in English and a
// Kurzname column in German.
public class ListTemplatesTests
{
    [Fact]
    public void TemplatesIn_ReadsTheShortNameColumnOfTheEnglishTable()
    {
        const string output = """
            These templates matched your input: --language='Socordia'

            Template Name                  Short Name             Language  Tags
            -----------------------------  ---------------------  --------  -----------------------
            Class Library                  classlib,library       Socordia  Common/Library
                                                                  C#,F#,VB  Common/Library
            Console App                    console                Socordia  Common/Console
            MSTest Test Project            mstest                 Socordia  Test/MSTest
            """;

        var templates = ListTemplatesHandler.TemplatesIn(output);

        Assert.Equal(["classlib", "console", "mstest"], templates.Select(template => template.Short));
        Assert.Equal("Class Library", templates[0].Name);
    }

    [Fact]
    public void TemplatesIn_ReadsTheKurznameColumnOfTheGermanTable()
    {
        const string output = """
            Diese Vorlagen stimmen mit der Eingabe überein: --language='Socordia'

            Vorlagenname                   Kurzname               Sprache   Tags
            -----------------------------  ---------------------  --------  -----------------------
            Klassenbibliothek              classlib,library       Socordia  Common/Library
            Konsolen-App                   console                Socordia  Common/Console
            """;

        var templates = ListTemplatesHandler.TemplatesIn(output);

        Assert.Equal(["classlib", "console"], templates.Select(template => template.Short));
        Assert.Equal("Klassenbibliothek", templates[0].Name);
    }

    [Fact]
    public void TemplatesIn_ReturnsNothingWithoutATable()
    {
        Assert.Empty(ListTemplatesHandler.TemplatesIn("No templates matched your input."));
    }
}

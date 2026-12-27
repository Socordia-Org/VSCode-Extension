using System.Text.RegularExpressions;

namespace Socordia.LSP.Core;

// Sets SocordiaLangVersion in a project file. An existing property is replaced in place, so the rest of the file keeps
// its formatting; without one, the property is added to the first property group.
public static partial class ProjectFileWriter
{
    private const string Property = "SocordiaLangVersion";

    [GeneratedRegex(@"<SocordiaLangVersion>[^<]*</SocordiaLangVersion>")]
    private static partial Regex ExistingProperty();

    [GeneratedRegex(@"<PropertyGroup\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex FirstPropertyGroup();

    public static string SetLanguageVersion(string projectText, string version)
    {
        var element = $"<{Property}>{version}</{Property}>";

        if (ExistingProperty().IsMatch(projectText))
            return ExistingProperty().Replace(projectText, element, 1);

        var group = FirstPropertyGroup().Match(projectText);
        if (!group.Success)
            return projectText;

        return projectText.Insert(group.Index + group.Length, $"\n    {element}");
    }
}

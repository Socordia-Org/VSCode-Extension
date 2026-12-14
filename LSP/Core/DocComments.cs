using System.Text;
using System.Xml;
using Socordia.CodeAnalysis.AST;

namespace Socordia.LSP.Core;

// The readable text of a declaration's XML doc comment. Elements without text of their own, such as `paramref` and `see`,
// keep their meaning as text, so the sentence does not lose the referenced name.
public static class DocComments
{
    // The doc comment as markdown text, or null when the declaration has no doc comment with content.
    public static string? Text(Declaration? declaration)
    {
        var root = declaration?.DocCommentOrDefault?.Document.DocumentElement;
        if (root is null)
            return null;

        var text = Render(root).Trim();
        return text.Length > 0 ? text : null;
    }

    private static string Render(XmlNode node)
    {
        var builder = new StringBuilder();

        foreach (XmlNode child in node.ChildNodes)
        {
            if (child is XmlText text)
            {
                builder.Append(text.Value);
                continue;
            }

            if (child is not XmlElement element)
                continue;

            switch (element.LocalName.ToLowerInvariant())
            {
                case "paramref":
                case "typeparamref":
                    AppendCode(builder, element.GetAttribute("name"));
                    break;

                case "see":
                case "seealso":
                    var langword = element.GetAttribute("langword");
                    AppendCode(builder, langword.Length > 0 ? langword : SimplifyCref(element.GetAttribute("cref")));
                    break;

                case "c":
                    AppendCode(builder, element.InnerText.Trim());
                    break;

                case "param":
                case "typeparam":
                    builder.Append("\n\n");
                    if (element.GetAttribute("name") is { Length: > 0 } name)
                        builder.Append("**").Append(name).Append("**: ");
                    builder.Append(Render(element));
                    break;

                case "summary":
                case "returns":
                case "remarks":
                case "value":
                case "example":
                    if (builder.Length > 0)
                        builder.Append("\n\n");
                    builder.Append(Render(element));
                    break;

                case "para":
                    builder.Append("\n\n").Append(Render(element));
                    break;

                case "code":
                    builder.Append("\n```\n").Append(element.InnerText.Trim()).Append("\n```\n");
                    break;

                default:
                    // A tag the text does not need keeps its content: `list`, `item`, `b` and the like.
                    builder.Append(Render(element));
                    break;
            }
        }

        return builder.ToString();
    }

    private static void AppendCode(StringBuilder builder, string? text)
    {
        if (string.IsNullOrEmpty(text))
            return;

        builder.Append('`').Append(text.Trim()).Append('`');
    }

    // `T:Namespace.Type` or `M:Namespace.Type.Member` leaves the name after the last colon and dot.
    private static string SimplifyCref(string cref)
    {
        if (string.IsNullOrEmpty(cref))
            return string.Empty;

        var colon = cref.IndexOf(':');
        var name = colon >= 0 ? cref[(colon + 1)..] : cref;
        return name.Split('.').LastOrDefault() ?? name;
    }
}
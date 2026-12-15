namespace Socordia.LSP.Core;

// Sort tiers for completion items: names visible in the current scope come first, then types, keywords and other
// syntax of the document, and library items last.
public static class CompletionSortText
{
    public const string Local = "0";
    public const string Document = "1";
    public const string Library = "2";
}

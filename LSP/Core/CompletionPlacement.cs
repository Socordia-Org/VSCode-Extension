namespace Socordia.LSP.Core;

// Where the caret stands: the top level, a statement body, or a type/implement body. Completion uses this to choose
// the keywords and snippets that fit there.
public enum CompletionPlacement
{
    Root,
    Statements,
    Members,
    None
}

namespace Socordia.LSP.Core;

// Tracks string literals and comments while scanning source text from left to right.
public sealed class CodeScanner
{
    private char _quote;
    private bool _lineComment;
    private bool _blockComment;

    // Returns true when the character at index is code, that is outside strings and comments. Otherwise the character
    // belongs to a string or comment and the scanner consumed it, advancing index past any character it ends with.
    public bool IsCode(string text, ref int index, int end)
    {
        var c = text[index];

        if (_lineComment)
        {
            if (c == '\n')
                _lineComment = false;
            return false;
        }

        if (_blockComment)
        {
            if (c == '*' && index + 1 < end && text[index + 1] == '/')
            {
                _blockComment = false;
                index++;
            }
            return false;
        }

        if (_quote != '\0')
        {
            if (c == '\\')
            {
                index++;
                return false;
            }
            if (c == _quote)
                _quote = '\0';
            return false;
        }

        if (c == '/' && index + 1 < end)
        {
            if (text[index + 1] == '/')
            {
                _lineComment = true;
                index++;
                return false;
            }
            if (text[index + 1] == '*')
            {
                _blockComment = true;
                index++;
                return false;
            }
        }

        if (c is '"' or '\'')
        {
            _quote = c;
            return false;
        }

        return true;
    }
}

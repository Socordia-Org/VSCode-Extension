using System.Text.RegularExpressions;

namespace Socordia.LSP.Core;

// After `Enum::Member |` the next operand is usually another member of the same enum, so that enum's members come first.
// A single `|` only: `||` and `|>` are other operators.
public static partial class FlagOperandDetector
{
    // An enum member, a single `|`, and optional whitespace before the typed word that completion replaces.
    [GeneratedRegex(@"([A-Za-z_][A-Za-z0-9_.]*)::[A-Za-z_][A-Za-z0-9_]*\s*\|\s*(?:[A-Za-z_][A-Za-z0-9_.]*::)?[A-Za-z0-9_]*$")]
    private static partial Regex FlagOperand();

    // The enum name written before `::` in the last member of a `|` chain, or null when the caret is not after one.
    public static bool TryGetEnumName(string text, int offset, out string enumName)
    {
        enumName = string.Empty;

        var before = text[..Math.Clamp(offset, 0, text.Length)];
        var match = FlagOperand().Match(before);

        if (!match.Success)
            return false;

        enumName = match.Groups[1].Value;
        return true;
    }
}

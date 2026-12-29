using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Socordia.LSP.Core;

// The format strings the C# editor offers for the format syntaxes. Each entry is a specifier and what it writes.
internal static class FormatItems
{
    internal static IEnumerable<CompletionItem> From((string Insert, string Detail)[] entries) =>
        entries.Select(entry => new CompletionItem
        {
            Label = entry.Insert,
            Detail = entry.Detail,
            Kind = CompletionItemKind.Snippet,
            InsertText = entry.Insert,
        });
}

// Date and time specifiers for `DateTimeFormat`, `DateOnlyFormat` and `TimeOnlyFormat`.
internal static class DateFormatCompletion
{
    private static readonly (string Insert, string Detail)[] Entries =
    [
        ("yyyy", "Year with four digits"),
        ("yy", "Year with two digits"),
        ("MM", "Month with two digits"),
        ("MMM", "Abbreviated month name"),
        ("MMMM", "Full month name"),
        ("dd", "Day with two digits"),
        ("ddd", "Abbreviated day name"),
        ("dddd", "Full day name"),
        ("HH", "Hour, 24-hour clock"),
        ("hh", "Hour, 12-hour clock"),
        ("mm", "Minute"),
        ("ss", "Second"),
        ("tt", "AM or PM designator"),
        ("zzz", "Offset from UTC"),
        ("fff", "Milliseconds"),
    ];

    internal static IEnumerable<CompletionItem> GetItems() => FormatItems.From(Entries);
}

// Standard numeric format specifiers for `NumericFormat`.
internal static class NumericFormatCompletion
{
    private static readonly (string Insert, string Detail)[] Entries =
    [
        ("C", "Currency"),
        ("D", "Decimal integer"),
        ("E", "Scientific notation"),
        ("F", "Fixed-point"),
        ("G", "General"),
        ("N", "Number with group separators"),
        ("P", "Percent"),
        ("R", "Round-trip"),
        ("X", "Hexadecimal"),
    ];

    internal static IEnumerable<CompletionItem> GetItems() => FormatItems.From(Entries);
}

// Specifiers for `TimeSpanFormat`.
internal static class TimeSpanFormatCompletion
{
    private static readonly (string Insert, string Detail)[] Entries =
    [
        ("c", "Constant format, invariant"),
        ("g", "General short format"),
        ("G", "General long format"),
        ("dd", "Days"),
        ("hh", "Hours"),
        ("mm", "Minutes"),
        ("ss", "Seconds"),
        ("fff", "Milliseconds"),
    ];

    internal static IEnumerable<CompletionItem> GetItems() => FormatItems.From(Entries);
}

// The formats `GuidFormat` accepts: the letters that select how a GUID is written.
internal static class GuidFormatCompletion
{
    private static readonly (string Insert, string Detail)[] Entries =
    [
        ("D", "32 digits separated by hyphens"),
        ("N", "32 digits, no separators"),
        ("B", "32 digits in braces"),
        ("P", "32 digits in parentheses"),
        ("X", "Four hexadecimal values in braces"),
    ];

    internal static IEnumerable<CompletionItem> GetItems() => FormatItems.From(Entries);
}

// Specifiers for `EnumFormat`: how an enum value is written.
internal static class EnumFormatCompletion
{
    private static readonly (string Insert, string Detail)[] Entries =
    [
        ("G", "Name of the value, or the number if it has none"),
        ("F", "Flags written as names, combined with commas"),
        ("D", "Decimal number"),
        ("X", "Hexadecimal number"),
    ];

    internal static IEnumerable<CompletionItem> GetItems() => FormatItems.From(Entries);
}

// Placeholders for `CompositeFormat`: an indexed hole that takes the argument at that position.
internal static class CompositeFormatCompletion
{
    private static readonly (string Insert, string Detail)[] Entries =
    [
        ("{0}", "First argument"),
        ("{1}", "Second argument"),
        ("{0:N2}", "First argument with two decimals"),
        ("{0,10}", "First argument, right-aligned in ten characters"),
    ];

    internal static IEnumerable<CompletionItem> GetItems() => FormatItems.From(Entries);
}

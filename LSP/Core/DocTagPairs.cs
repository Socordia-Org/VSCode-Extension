namespace Socordia.LSP.Core;

// Finds the name of an open and a closing doc comment tag around an offset.
public static class DocTagPairs
{
    // The spans of the tag names of a start and its end tag, when the offset is inside a start tag's name that has a
    // matching end tag on a `///` line of the same document.
    public static ((int Start, int End) Open, (int Start, int End) Close)? Find(string text, int offset)
    {
        var tags = new List<(string Name, bool IsClosing, int Start, int End)>();

        foreach (var (lineStart, lineEnd) in DocLines(text))
        {
            var line = text[lineStart..lineEnd];
            var docStart = line.IndexOf("///", StringComparison.Ordinal);
            if (docStart < 0)
                continue;

            var index = docStart + 3;
            while (index < line.Length)
            {
                var open = line.IndexOf('<', index);
                if (open < 0)
                    break;

                var closing = open + 1 < line.Length && line[open + 1] == '/';
                var nameStart = open + (closing ? 2 : 1);
                var nameEnd = nameStart;
                while (nameEnd < line.Length && (char.IsLetterOrDigit(line[nameEnd]) || line[nameEnd] is '_' or '-' or '.'))
                    nameEnd++;

                if (nameEnd > nameStart)
                {
                    tags.Add((line[nameStart..nameEnd], closing, lineStart + nameStart, lineStart + nameEnd));
                }

                index = Math.Max(nameEnd, open + 1);
            }
        }

        // Match each start tag with the nearest following end tag of the same name, skipping nested pairs of that name.
        for (var i = 0; i < tags.Count; i++)
        {
            var start = tags[i];
            if (start.IsClosing)
                continue;

            var depth = 0;
            for (var j = i + 1; j < tags.Count; j++)
            {
                var candidate = tags[j];
                if (!string.Equals(candidate.Name, start.Name, StringComparison.Ordinal))
                    continue;

                if (!candidate.IsClosing)
                {
                    depth++;
                    continue;
                }

                if (depth > 0)
                {
                    depth--;
                    continue;
                }

                var inStart = offset >= start.Start && offset <= start.End;
                var inEnd = offset >= candidate.Start && offset <= candidate.End;
                if (inStart || inEnd)
                    return ((start.Start, start.End), (candidate.Start, candidate.End));

                break;
            }
        }

        return null;
    }

    // The start and end offsets of every line of the text, without the line break.
    private static IEnumerable<(int Start, int End)> DocLines(string text)
    {
        var start = 0;
        for (var i = 0; i <= text.Length; i++)
        {
            if (i == text.Length || text[i] == '\n')
            {
                var end = i > start && text[i - 1] == '\r' ? i - 1 : i;
                yield return (start, end);
                start = i + 1;
            }
        }
    }
}

using System.Text;

namespace Socordia.DebugAdapter;

// Debug Adapter Protocol framing over a byte stream. Messages are a Content-Length header followed by a UTF-8 JSON body.
public static class DapProtocol
{
    public static byte[]? ReadMessage(Stream stream)
    {
        var header = new List<byte>();
        while (true)
        {
            var value = stream.ReadByte();
            if (value < 0)
                return null;

            header.Add((byte)value);

            if (header.Count >= 4 && EndsWith(header, "\r\n\r\n"u8) || header.Count >= 2 && EndsWith(header, "\n\n"u8))
                break;
        }

        var text = Encoding.ASCII.GetString(header.ToArray());
        var length = -1;
        foreach (var line in text.Split('\n'))
        {
            var trimmed = line.Trim();
            if (!trimmed.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                continue;

            if (int.TryParse(trimmed["Content-Length:".Length..].Trim(), out var parsed))
                length = parsed;
        }

        if (length < 0)
            return null;

        var body = new byte[length];
        var read = 0;
        while (read < length)
        {
            var count = stream.Read(body, read, length - read);
            if (count <= 0)
                return null;

            read += count;
        }

        return body;
    }

    public static void WriteMessage(Stream stream, byte[] body)
    {
        var header = Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");
        stream.Write(header);
        stream.Write(body);
        stream.Flush();
    }

    private static bool EndsWith(List<byte> buffer, ReadOnlySpan<byte> suffix)
    {
        if (buffer.Count < suffix.Length)
            return false;

        for (var i = 0; i < suffix.Length; i++)
        {
            if (buffer[buffer.Count - suffix.Length + i] != suffix[i])
                return false;
        }

        return true;
    }
}

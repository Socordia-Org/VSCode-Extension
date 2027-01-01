using System.Security.Cryptography;
using System.Text;
using Socordia.CodeAnalysis.Parsing;

namespace Socordia.LSP.Core;

// The texts whose parse the watchdog had to end. A restarted server skips them, so there is no crash loop. The key
// includes the compiler build, so a newer server tries them again.
public sealed class HungFiles(string path)
{
    public static HungFiles Default { get; } = new(Path.Combine(Path.GetTempPath(), "socordia-lsp-hung.txt"));

    private readonly object _gate = new();
    private HashSet<string>? _hashes;

    public static string Hash(string text) => Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes(typeof(Parser).Module.ModuleVersionId + text)));

    public bool Contains(string text)
    {
        lock (_gate)
            return Load().Count > 0 && Load().Contains(Hash(text));
    }

    public void Add(string text)
    {
        lock (_gate)
        {
            if (!Load().Add(Hash(text)))
                return;

            try
            {
                File.AppendAllLines(path, [Hash(text)]);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"Socordia: the hung file could not be recorded: {e.Message}");
            }
        }
    }

    private HashSet<string> Load()
    {
        if (_hashes is not null)
            return _hashes;

        try
        {
            _hashes = File.Exists(path) ? [.. File.ReadAllLines(path)] : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _hashes = [];
        }

        return _hashes;
    }
}

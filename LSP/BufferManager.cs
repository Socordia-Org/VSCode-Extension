using System.Collections.Concurrent;
using OmniSharp.Extensions.LanguageServer.Protocol;
using Socordia.CodeAnalysis.AST;

namespace Socordia.LSP;

public class BufferManager
{
    private readonly ConcurrentDictionary<DocumentUri, CompilationUnit> _buffers = new();

    // The editor's text is kept even when the document cannot be parsed, so completion on incomplete input such
    // as `import ` still works.
    private readonly ConcurrentDictionary<DocumentUri, string> _texts = new();

    public CompilationUnit? GetBuffer(DocumentUri documentPath)
    {
        return _buffers.TryGetValue(documentPath, out var buffer) ? buffer : null;
    }

    public string? GetText(DocumentUri documentPath)
    {
        return _texts.TryGetValue(documentPath, out var text) ? text : null;
    }

    public void SetText(DocumentUri documentPath, string text)
    {
        _texts[documentPath] = text;
    }

    public void AddOrUpdateBuffer(DocumentUri documentPath, CompilationUnit buffer)
    {
        _buffers.AddOrUpdate(documentPath, buffer, (_, _) => buffer);
    }

    public void Remove(DocumentUri documentPath)
    {
        _buffers.Remove(documentPath, out _);
        _texts.TryRemove(documentPath, out _);
    }

    // Drops the tree but keeps the text, for input the parser cannot handle yet.
    public void RemoveBuffer(DocumentUri documentPath)
    {
        _buffers.Remove(documentPath, out _);
    }

    public IEnumerable<CompilationUnit> GetBuffers()
    {
        return _buffers.Values;
    }

    // Every document the editor has open, including those whose text cannot be parsed yet.
    public IEnumerable<DocumentUri> OpenUris()
    {
        return _texts.Keys;
    }
}
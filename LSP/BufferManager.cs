using System.Collections.Concurrent;
using OmniSharp.Extensions.LanguageServer.Protocol;
using Socordia.CodeAnalysis.AST;

namespace Socordia.LSP;

public class BufferManager
{
    private readonly ConcurrentDictionary<DocumentUri, CompilationUnit> _buffers = new();

    public CompilationUnit? GetBuffer(DocumentUri documentPath)
    {
        return _buffers.TryGetValue(documentPath, out var buffer) ? buffer : null;
    }

    public void AddOrUpdateBuffer(DocumentUri documentPath, CompilationUnit buffer)
    {
        _buffers.AddOrUpdate(documentPath, buffer, (_, _) => buffer);
    }

    public void Remove(DocumentUri documentPath)
    {
        _buffers.Remove(documentPath, out _);
    }

    public IEnumerable<CompilationUnit> GetBuffers()
    {
        return _buffers.Values;
    }
}
using System.Collections.Concurrent;
using OmniSharp.Extensions.LanguageServer.Protocol;
using Socordia.CodeAnalysis.AST;

namespace Socordia.LSP;

public class BufferManager
{
    private readonly ConcurrentDictionary<DocumentUri, CompilationUnit> _buffers = new();

    // Watched disk changes never overwrite the editor overlay, even if its text has no parsed tree.
    private readonly ConcurrentDictionary<DocumentUri, CompilationUnit> _diskBuffers = new();

    // The editor's text is kept even when the document cannot be parsed, so completion on incomplete input such
    // as `import ` still works.
    private readonly ConcurrentDictionary<DocumentUri, string> _texts = new();

    private long _version;

    // Bumped on every buffer or text change. Completion caches key on this value, so any edit invalidates them
    // without having to compare the whole project's text.
    public long Version => Interlocked.Read(ref _version);

    private void BumpVersion() => Interlocked.Increment(ref _version);

    public CompilationUnit? GetBuffer(DocumentUri documentPath)
    {
        if (_buffers.TryGetValue(documentPath, out var buffer))
            return buffer;

        return _texts.ContainsKey(documentPath) ? null : _diskBuffers.GetValueOrDefault(documentPath);
    }

    internal void SetDiskBuffer(DocumentUri uri, CompilationUnit? buffer)
    {
        if (buffer is not null)
            _diskBuffers[uri] = buffer;
        else if (!_diskBuffers.TryRemove(uri, out _))
            return;

        BumpVersion();
    }

    public string? GetText(DocumentUri documentPath)
    {
        return _texts.TryGetValue(documentPath, out var text) ? text : null;
    }

    public void SetText(DocumentUri documentPath, string text)
    {
        _texts[documentPath] = text;
        BumpVersion();
    }

    public void AddOrUpdateBuffer(DocumentUri documentPath, CompilationUnit buffer)
    {
        _buffers.AddOrUpdate(documentPath, buffer, (_, _) => buffer);
        BumpVersion();
    }

    public void Remove(DocumentUri documentPath)
    {
        _buffers.Remove(documentPath, out _);
        _texts.TryRemove(documentPath, out _);
        _virtual.TryRemove(documentPath, out _);
        BumpVersion();
    }

    // Drops the tree but keeps the text, for input the parser cannot handle yet.
    public void RemoveBuffer(DocumentUri documentPath)
    {
        _buffers.Remove(documentPath, out _);
        BumpVersion();
    }

    // A read-only declaration document of a referenced type. It is kept for goto definition only, so the searches over
    // all buffers never see its declarations.
    private readonly ConcurrentDictionary<DocumentUri, bool> _virtual = new();

    public void MarkVirtual(DocumentUri documentPath) => _virtual[documentPath] = true;

    public bool IsVirtual(DocumentUri documentPath) => _virtual.ContainsKey(documentPath);

    public IEnumerable<CompilationUnit> GetBuffers()
    {
        var overlays = _buffers.ToArray();
        var shadowed = overlays.Select(pair => pair.Key).Concat(_texts.Keys).ToHashSet();
        return overlays.Where(pair => !_virtual.ContainsKey(pair.Key)).Select(pair => pair.Value)
            .Concat(_diskBuffers.Where(pair => !shadowed.Contains(pair.Key) && !_virtual.ContainsKey(pair.Key))
                .Select(pair => pair.Value));
    }

    // Every document the editor has open, including those whose text cannot be parsed yet.
    public IEnumerable<DocumentUri> OpenUris()
    {
        return _texts.Keys;
    }
}
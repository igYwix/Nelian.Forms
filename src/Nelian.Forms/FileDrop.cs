using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Nelian.Forms;

/// <summary>
/// A file dropped on a control or form with "allowDrop": name, size and type at once; the content is
/// read from the page when asked (the page does not expose the file's path).
/// </summary>
public sealed class DroppedFile
{
    private readonly Form _form;
    private readonly int _drop, _index;

    internal DroppedFile(Form form, int drop, int index, JsonElement info)
    {
        _form = form; _drop = drop; _index = index;
        Name = info.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
        Size = info.TryGetProperty("size", out var s) && s.TryGetInt64(out long l) ? l : 0;
        ContentType = info.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "";
        LastModified = info.TryGetProperty("modified", out var m) && m.TryGetInt64(out long ms) ? DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime : DateTime.MinValue;
    }

    public string Name { get; }
    public long Size { get; }

    /// <summary>MIME type when the system knows it ("image/png"), else "".</summary>
    public string ContentType { get; }
    public DateTime LastModified { get; }

    public string Extension => Path.GetExtension(Name);

    public Task<byte[]> ReadAllBytesAsync(CancellationToken cancellation = default) => _form.ReadDroppedAsync(_drop, _index, cancellation);

    public async Task<string> ReadAllTextAsync(Encoding? encoding = null, CancellationToken cancellation = default)
    {
        var bytes = await ReadAllBytesAsync(cancellation).ConfigureAwait(false);
        using var r = new StreamReader(new MemoryStream(bytes), encoding ?? Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return await r.ReadToEndAsync(cancellation).ConfigureAwait(false);
    }

    /// <summary>Writes the file's content to path (e.g. into the app's data folder).</summary>
    public async Task SaveAsAsync(string path, CancellationToken cancellation = default) =>
        await File.WriteAllBytesAsync(path, await ReadAllBytesAsync(cancellation).ConfigureAwait(false), cancellation).ConfigureAwait(false);

    public override string ToString() => $"{Name} ({Size} bytes)";
}

/// <summary>DragDrop: files and/or text dropped (WinForms: e.Data.GetData(DataFormats.FileDrop)).</summary>
public sealed class FileDropEventArgs : UiEventArgs
{
    internal FileDropEventArgs(Form form, Control? sender, JsonElement data, CancellationToken token) : base(sender, "DragDrop", data, token)
    {
        var list = new List<DroppedFile>();
        if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("drop", out var d) && d.TryGetInt32(out int drop) && data.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Array)
        {
            int i = 0;
            foreach (var f in files.EnumerateArray()) list.Add(new DroppedFile(form, drop, i++, f));
        }
        Files = list;
        Text = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
    }

    public IReadOnlyList<DroppedFile> Files { get; }

    /// <summary>Dropped text (a selection or a link), if any.</summary>
    public string? Text { get; }

    public bool HasFiles => Files.Count > 0;
}

/// <summary>Collects a file's content from the page in chunks.</summary>
internal sealed class FileReads
{
    private readonly ConcurrentDictionary<int, (TaskCompletionSource<byte[]> Done, MemoryStream Data)> _pending = new();
    private int _cid;

    public (int Cid, Task<byte[]> Task) Start()
    {
        int cid = Interlocked.Increment(ref _cid);
        var tcs = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[cid] = (tcs, new MemoryStream());
        return (cid, tcs.Task);
    }

    public void Chunk(JsonElement r)
    {
        int cid = r.GetProperty("cid").GetInt32();
        if (!_pending.TryGetValue(cid, out var p)) return;
        if (r.TryGetProperty("error", out var err) && err.ValueKind == JsonValueKind.String)
        {
            _pending.TryRemove(cid, out _);
            p.Done.TrySetException(new IOException(err.GetString()));
            return;
        }
        if (r.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.String)
        {
            var bytes = Convert.FromBase64String(data.GetString()!);
            p.Data.Write(bytes, 0, bytes.Length);
        }
        if (r.TryGetProperty("last", out var last) && last.ValueKind == JsonValueKind.True)
        {
            _pending.TryRemove(cid, out _);
            p.Done.TrySetResult(p.Data.ToArray());
        }
    }

    public void Cancel(int cid) { if (_pending.TryRemove(cid, out var p)) p.Done.TrySetCanceled(); }

    public void FailAll() { foreach (var k in _pending.Keys) if (_pending.TryRemove(k, out var p)) p.Done.TrySetException(new ObjectDisposedException("Form")); }
}

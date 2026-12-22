using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Xunit;

namespace Nelian.Forms.Tests;

[Collection("dispatcher")]
public class FileDropTests
{
    public FileDropTests() => UiDispatcher.InlineForTests = true;

    private static (HostForm F, FakeHost H) Start()
    {
        var f = new HostForm();
        var h = new FakeHost();
        f.Attach(h);
        f.BeginRender();
        f.OnMessage("""{"t":"ready","w":600,"h":400}""");
        return (f, h);
    }

    private static object Drop(int drop = 1) => new { drop, files = new[] { new { name = "notes.txt", size = 11, type = "text/plain", modified = 1766275200000L } }, text = (string?)null };

    [Fact]
    public async Task ControlDrop_ListsFiles_AndReadsContentInChunks()
    {
        var (f, h) = Start();
        f.pnl.AllowDrop = true;
        FileDropEventArgs? got = null;
        f.pnl.DragDrop += (_, e) => got = e;
        Assert.Contains(h.Of("listen"), m => (string?)m["ev"] == "pnl:DragDrop");
        f.OnMessage(JsonSerializer.Serialize(new { t = "evt", id = "pnl", ev = "DragDrop", cid = 1, data = Drop() }));
        Assert.NotNull(got);
        var file = Assert.Single(got!.Files);
        Assert.Equal(("notes.txt", 11L, ".txt"), (file.Name, file.Size, file.Extension));

        var read = file.ReadAllTextAsync();
        var req = h.Of("readfile").Single();
        int cid = (int)req["cid"]!;
        Assert.Equal(0, (int)req["index"]!);
        f.OnMessage(JsonSerializer.Serialize(new { t = "filechunk", cid, data = Convert.ToBase64String(Encoding.UTF8.GetBytes("hello ")), last = false }));
        f.OnMessage(JsonSerializer.Serialize(new { t = "filechunk", cid, data = Convert.ToBase64String(Encoding.UTF8.GetBytes("world")), last = true }));
        Assert.Equal("hello world", await read);

        var bad = file.ReadAllBytesAsync();
        f.OnMessage(JsonSerializer.Serialize(new { t = "filechunk", cid = (int)h.Of("readfile").Last()["cid"]!, error = "gone", last = true }));
        await Assert.ThrowsAsync<IOException>(() => bad);
    }

    [Fact]
    public void FormDrop_AndText()
    {
        var (f, h) = Start();
        f.AllowDrop = true;
        Assert.Contains(h.Of("formdrop"), m => (bool)m["on"]!);
        string? text = null;
        f.DragDrop += (_, e) => text = e.Text;
        f.OnMessage(JsonSerializer.Serialize(new { t = "evt", id = "", ev = "DragDrop", cid = 1, data = new { drop = 2, files = Array.Empty<object>(), text = "https://nelianclient.com" } }));
        Assert.Equal("https://nelianclient.com", text);
    }

    [Fact]
    public void Generator_DragDropArgs()
    {
        const string schema = """{ "form": "T.F", "allowDrop": true, "events": { "DragDrop": "OnFormDrop" }, "controls": [ { "id": "pnl", "type": "Panel", "allowDrop": true, "events": { "DragDrop": "OnDrop" } } ] }""";
        const string code = """
            using Nelian.Forms;
            namespace T;
            public partial class F
            {
                private async System.Threading.Tasks.Task OnDrop(FileDropEventArgs e) { foreach (var f in e.Files) await f.ReadAllBytesAsync(); }
                private void OnFormDrop(FileDropEventArgs e) { }
            }
            """;
        var r = GeneratorHarness.Run(schema, code);
        Assert.Empty(r.Errors);
        Assert.DoesNotContain(r.GeneratorDiagnostics, d => d.Severity >= DiagnosticSeverity.Warning);
    }
}

[Collection("dispatcher")]
public class WindowOptionTests
{
    public WindowOptionTests() => UiDispatcher.InlineForTests = true;

    [Fact]
    public void Options_ReachTheHost()
    {
        var f = new HostForm();
        var h = new FakeHost();
        f.Attach(h);
        f.MaximizeBox = false;
        f.ShowInTaskbar = false;
        f.Opacity = 0.9;
        Assert.Equal((true, false, false, 0.9), h.Options);
        Assert.False(f.MaximizeBox);
        f.Opacity = 3;
        Assert.Equal(1, f.Opacity);
    }
}

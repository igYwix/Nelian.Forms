using System.Text.Json;
using Xunit;

namespace Nelian.Forms.Tests;

[Collection("dispatcher")]
public class PickerDialogTests
{
    public PickerDialogTests() => UiDispatcher.InlineForTests = true;

    private static (GalleryForm F, FakeHost H) Start()
    {
        var f = new GalleryForm();
        var h = new FakeHost();
        f.Attach(h);
        f.BeginRender();
        f.OnMessage("""{"t":"ready","w":600,"h":400}""");
        return (f, h);
    }

    private static void Answer(Form f, FakeHost h, string? value)
    {
        int cid = (int)h.Of("dialog").Last()["cid"]!;
        f.OnMessage(JsonSerializer.Serialize(new { t = "dialogResult", cid, value }));
    }

    [Fact]
    public async Task ColorDialog_ReturnsThePickedColour()
    {
        var (f, h) = Start();
        var dlg = new ColorDialog { Color = "#112233" };
        var task = dlg.ShowDialogAsync(f);
        var spec = h.Of("dialog").Last();
        Assert.Equal("color", (string?)spec["kind"]);
        Assert.Equal("#112233", (string?)spec["value"]);
        Answer(f, h, "#e5534b");
        Assert.Equal(DialogResult.OK, await task);
        Assert.Equal("#e5534b", dlg.Color);
        Assert.Equal(0xe5, dlg.ColorValue.R);

        var again = dlg.ShowDialogAsync(f);
        Answer(f, h, "Cancel");
        Assert.Equal(DialogResult.Cancel, await again);
        Assert.Equal("#e5534b", dlg.Color);
    }

    [Fact]
    public async Task FontDialog_ReturnsFamilySizeStyle_AndListsInstalledFonts()
    {
        var (f, h) = Start();
        var dlg = new FontDialog { FontFamily = "Arial", FontSize = 12 };
        var task = dlg.ShowDialogAsync(f);
        var spec = h.Of("dialog").Last();
        Assert.Equal("font", (string?)spec["kind"]);
        Assert.NotEmpty(spec["families"]!.AsArray());
        Answer(f, h, """{"family":"Consolas","size":18,"bold":true,"italic":false}""");
        Assert.Equal(DialogResult.OK, await task);
        Assert.Equal(("Consolas", 18d, true, false), (dlg.FontFamily, dlg.FontSize, dlg.Bold, dlg.Italic));
        dlg.ApplyTo(f.btnOk);
        Assert.Equal("Consolas", f.btnOk.FontFamily);
        Assert.True(f.btnOk.FontBold);
        Assert.DoesNotContain(InstalledFonts.Families(), n => n.Contains("(TrueType)"));
    }

    [Fact]
    public void Clipboard_RoundTrip_RestoresWhatWasThere()
    {
        if (!OperatingSystem.IsWindows()) return;
        string before = Clipboard.GetText();
        try
        {
            Clipboard.SetText("nelian-forms ✓ ğüş");
            Assert.Equal("nelian-forms ✓ ğüş", Clipboard.GetText());
            Assert.True(Clipboard.ContainsText());
        }
        finally { Clipboard.SetText(before); }
    }
}

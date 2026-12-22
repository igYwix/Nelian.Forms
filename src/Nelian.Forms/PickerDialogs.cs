using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Nelian.Forms;

/// <summary>Picks a colour (in-page dialog, like WinForms' ColorDialog). Color is "#rrggbb".</summary>
public sealed class ColorDialog
{
    public string Color { get; set; } = "#6F5FD0";

    /// <summary>Dialog title (null = "Color" / "Renk").</summary>
    public string? Title { get; set; }

    public System.Drawing.Color ColorValue => System.Drawing.ColorTranslator.FromHtml(Color);

    public async Task<DialogResult> ShowDialogAsync(Form owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var spec = new JsonObject
        {
            ["kind"] = "color",
            ["title"] = Title ?? (Tr() ? "Renk" : "Color"),
            ["value"] = Color,
            ["buttons"] = Buttons(),
            ["escape"] = "Cancel",
        };
        string? r = await owner.DialogAsync(spec).ConfigureAwait(true);
        if (r == null || r == "Cancel") return DialogResult.Cancel;
        Color = r;
        return DialogResult.OK;
    }

    internal static bool Tr() => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr";

    internal static JsonArray Buttons() => new(
        new JsonObject { ["label"] = MessageBox.ButtonText.GetValueOrDefault(DialogResult.OK, "OK"), ["value"] = "OK", ["kind"] = "pri" },
        new JsonObject { ["label"] = MessageBox.ButtonText.GetValueOrDefault(DialogResult.Cancel, "Cancel"), ["value"] = "Cancel" });
}

/// <summary>Picks a font family, size and style (in-page dialog, like WinForms' FontDialog).</summary>
public sealed class FontDialog
{
    public string FontFamily { get; set; } = "Segoe UI";
    public double FontSize { get; set; } = 14;
    public bool Bold { get; set; }
    public bool Italic { get; set; }
    public string? Title { get; set; }

    /// <summary>Families to offer (null = the installed ones).</summary>
    public IReadOnlyList<string>? Families { get; set; }

    public async Task<DialogResult> ShowDialogAsync(Form owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var families = Families ?? InstalledFonts.Families();
        var spec = new JsonObject
        {
            ["kind"] = "font",
            ["title"] = Title ?? (ColorDialog.Tr() ? "Yazı tipi" : "Font"),
            ["value"] = new JsonObject { ["family"] = FontFamily, ["size"] = FontSize, ["bold"] = Bold, ["italic"] = Italic },
            ["families"] = new JsonArray(families.Select(f => (JsonNode?)JsonValue.Create(f)).ToArray()),
            ["labels"] = new JsonObject
            {
                ["size"] = ColorDialog.Tr() ? "Boyut" : "Size",
                ["bold"] = ColorDialog.Tr() ? "Kalın" : "Bold",
                ["italic"] = ColorDialog.Tr() ? "İtalik" : "Italic",
                ["search"] = ColorDialog.Tr() ? "Ara" : "Search",
                ["sample"] = "AaBbÇçĞğİıÖöŞşÜü 123",
            },
            ["buttons"] = ColorDialog.Buttons(),
            ["escape"] = "Cancel",
        };
        string? r = await owner.DialogAsync(spec).ConfigureAwait(true);
        if (r == null || r == "Cancel") return DialogResult.Cancel;
        try
        {
            using var doc = JsonDocument.Parse(r);
            var o = doc.RootElement;
            FontFamily = o.GetProperty("family").GetString() ?? FontFamily;
            FontSize = o.GetProperty("size").GetDouble();
            Bold = o.GetProperty("bold").GetBoolean();
            Italic = o.GetProperty("italic").GetBoolean();
        }
        catch (Exception) { return DialogResult.Cancel; }
        return DialogResult.OK;
    }

    /// <summary>Applies the chosen font to a control's style.</summary>
    public void ApplyTo(Control control)
    {
        control.FontFamily = FontFamily;
        control.FontSize = FontSize;
        control.FontBold = Bold;
        control.SetStyle("fontStyle", Italic ? "italic" : null);
    }
}

/// <summary>Installed font family names (Windows registry, fc-list on Linux, a common list elsewhere).</summary>
public static class InstalledFonts
{
    private static IReadOnlyList<string>? _cache;

    public static IReadOnlyList<string> Families()
    {
        if (_cache != null) return _cache;
        var set = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
        try
        {
            if (OperatingSystem.IsWindows())
            {
                foreach (var hive in new[] { Microsoft.Win32.Registry.LocalMachine, Microsoft.Win32.Registry.CurrentUser })
                    using (var k = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts"))
                        foreach (var name in k?.GetValueNames() ?? Array.Empty<string>())
                            set.Add(Family(name));
            }
            else if (OperatingSystem.IsLinux())
            {
                var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("fc-list", ": family") { RedirectStandardOutput = true, UseShellExecute = false });
                string output = p?.StandardOutput.ReadToEnd() ?? "";
                p?.WaitForExit(3000);
                foreach (var line in output.Split('\n'))
                    if (line.Split(',')[0].Trim() is { Length: > 0 } f) set.Add(f);
            }
        }
        catch (Exception) { }
        if (set.Count == 0)
            foreach (var f in new[] { "Arial", "Calibri", "Cambria", "Consolas", "Courier New", "Georgia", "Helvetica", "Menlo", "Segoe UI", "SF Pro Text", "Tahoma", "Times New Roman", "Trebuchet MS", "Verdana" })
                set.Add(f);
        set.RemoveWhere(f => f.Length == 0 || f.StartsWith('@'));
        return _cache = set.ToList();
    }

    /// <summary>"Segoe UI Bold Italic (TrueType)" -> "Segoe UI".</summary>
    private static string Family(string registryName)
    {
        string n = registryName;
        int paren = n.IndexOf(" (", StringComparison.Ordinal);
        if (paren > 0) n = n[..paren];
        n = n.Split(" & ")[0];
        foreach (var style in new[] { " Bold Italic", " Bold Oblique", " Semibold Italic", " Light Italic", " Italic", " Oblique", " Bold", " Semibold", " SemiBold", " Light", " Semilight", " SemiLight", " Black", " Medium", " Thin", " ExtraLight", " ExtraBold", " Condensed", " Regular" })
            if (n.EndsWith(style, StringComparison.OrdinalIgnoreCase)) n = n[..^style.Length];
        return n.Trim();
    }
}

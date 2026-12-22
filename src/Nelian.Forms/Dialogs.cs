using System.Globalization;
using System.Text.Json.Nodes;
using Nelian.Forms.Hosting;

namespace Nelian.Forms;

/// <summary>
/// Message box shown inside the owner's window (Fluent ContentDialog look, keyboard friendly).
/// Async because the UI thread must keep running: <c>if (await MessageBox.ShowAsync(this, "Delete?", "", MessageBoxButtons.YesNo) == DialogResult.Yes)</c>.
/// </summary>
public static class MessageBox
{
    /// <summary>Button texts; Turkish when the UI culture is Turkish, otherwise English. Assign to customise.</summary>
    public static Dictionary<DialogResult, string> ButtonText { get; set; } = DefaultTexts();

    public static Task<DialogResult> ShowAsync(Form owner, string text, string? caption = null,
        MessageBoxButtons buttons = MessageBoxButtons.OK, MessageBoxIcon icon = MessageBoxIcon.None,
        MessageBoxDefaultButton defaultButton = MessageBoxDefaultButton.Button1)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var results = buttons switch
        {
            MessageBoxButtons.OKCancel => new[] { DialogResult.OK, DialogResult.Cancel },
            MessageBoxButtons.AbortRetryIgnore => new[] { DialogResult.Abort, DialogResult.Retry, DialogResult.Ignore },
            MessageBoxButtons.YesNoCancel => new[] { DialogResult.Yes, DialogResult.No, DialogResult.Cancel },
            MessageBoxButtons.YesNo => new[] { DialogResult.Yes, DialogResult.No },
            MessageBoxButtons.RetryCancel => new[] { DialogResult.Retry, DialogResult.Cancel },
            _ => new[] { DialogResult.OK },
        };
        // Esc: Cancel if there is one; for Yes/No and Abort/Retry/Ignore, Esc does nothing (as in WinForms).
        var escape = results.Contains(DialogResult.Cancel) ? DialogResult.Cancel : results.Length == 1 ? results[0] : DialogResult.None;
        var spec = new JsonObject
        {
            ["title"] = caption != null ? Application.Translate(caption) : owner.Title,
            ["text"] = Application.Translate(text),
            ["icon"] = icon == MessageBoxIcon.None ? null : icon.ToString().ToLowerInvariant(),
            ["focus"] = Math.Min((int)defaultButton, results.Length - 1),
            ["escape"] = escape == DialogResult.None ? null : escape.ToString(),
            ["buttons"] = new JsonArray(results.Select((r, i) => (JsonNode?)new JsonObject
            {
                ["label"] = ButtonText.TryGetValue(r, out var l) ? l : r.ToString(),
                ["value"] = r.ToString(),
                ["kind"] = i == 0 ? "pri" : null,
            }).ToArray()),
        };
        return owner.DialogAsync(spec).ContinueWith(t =>
            Enum.TryParse<DialogResult>(t.Result, out var r) ? r : (escape == DialogResult.None ? results[^1] : escape),
            TaskScheduler.Default);
    }

    internal static JsonObject Labels()
    {
        var o = new JsonObject();
        foreach (var (k, v) in ButtonText) o[k.ToString()] = v;
        return o;
    }

    private static Dictionary<DialogResult, string> DefaultTexts() =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr"
            ? new() { [DialogResult.OK] = "Tamam", [DialogResult.Cancel] = "İptal", [DialogResult.Yes] = "Evet", [DialogResult.No] = "Hayır", [DialogResult.Abort] = "Durdur", [DialogResult.Retry] = "Yeniden dene", [DialogResult.Ignore] = "Yoksay" }
            : new() { [DialogResult.OK] = "OK", [DialogResult.Cancel] = "Cancel", [DialogResult.Yes] = "Yes", [DialogResult.No] = "No", [DialogResult.Abort] = "Abort", [DialogResult.Retry] = "Retry", [DialogResult.Ignore] = "Ignore" };
}

/// <summary>Base of the native file dialogs. Filter uses WinForms syntax: "Images|*.png;*.jpg|All files|*.*".</summary>
public abstract class FileDialog
{
    public string Title { get; set; } = "";
    public string Filter { get; set; } = "";
    public string InitialDirectory { get; set; } = "";
    public string FileName { get; set; } = "";

    public abstract DialogResult ShowDialog(Form? owner = null);

    internal (string Name, string[] Extensions)[] ParsedFilter()
    {
        var parts = Filter.Split('|');
        var list = new List<(string, string[])>();
        for (int i = 0; i + 1 < parts.Length; i += 2)
            list.Add((parts[i], parts[i + 1].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)));
        return list.ToArray();
    }

    internal string? StartPath() =>
        InitialDirectory.Length > 0 ? InitialDirectory
        : FileName.Length > 0 && Path.GetDirectoryName(FileName) is { Length: > 0 } dir ? dir
        : null;
}

public sealed class OpenFileDialog : FileDialog
{
    public bool Multiselect { get; set; }

    public string[] FileNames { get; private set; } = Array.Empty<string>();

    public override DialogResult ShowDialog(Form? owner = null)
    {
        var files = PhotinoFormHost.WindowFor(owner).ShowOpenFile(Title.Length > 0 ? Title : "Open", StartPath(), Multiselect, ParsedFilter());
        if (files is not { Length: > 0 }) return DialogResult.Cancel;
        FileNames = files;
        FileName = files[0];
        return DialogResult.OK;
    }
}

public sealed class SaveFileDialog : FileDialog
{
    /// <summary>Added when the user types a name without an extension, e.g. "txt".</summary>
    public string DefaultExt { get; set; } = "";

    public override DialogResult ShowDialog(Form? owner = null)
    {
        string? start = StartPath();
        if (FileName.Length > 0) start = start == null ? FileName : Path.Combine(start, Path.GetFileName(FileName));
        var file = PhotinoFormHost.WindowFor(owner).ShowSaveFile(Title.Length > 0 ? Title : "Save", start, ParsedFilter());
        if (string.IsNullOrEmpty(file)) return DialogResult.Cancel;
        if (DefaultExt.Length > 0 && Path.GetExtension(file).Length == 0) file += "." + DefaultExt.TrimStart('.');
        FileName = file;
        return DialogResult.OK;
    }
}

public sealed class FolderBrowserDialog
{
    public string Description { get; set; } = "";
    public string SelectedPath { get; set; } = "";

    public DialogResult ShowDialog(Form? owner = null)
    {
        var dirs = PhotinoFormHost.WindowFor(owner).ShowOpenFolder(Description.Length > 0 ? Description : "Select folder", SelectedPath.Length > 0 ? SelectedPath : null, false);
        if (dirs is not { Length: > 0 }) return DialogResult.Cancel;
        SelectedPath = dirs[0];
        return DialogResult.OK;
    }
}

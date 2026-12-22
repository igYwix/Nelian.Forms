using Nelian.Forms.Schema;

namespace Nelian.Forms.Hosting;

/// <summary>
/// Debug builds: watches the form's *.pui.json and pushes the new layout into the running window.
/// Handlers still need a build; controls added here get C# fields after the next one.
/// </summary>
internal sealed class HotReload : IDisposable
{
    private readonly Form _form;
    private readonly string _path;
    private readonly FileSystemWatcher _watcher;
    private System.Threading.Timer? _debounce;
    private string? _last;

    private HotReload(Form form, string path)
    {
        _form = form;
        _path = path;
        try { _last = File.ReadAllText(path); } catch { }
        _watcher = new FileSystemWatcher(Path.GetDirectoryName(path)!, Path.GetFileName(path))
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName,
        };
        _watcher.Changed += (_, _) => Kick();
        _watcher.Created += (_, _) => Kick();
        _watcher.Renamed += (_, _) => Kick();   // editors that save via a temp file
        _watcher.EnableRaisingEvents = true;
    }

    public static HotReload? TryStart(Form form, string? path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path) || Environment.GetEnvironmentVariable("NELIAN_FORMS_HOTRELOAD") == "0")
            return null;
        try { return new HotReload(form, path); }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[Nelian.Forms] Hot reload unavailable: " + ex.Message);
            return null;
        }
    }

    private void Kick()
    {
        _debounce?.Dispose();
        _debounce = new System.Threading.Timer(_ => Reload(), null, 120, Timeout.Infinite);
    }

    private void Reload()
    {
        string? text = null;
        for (int i = 0; i < 5 && text == null; i++)
        {
            try { text = File.ReadAllText(_path); }
            catch (IOException) { Thread.Sleep(60); }   // still being written
        }
        if (text == null || text == _last) return;
        _last = text;

        var model = SchemaValidator.Validate(text);
        if (model.HasErrors)
        {
            var first = model.Diagnostics.First(d => d.Severity == Severity.Error);
            Console.Error.WriteLine($"[Nelian.Forms] Hot reload skipped, {Path.GetFileName(_path)}: {first}");
            return;
        }

        try
        {
            var schema = Form.ParseSchema(text);
            UiDispatcher.Post(() => _form.ReloadSchema(schema));
            Console.Error.WriteLine($"[Nelian.Forms] Hot reload: {Path.GetFileName(_path)}");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("[Nelian.Forms] Hot reload failed: " + ex.Message);
        }
    }

    public void Dispose()
    {
        _watcher.Dispose();
        _debounce?.Dispose();
    }
}

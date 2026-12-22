using System.Collections;
using System.Text.Json.Nodes;

namespace Nelian.Forms;

/// <summary>
/// Controls of a form or a container, like WinForms' Control.ControlCollection: Add/Remove create and
/// destroy controls at run time. A form's collection is keyed by every control's page id (all of them,
/// "card1.lblName" for controls inside a user control); a container's holds its direct children.
/// </summary>
public sealed class ControlCollection : IReadOnlyDictionary<string, Control>
{
    private readonly Form _form;
    private readonly Control? _owner;   // null = the form

    internal ControlCollection(Form form, Control? owner) { _form = form; _owner = owner; }

    private IEnumerable<KeyValuePair<string, Control>> Items =>
        _owner == null ? _form.Registry : _form.Registry.Where(p => p.Value.ParentId == _owner.PageId);

    /// <summary>Adds a control (new Button("btnSave") { Text = "Save", X = 16, Y = 16 }) at the end, or at index.</summary>
    public void Add(Control control, int index = -1) => _form.AddControl(control, _owner, index);

    public void AddRange(params Control[] controls) { foreach (var c in controls) Add(c); }

    /// <summary>Removes the control (and what it contains) from the form and the page.</summary>
    public bool Remove(Control control)
    {
        if (control.Form != _form || (_owner != null && control.ParentId != _owner.PageId)) return false;
        _form.RemoveControl(control);
        return true;
    }

    public void RemoveByKey(string id) { if (TryGetValue(id, out var c)) Remove(c); }

    /// <summary>Removes the controls added here (all of a container's children).</summary>
    public void Clear() { foreach (var c in Items.Select(p => p.Value).Where(c => _owner != null || c.ParentId == null).ToList()) _form.RemoveControl(c); }

    public Control this[string key] => TryGetValue(key, out var c) ? c : throw new KeyNotFoundException($"No control '{key}'");
    public IEnumerable<string> Keys => Items.Select(p => p.Key);
    public IEnumerable<Control> Values => Items.Select(p => p.Value);
    public int Count => Items.Count();

    public bool ContainsKey(string key) => TryGetValue(key, out _);

    public bool TryGetValue(string key, out Control value)
    {
        // A container accepts its children's own ids too ("lblName" in card1 = "card1.lblName").
        foreach (var p in Items)
            if (p.Key == key || (_owner != null && p.Value.Id == key)) { value = p.Value; return true; }
        value = null!;
        return false;
    }

    public IEnumerator<KeyValuePair<string, Control>> GetEnumerator() => Items.ToList().GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

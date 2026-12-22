using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;

namespace Nelian.Forms;

/// <summary>
/// Ties a control property to a property of an object, like WinForms' Binding:
/// txtName.DataBindings.Add("Text", person, "Name"). The control shows the object's value (and follows it
/// when the object raises INotifyPropertyChanged); what the user types goes back to the object.
/// </summary>
public sealed class Binding
{
    private readonly PropertyInfo _controlProp;
    private INotifyPropertyChanged? _watched;
    private bool _pushing;

    internal Binding(Control control, string propertyName, object dataSource, string dataMember)
    {
        Control = control;
        PropertyName = propertyName;
        DataSource = dataSource;
        DataMember = dataMember;
        _controlProp = control.GetType().GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance)
            ?? throw new ArgumentException($"{control.TypeName} has no property '{propertyName}'", nameof(propertyName));
        if (!_controlProp.CanWrite) throw new ArgumentException($"{control.TypeName}.{propertyName} is read-only", nameof(propertyName));
        Watch();
        ReadValue();
    }

    public Control Control { get; }
    public string PropertyName { get; }
    public object DataSource { get; }

    /// <summary>Property path on the data source ("Name", "Address.City").</summary>
    public string DataMember { get; }

    /// <summary>For text: a .NET format string ("N2", "yyyy-MM-dd") applied when showing the value.</summary>
    public string? FormatString { get; set; }

    /// <summary>The page key of the bound property ("Text" -> "text").</summary>
    internal string Key => char.ToLowerInvariant(PropertyName[0]) + PropertyName[1..];

    /// <summary>Object -> control.</summary>
    public void ReadValue()
    {
        if (_pushing) return;
        var (owner, prop) = Resolve();
        if (prop == null) return;
        object? v = prop.GetValue(owner);
        if (_controlProp.PropertyType == typeof(string) && v is IFormattable f && FormatString != null)
            v = f.ToString(FormatString, CultureInfo.CurrentCulture);
        _controlProp.SetValue(Control, Convert(v, _controlProp.PropertyType));
    }

    /// <summary>Control -> object (after the user changed the control).</summary>
    public void WriteValue()
    {
        var (owner, prop) = Resolve();
        if (prop == null || !prop.CanWrite || owner == null) return;
        object? v = _controlProp.GetValue(Control);
        object? converted;
        try { converted = Convert(v, prop.PropertyType); }
        catch (Exception) { return; }   // "12a" into an int: keep the object as it was
        _pushing = true;
        try { prop.SetValue(owner, converted); }
        finally { _pushing = false; }
    }

    private (object? Owner, PropertyInfo? Prop) Resolve()
    {
        object? owner = DataSource;
        var parts = DataMember.Split('.');
        for (int i = 0; i < parts.Length; i++)
        {
            if (owner == null) return (null, null);
            var p = owner.GetType().GetProperty(parts[i], BindingFlags.Public | BindingFlags.Instance);
            if (p == null) throw new ArgumentException($"{owner.GetType().Name} has no property '{parts[i]}'");
            if (i == parts.Length - 1) return (owner, p);
            owner = p.GetValue(owner);
        }
        return (null, null);
    }

    private void Watch()
    {
        // The object that owns the last property in the path.
        var (owner, _) = Resolve();
        if (owner is INotifyPropertyChanged n)
        {
            _watched = n;
            n.PropertyChanged += OnSourceChanged;
        }
    }

    private void OnSourceChanged(object? sender, PropertyChangedEventArgs e)
    {
        string last = DataMember.Split('.')[^1];
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == last) ReadValue();
    }

    internal void Detach()
    {
        if (_watched != null) _watched.PropertyChanged -= OnSourceChanged;
        _watched = null;
    }

    internal static object? Convert(object? v, Type to)
    {
        var target = Nullable.GetUnderlyingType(to) ?? to;
        if (v == null) return to == typeof(string) ? "" : to.IsValueType && Nullable.GetUnderlyingType(to) == null ? Activator.CreateInstance(to) : null;
        if (target.IsInstanceOfType(v)) return v;
        if (target == typeof(string)) return v is IFormattable f ? f.ToString(null, CultureInfo.CurrentCulture) : v.ToString();
        if (v is string s)
        {
            if (s.Length == 0 && Nullable.GetUnderlyingType(to) != null) return null;
            if (target.IsEnum) return Enum.Parse(target, s, true);
            if (target == typeof(DateTime)) return DateTime.Parse(s, CultureInfo.CurrentCulture);
            return System.Convert.ChangeType(s, target, CultureInfo.CurrentCulture);
        }
        if (target.IsEnum) return Enum.ToObject(target, v);
        return System.Convert.ChangeType(v, target, CultureInfo.InvariantCulture);
    }
}

/// <summary>A control's bindings (WinForms: Control.DataBindings).</summary>
public sealed class ControlBindingsCollection : Collection<Binding>
{
    private readonly Control _control;
    internal ControlBindingsCollection(Control control) => _control = control;

    public Binding Add(string propertyName, object dataSource, string dataMember)
    {
        var b = new Binding(_control, propertyName, dataSource, dataMember);
        Add(b);
        return b;
    }

    protected override void RemoveItem(int index) { this[index].Detach(); base.RemoveItem(index); }
    protected override void ClearItems() { foreach (var b in this) b.Detach(); base.ClearItems(); }

    /// <summary>The user changed a value in the page.</summary>
    internal void FromPage(string key) { foreach (var b in this) if (b.Key == key) b.WriteValue(); }
}

/// <summary>Reads display text and values from list items (DisplayMember / ValueMember), and watches lists for changes.</summary>
internal sealed class ListSource : IDisposable
{
    private readonly Action _changed;
    private readonly List<INotifyPropertyChanged> _items = new();
    private INotifyCollectionChanged? _collection;
    private IBindingList? _bindingList;

    public ListSource(object? source, Action changed)
    {
        _changed = changed;
        Source = source;
        if (source is INotifyCollectionChanged c) { _collection = c; c.CollectionChanged += OnCollection; }
        else if (source is IBindingList bl) { _bindingList = bl; bl.ListChanged += OnList; }
        WatchItems();
    }

    public object? Source { get; }

    public List<object?> Items()
    {
        if (Source is System.Data.DataTable t) return t.DefaultView.Cast<object?>().ToList();
        return Source is IEnumerable e && Source is not string ? e.Cast<object?>().ToList() : new List<object?>();
    }

    public static object? Member(object? item, string? member)
    {
        if (item == null || string.IsNullOrEmpty(member)) return item;
        object? cur = item;
        foreach (var part in member.Split('.'))
        {
            if (cur == null) return null;
            if (cur is System.Data.DataRowView rv) { cur = rv.Row.Table.Columns.Contains(part) ? rv[part] : null; continue; }
            if (cur is IDictionary d) { cur = d.Contains(part) ? d[part] : null; continue; }
            var p = cur.GetType().GetProperty(part, BindingFlags.Public | BindingFlags.Instance);
            cur = p?.GetValue(cur);
        }
        return cur is DBNull ? null : cur;
    }

    public static string Text(object? item, string? member)
    {
        var v = Member(item, member);
        return v switch { null => "", IFormattable f => f.ToString(null, CultureInfo.CurrentCulture), _ => v.ToString() ?? "" };
    }

    private void WatchItems()
    {
        foreach (var i in _items) i.PropertyChanged -= OnItem;
        _items.Clear();
        foreach (var o in Items())
            if (o is INotifyPropertyChanged n) { n.PropertyChanged += OnItem; _items.Add(n); }
    }

    private void OnCollection(object? s, NotifyCollectionChangedEventArgs e) { WatchItems(); _changed(); }
    private void OnList(object? s, ListChangedEventArgs e) { if (e.ListChangedType != ListChangedType.ItemChanged) WatchItems(); _changed(); }
    private void OnItem(object? s, PropertyChangedEventArgs e) => _changed();

    public void Dispose()
    {
        if (_collection != null) _collection.CollectionChanged -= OnCollection;
        if (_bindingList != null) _bindingList.ListChanged -= OnList;
        foreach (var i in _items) i.PropertyChanged -= OnItem;
        _items.Clear();
    }
}

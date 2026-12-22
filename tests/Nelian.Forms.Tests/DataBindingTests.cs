using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Nelian.Forms.Tests;

public sealed class Person : INotifyPropertyChanged
{
    private string _name = "";
    private int _age;
    private bool _admin;
    public int Id { get; set; }
    public string Name { get => _name; set { _name = value; On(); } }
    public int Age { get => _age; set { _age = value; On(); } }
    public bool Admin { get => _admin; set { _admin = value; On(); } }
    public event PropertyChangedEventHandler? PropertyChanged;
    private void On([CallerMemberName] string? p = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));
}

[Collection("dispatcher")]
public class DataBindingTests
{
    public DataBindingTests() => UiDispatcher.InlineForTests = true;

    private static (GalleryForm F, FakeHost H) Start()
    {
        var f = new GalleryForm();
        var h = new FakeHost();
        f.Attach(h);
        f.BeginRender();
        f.OnMessage("""{"t":"ready","w":600,"h":400}""");
        return (f, h);
    }

    private static void Evt(Form f, string id, string ev, object data) =>
        f.OnMessage(JsonSerializer.Serialize(new { t = "evt", id, ev, cid = 1, data }));

    [Fact]
    public void ComboBox_DataSource_DisplayAndValueMembers_FollowTheCollection()
    {
        var (f, _) = Start();
        var people = new ObservableCollection<Person> { new() { Id = 1, Name = "Ada" }, new() { Id = 2, Name = "Linus" } };
        f.cmb.DisplayMember = "Name";
        f.cmb.ValueMember = "Id";
        f.cmb.DataSource = people;
        Assert.Equal(new[] { "Ada", "Linus" }, f.cmb.Items);
        f.cmb.SelectedValue = 2;
        Assert.Equal(1, f.cmb.SelectedIndex);
        Assert.Same(people[1], f.cmb.SelectedDataItem);

        people.Insert(0, new Person { Id = 3, Name = "Grace" });
        Assert.Equal(new[] { "Grace", "Ada", "Linus" }, f.cmb.Items);
        Assert.Equal(2, f.cmb.SelectedIndex);              // still Linus
        people[2].Name = "Linus T.";
        Assert.Equal("Linus T.", f.cmb.Items[2]);
        Evt(f, "cmb", "SelectedIndexChanged", new { index = 0 });
        Assert.Equal(3, f.cmb.SelectedValue);
    }

    [Fact]
    public void DataGrid_DataSource_MakesColumnsAndRows()
    {
        var (f, h) = Start();
        var people = new System.ComponentModel.BindingList<Person> { new() { Id = 1, Name = "Ada", Age = 36 } };
        f.grid.DataSource = people;
        Assert.Equal(new[] { "Id", "Name", "Age", "Admin" }, f.grid.Columns);
        Assert.Equal("Ada", f.grid.Rows[0][1]);
        people.Add(new Person { Id = 2, Name = "Linus", Age = 54 });
        Assert.Equal(2, f.grid.Rows.Count);
        people[0].Age = 37;
        Assert.Equal(37, f.grid.Rows[0][2]);
        Evt(f, "grid", "SelectionChanged", new { selected = new[] { 1 } });
        Assert.Same(people[1], f.grid.SelectedDataItem);

        var table = new System.Data.DataTable();
        table.Columns.Add("City");
        table.Rows.Add("Ankara");
        f.grid.DataSource = table;
        Assert.Equal(new[] { "City" }, f.grid.Columns);
        Assert.Equal("Ankara", f.grid.Rows[0][0]);
    }

    [Fact]
    public void DataBindings_TwoWay()
    {
        var (f, h) = Start();
        var p = new Person { Name = "Ada", Age = 3 };
        f.cmb.DataBindings.Add("Text", p, "Name");   // any control property works; use the NumericUpDown for numbers
        f.num.DataBindings.Add("Value", p, "Age");
        Assert.Equal(3m, f.num.Value);
        p.Age = 4;
        Assert.Equal(4m, f.num.Value);
        Evt(f, "num", "ValueChanged", new { value = 5 });
        Assert.Equal(5, p.Age);
        Assert.Throws<ArgumentException>(() => f.num.DataBindings.Add("Nope", p, "Age"));
        Assert.Throws<ArgumentException>(() => f.num.DataBindings.Add("Value", p, "Nope"));
        f.num.DataBindings.Clear();
        p.Age = 6;
        Assert.Equal(5m, f.num.Value);
    }
}

[Collection("dispatcher")]
public class GridEditTests
{
    public GridEditTests() => UiDispatcher.InlineForTests = true;

    [Fact]
    public void CellEdit_UpdatesRowAndBoundObject()
    {
        var f = new GalleryForm();
        var h = new FakeHost();
        f.Attach(h);
        f.BeginRender();
        f.OnMessage("""{"t":"ready","w":600,"h":400}""");
        Assert.True(f.grid.ReadOnly);
        f.grid.ReadOnly = false;
        var people = new System.ComponentModel.BindingList<Person> { new() { Id = 1, Name = "Ada", Age = 36 } };
        f.grid.DataSource = people;
        DataGridCellEventArgs? got = null;
        f.grid.CellValueChanged += (_, e) => got = e;
        f.OnMessage(JsonSerializer.Serialize(new { t = "evt", id = "grid", ev = "CellValueChanged", cid = 1, data = new { row = 0, col = 2, value = 37 } }));
        Assert.Equal(37, people[0].Age);
        Assert.Equal(37d, got!.Value);
        Assert.Equal((0, 2), (got.RowIndex, got.ColumnIndex));
        f.OnMessage(JsonSerializer.Serialize(new { t = "evt", id = "grid", ev = "CellValueChanged", cid = 2, data = new { row = 0, col = 3, value = true } }));
        Assert.True(people[0].Admin);
        f.OnMessage(JsonSerializer.Serialize(new { t = "evt", id = "grid", ev = "CellValueChanged", cid = 3, data = new { row = 0, col = 2, value = "abc" } }));
        Assert.Equal(37, people[0].Age);   // not a number: the object keeps its value
    }
}

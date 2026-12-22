using System.ComponentModel;
using Nelian.Forms;

namespace Showcase;

public sealed class City
{
    public int Id { get; init; }
    public string Name { get; init; } = "";
    public int Population { get; set; }
}

public partial class MainForm
{
    private readonly BindingList<City> _cities = new()
    {
        new City { Id = 6, Name = "Ankara", Population = 5_800_000 },
        new City { Id = 34, Name = "İstanbul", Population = 15_600_000 },
        new City { Id = 35, Name = "İzmir", Population = 4_500_000 },
    };
    private int _cards;

    private void OnLoad(UiEventArgs e)
    {
        cmbCity.DisplayMember = "Name";
        cmbCity.ValueMember = "Id";
        cmbCity.DataSource = _cities;
        grid.DataSource = _cities;
        Log("Ready", "#3fb950");
    }

    private void Log(string text, string? color = null)
    {
        rtbLog.AppendText($"{DateTime.Now:HH:mm:ss}  ", "#8b949e");
        rtbLog.AppendText(text + "\n", color);
    }

    private void OnValidateName(ValidatingEventArgs e)
    {
        e.Cancel = txtName.Text.Trim().Length < 2;
        errors.SetError(txtName, e.Cancel ? "At least 2 characters" : "");
        Log(e.Cancel ? "Name rejected" : "Name ok: " + txtName.Text, e.Cancel ? "#e5534b" : null);
    }

    private void OnPhone(UiEventArgs e) { if (mtbPhone.MaskCompleted) Log("Phone " + mtbPhone.UnmaskedText); }

    private void OnTopic(ItemCheckEventArgs e) => Log($"Topic {clbTopics.Items[e.Index]}: {(e.NewValue ? "on" : "off")}");

    private void OnDate(UiEventArgs e) => Log("Date " + cal.SelectionStart.ToString("d"));

    private void OnAddCard(UiEventArgs e)
    {
        _cards++;
        var card = new Panel("card" + _cards) { Width = 140, Height = 56 };
        flowCards.Controls.Add(card);
        var lbl = new Label("cardLabel" + _cards) { Text = "Card " + _cards, X = 12, Y = 8 };
        card.Controls.Add(lbl);
        var del = new Button("cardDel" + _cards) { Text = "×", X = 100, Y = 12, Width = 28, Height = 28, Tag = card };
        del.Click += (_, _) => { ((Control)del.Tag!).Remove(); Log("Removed " + lbl.Text); };
        card.Controls.Add(del);
        _cities.Add(new City { Id = 100 + _cards, Name = "Town " + _cards, Population = _cards * 1000 });
        Log("Added card " + _cards + " and a city", "#58a6ff");
    }

    private readonly ColorDialog _color = new();
    private readonly FontDialog _font = new() { FontFamily = "Cascadia Mono", FontSize = 12 };

    private async Task OnColor(UiEventArgs e)
    {
        if (await _color.ShowDialogAsync(this) == DialogResult.OK) { lblForm.ForeColor = _color.Color; Log("Color " + _color.Color, _color.Color); }
    }

    private async Task OnFont(UiEventArgs e)
    {
        if (await _font.ShowDialogAsync(this) == DialogResult.OK) { _font.ApplyTo(rtbLog); Log($"Font {_font.FontFamily} {_font.FontSize}"); }
    }

    private void OnCopy(UiEventArgs e) { Clipboard.SetText(rtbLog.Text); Log("Log copied"); }

    private async Task OnDropOnLog(FileDropEventArgs e)
    {
        foreach (var f in e.Files)
        {
            string text = await f.ReadAllTextAsync();
            Log($"Dropped {f.Name} ({f.Size} bytes): {text.Trim()}", "#d2a8ff");
        }
        if (e.Text != null) Log("Dropped text: " + e.Text);
    }

    private void OnCellEdited(DataGridCellEventArgs e) => Log($"{_cities[e.RowIndex].Name} population = {_cities[e.RowIndex].Population}");

    private void OnApplyFilter(UiEventArgs e) { Log("Filter: " + txtFilter.Text); flyFilter.Hide(); }

    private void OnFilterClosed(UiEventArgs e) => Log("Filter closed");

    private void OnBig(UiEventArgs e)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        grid.DataSource = null;
        grid.Columns = new[] { "#", "Name", "Value" };
        for (int i = 0; i < 10_000; i++) grid.Rows.Add(i, "Row " + i, i * 7 % 1000);
        cmbCity.DataSource = null;
        for (int i = 0; i < 2_000; i++) cmbCity.Items.Add("Item " + i);
        Log($"10k rows in {sw.ElapsedMilliseconds} ms");
    }

    private void OnClearCards(UiEventArgs e) { flowCards.Controls.Clear(); Log("Cleared"); }
}

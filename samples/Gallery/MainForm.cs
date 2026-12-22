using Nelian.Forms;

namespace Gallery;

public partial class MainForm
{
    private void Log(string text)
    {
        lblStatus.Text = text;
        Console.WriteLine("[gallery] " + text);   // the UI test reads this
    }

    private string SizeName => rbLarge.Checked ? "Large" : rbMedium.Checked ? "Medium" : "Small";

    private void OnShown(UiEventArgs e) => txtItem.Focus();

    private void OnKeyDown(KeyEventArgs e)
    {
        if (e.Shortcut == "F1") Log("Help: F1 pressed");
    }

    private void OnAddClick(UiEventArgs e)
    {
        string item = txtItem.Text.Trim();
        if (item.Length == 0) { txtItem.Animate("shake"); txtItem.Focus(); return; }
        grid.Rows.Add(item, SizeName, cmbColor.SelectedItem, (int)numQty.Value, chkShip.Checked);
        Log($"Added {item} ({grid.Rows.Count} rows)");
        txtItem.Clear();
        txtItem.Focus();
    }

    private async Task OnRemoveClick(UiEventArgs e)
    {
        var rows = grid.SelectedRows.OrderByDescending(i => i).ToList();
        if (rows.Count == 0) return;
        var answer = await MessageBox.ShowAsync(this, $"Remove {rows.Count} row(s)?", "Remove", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (answer != DialogResult.Yes) { Log("Remove cancelled"); return; }
        foreach (var i in rows) grid.Rows.RemoveAt(i);
        btnRemove.Enabled = false;
        Log($"Removed {rows.Count} row(s)");
    }

    private void OnGridSelection(UiEventArgs e)
    {
        btnRemove.Enabled = grid.SelectedRows.Count > 0;
        Log($"Selected rows: {string.Join(",", grid.SelectedRows)}");
    }

    private void OnGridDoubleClick(DataGridCellEventArgs e) =>
        Log($"Double-clicked row {e.RowIndex}, column {e.ColumnIndex}: {grid.Rows[e.RowIndex][e.ColumnIndex]}");

    private void OnSizeChanged(UiEventArgs e)
    {
        if (e.Sender is RadioButton { Checked: true } rb) Log("Size: " + rb.Text);
    }

    private void OnColorChanged(UiEventArgs e) => Log("Colour: " + cmbColor.SelectedItem);

    private void OnQtyChanged(UiEventArgs e) => Log("Quantity: " + numQty.Value);

    private void OnVolumeChanged(UiEventArgs e) => lblVolume.Text = $"Volume {trkVolume.Value}";

    private void OnTagsChanged(UiEventArgs e) => Log("Tags: " + string.Join(", ", lstTags.SelectedIndices.Select(i => lstTags.Items[i])));

    private void OnNotesSubmit(UiEventArgs e) => Log($"Notes saved ({txtNotes.Text.Length} chars)");

    private void OnTimerMenuClick(UiEventArgs e)
    {
        mnuTimer.Checked = !mnuTimer.Checked;
        tmrWork.Enabled = mnuTimer.Checked;
        prgWork.Marquee = false;
        Log(tmrWork.Enabled ? "Timer started" : "Timer stopped");
    }

    private void OnTimerTick(UiEventArgs e) => prgWork.Value = prgWork.Value >= 100 ? 0 : prgWork.Value + 5;

    private void OnDeepClick(UiEventArgs e) => Log("Nested menu item clicked");

    private void OnOpenClick(UiEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "Choose a picture", Filter = "Images|*.png;*.jpg;*.svg|All files|*.*" };
        if (dlg.ShowDialog(this) == DialogResult.OK) { picLogo.Image = new Uri(dlg.FileName).AbsoluteUri; Log("Opened " + dlg.FileName); }
        else Log("Open cancelled");
    }

    private async void OnAboutClick(UiEventArgs e)
    {
        var about = new AboutForm();
        var result = await about.ShowDialogAsync(this);
        Log("About closed: " + result);
    }

    private void OnExitClick(UiEventArgs e) => Close();
}

using Nelian.Forms;

namespace Explorer;

/// <summary>A small file browser: TreeView + ListView in a SplitContainer, ToolStrip, StatusStrip.</summary>
public partial class MainForm
{
    private const string Folder = "\uE8B7", File = "\uE8A5", Placeholder = "…";
    private string _current = "";
    private int _sortColumn = 0;
    private bool _sortDesc;

    private void OnLoad(UiEventArgs e)
    {
        // Like File Explorer: Backspace or the mouse's back button goes up a folder.
        files.KeyDown += (_, k) => { if (k.Key == "Backspace") OnUp(k); };
        files.MouseUp += (_, m) => { if (m.Button == MouseButtons.XButton1) OnUp(m); };

        tree.BeginUpdate();
        foreach (var d in Roots())
        {
            var n = tree.Nodes.Add(d.Name, Folder);
            n.Tag = d.Path;
            n.Nodes.Add(Placeholder);   // expandable; filled when opened
        }
        tree.EndUpdate();
        if (tree.Nodes.Count > 0) tree.SelectedNode = tree.Nodes[0];
    }

    private static IEnumerable<(string Name, string Path)> Roots()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        yield return (Path.GetFileName(home), home);
        foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady))
            yield return (d.Name.TrimEnd('\\', '/') is { Length: > 0 } n ? n : d.Name, d.RootDirectory.FullName);
    }

    private void OnFolderExpanded(TreeViewEventArgs e) { if (e.Node != null) Fill(e.Node); }

    /// <summary>Replaces the placeholder child with the real sub-folders.</summary>
    private void Fill(TreeNode node)
    {
        if (node.Nodes.Count != 1 || node.Nodes[0].Text != Placeholder) return;
        tree.BeginUpdate();
        node.Nodes.Clear();
        foreach (var dir in SafeDirs((string)node.Tag!))
        {
            var c = node.Nodes.Add(Path.GetFileName(dir), Folder);
            c.Tag = dir;
            if (SafeDirs(dir).Any()) c.Nodes.Add(Placeholder);
        }
        tree.EndUpdate();
    }

    private void OnFolderSelected(TreeViewEventArgs e)
    {
        if (e.Node?.Tag is string path) Show(path);
    }

    private void Show(string path)
    {
        _current = path;
        lblPath.Text = path;
        files.BeginUpdate();
        files.Items.Clear();
        var items = new List<ListViewItem>();
        foreach (var d in SafeDirs(path))
        {
            var info = new DirectoryInfo(d);
            items.Add(new ListViewItem(new[] { info.Name, info.LastWriteTime.ToString("g"), "Folder", "" }, Folder) { Tag = d });
        }
        foreach (var f in SafeFiles(path))
        {
            var info = new FileInfo(f);
            items.Add(new ListViewItem(new[] { info.Name, info.LastWriteTime.ToString("g"), Kind(info), Size(info.Length) }, File) { Tag = f });
        }
        files.Items.AddRange(items);
        files.EndUpdate();
        lblCount.Text = $"{items.Count} items";
    }

    private IEnumerable<string> SafeDirs(string path)
    {
        try { return Directory.EnumerateDirectories(path).Where(IsListed).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList(); }
        catch (Exception) { return Array.Empty<string>(); }
    }

    private IEnumerable<string> SafeFiles(string path)
    {
        try { return Directory.EnumerateFiles(path).Where(IsListed).OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList(); }
        catch (Exception) { return Array.Empty<string>(); }
    }

    private bool IsListed(string p)
    {
        if (tbHidden.Checked) return true;
        try { return (System.IO.File.GetAttributes(p) & (FileAttributes.Hidden | FileAttributes.System)) == 0; }
        catch (Exception) { return false; }
    }

    private static string Kind(FileInfo f) => f.Extension.Length > 1 ? f.Extension[1..].ToUpperInvariant() + " file" : "File";

    private static string Size(long b) => b < 1024 ? $"{b} B" : b < 1 << 20 ? $"{b / 1024.0:0.#} KB" : b < 1 << 30 ? $"{b / 1048576.0:0.#} MB" : $"{b / 1073741824.0:0.##} GB";

    private void OnOpen(UiEventArgs e)
    {
        if (files.SelectedItem?.Tag is string p && Directory.Exists(p)) Navigate(p);
    }

    /// <summary>Selects the folder in the tree, opening the nodes on the way.</summary>
    private void Navigate(string path)
    {
        var node = tree.AllNodes.FirstOrDefault(n => n.Tag is string t && string.Equals(t, path, StringComparison.OrdinalIgnoreCase));
        if (node == null)
        {
            var parent = tree.AllNodes.Where(n => n.Tag is string t && path.StartsWith(t, StringComparison.OrdinalIgnoreCase))
                                      .OrderByDescending(n => ((string)n.Tag!).Length).FirstOrDefault();
            if (parent != null)
            {
                Fill(parent);
                parent.Expand();
                node = parent.Nodes.FirstOrDefault(n => n.Tag is string t && string.Equals(t, path, StringComparison.OrdinalIgnoreCase));
            }
        }
        if (node != null) tree.SelectedNode = node; else Show(path);
    }

    private void OnUp(UiEventArgs e)
    {
        var up = Path.GetDirectoryName(_current.TrimEnd('\\', '/'));
        if (!string.IsNullOrEmpty(up)) Navigate(up);
    }

    private void OnRefresh(UiEventArgs e) { if (_current.Length > 0) Show(_current); }

    private void OnView(UiEventArgs e)
    {
        var b = (ToolStripButton)e.Sender!;
        foreach (var x in new[] { tbDetails, tbList, tbIcons, tbTiles }) x.Checked = x == b;
        files.View = b == tbDetails ? "details" : b == tbList ? "list" : b == tbIcons ? "largeIcon" : "tile";
    }

    private void OnSort(ColumnClickEventArgs e)
    {
        _sortDesc = e.Column == _sortColumn && !_sortDesc;
        _sortColumn = e.Column;
        int sign = _sortDesc ? -1 : 1;
        files.Items.Sort((a, b) =>
        {
            bool da = (string?)a.SubItems[1] == "Folder", db = (string?)b.SubItems[1] == "Folder";
            if (da != db) return da ? -1 : 1;   // folders first
            string x = e.Column == 0 ? a.Text : a.SubItems[e.Column - 1], y = e.Column == 0 ? b.Text : b.SubItems[e.Column - 1];
            return sign * string.Compare(x, y, StringComparison.CurrentCultureIgnoreCase);
        });
    }

    private void OnFileSelected(UiEventArgs e)
    {
        int n = files.SelectedIndices.Count;
        lblCount.Text = n > 0 ? $"{n} selected of {files.Items.Count}" : $"{files.Items.Count} items";
    }

    private void OnSplitterMoved(UiEventArgs e) => lblCount.Tooltip = $"Splitter at {split.SplitterDistance}px";
}

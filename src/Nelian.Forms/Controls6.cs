using System.Text.Json;
using System.Text.Json.Nodes;

namespace Nelian.Forms;

/// <summary>A header that shows or hides its content (WinUI Expander; settings groups, "advanced" sections).</summary>
public class Expander : Control
{
    public Expander(string id) : base(id) { }
    public override string TypeName => "Expander";

    public bool IsExpanded { get => GetBool("expanded", true); set => Set("expanded", value); }
    public string Description { get => GetString("description"); set => Set("description", value); }
    public string Icon { get => GetString("icon"); set => Set("icon", value); }

    public event EventHandler<UiEventArgs>? Expanded;
    public event EventHandler<UiEventArgs>? Collapsed;

    private protected override void OnChangedByCode(string name)
    {
        if (name == "expanded") Form?.RaiseFromCode(this, IsExpanded ? "Expanded" : "Collapsed");
    }

    internal override void ApplyEventData(string evt, JsonElement data)
    {
        if (evt is "Expanded" or "Collapsed") SetFromPage("expanded", JsonValue.Create(evt == "Expanded"));
    }

    internal override void RaiseEvent(string evt, UiEventArgs e)
    {
        if (evt == "Expanded") Expanded?.Invoke(this, e);
        else if (evt == "Collapsed") Collapsed?.Invoke(this, e);
    }
}

/// <summary>
/// A light-dismiss popup with its own controls (WinUI Flyout), designed like a panel and hidden while the
/// form runs: flyout.ShowAt(btnFilter), or "flyout": "flyFilter" on the button. Clicking outside or Esc closes it.
/// </summary>
public class Flyout : Control
{
    public Flyout(string id) : base(id) { }
    public override string TypeName => "Flyout";

    /// <summary>"bottom" (default), "top", "left", "right" or "center".</summary>
    public string Placement { get => GetString("placement", "bottom"); set => Set("placement", value); }

    public bool IsOpen { get; private set; }

    public event EventHandler<UiEventArgs>? Opened;
    public event EventHandler<UiEventArgs>? Closed;

    public void ShowAt(Control? target, string? placement = null)
    {
        IsOpen = true;
        Form?.SendOrQueue(new JsonObject { ["t"] = "flyout", ["id"] = PageId, ["show"] = true, ["at"] = target?.PageId, ["placement"] = placement });
    }

    public void Hide()
    {
        IsOpen = false;
        Form?.SendOrQueue(new JsonObject { ["t"] = "flyout", ["id"] = PageId, ["show"] = false });
    }

    internal override void ApplyEventData(string evt, JsonElement data) { if (evt == "Opened") IsOpen = true; else if (evt == "Closed") IsOpen = false; }

    internal override void RaiseEvent(string evt, UiEventArgs e)
    {
        if (evt == "Opened") Opened?.Invoke(this, e);
        else if (evt == "Closed") Closed?.Invoke(this, e);
    }
}

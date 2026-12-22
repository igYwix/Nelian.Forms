using Nelian.Forms;

namespace Shell;

public partial class MainForm
{
    private void Log(string s) => Console.WriteLine("[shell] " + s);

    private void OnShown(UiEventArgs e) => Log("shown " + ClientSize);

    private void OnKeyDown(KeyEventArgs e)
    {
        if (e.Shortcut == "F2") { skin.PostMessage(new { yaw = 45 }); Log("yaw sent"); }
    }

    private void OnNavChanged(UiEventArgs e)
    {
        pages.SelectedIndex = nav.SelectedIndex;
        Log("page " + nav.SelectedItem?.Text);
    }

    private void OnSkinMessage(HtmlMessageEventArgs e) => Log("skin says " + e.Message.GetRawText());

    private void OnReloadSkin(UiEventArgs e) { skin.Reload(); Log("skin reloaded"); }

    private async Task OnPlayClick(UiEventArgs e)
    {
        ring.Active = true;
        info.Show("Starting…", "info", "Nelian");
        await Task.Delay(800, e.Cancellation);
        ring.Active = false;
        ShowToast("Started", "success");
        Log("played");
    }

    private void OnDiscordChanged(UiEventArgs e) => Log("discord " + tglDiscord.Checked);

    private void OnThemeChanged(UiEventArgs e) { SetTheme(cmbTheme.SelectedItem ?? "system"); Log("theme " + cmbTheme.SelectedItem); }

    private void OnLanguageChanged(UiEventArgs e) { Strings.Use(cmbLang.SelectedIndex == 1 ? "tr" : "en"); Log("language " + Application.Language); }

    private void OnCrashCardClick(UiEventArgs e) { Accent = Accent == "#2f9e6f" ? null : "#2f9e6f"; Log("accent " + Accent); }
}

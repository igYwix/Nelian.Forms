using Nelian.Forms;

namespace Shell;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        Strings.Use("en");
        Application.Run(new MainForm());
    }
}

/// <summary>A tiny string table, where an app's own localisation would plug in.</summary>
internal static class Strings
{
    private static readonly Dictionary<string, Dictionary<string, string>> Tables = new()
    {
        ["tr"] = new()
        {
            ["App.Title"] = "Nelian Shell", ["Nav.Home"] = "Ana Sayfa", ["Nav.Skins"] = "Skinler", ["Nav.Settings"] = "Ayarlar", ["Nav.Logs"] = "Loglar",
            ["Home.Welcome"] = "Hoş geldin", ["Home.Play"] = "Oyna", ["Set.Title"] = "Ayarlar", ["Set.Discord"] = "Discord durumu",
            ["Set.DiscordDesc"] = "Oynadığın sürümü Discord'da göster", ["Set.Theme"] = "Tema", ["Set.ThemeDesc"] = "Açık, koyu ya da sistem",
            ["Set.Language"] = "Dil", ["Set.Memory"] = "Bellek (GB)", ["Set.Crash"] = "Çökme algılama", ["Menu.Reload"] = "Yeniden yükle", ["Menu.Copy"] = "Kopyala",
        },
        ["en"] = new()
        {
            ["App.Title"] = "Nelian Shell", ["Nav.Home"] = "Home", ["Nav.Skins"] = "Skins", ["Nav.Settings"] = "Settings", ["Nav.Logs"] = "Logs",
            ["Home.Welcome"] = "Welcome", ["Home.Play"] = "Play", ["Set.Title"] = "Settings", ["Set.Discord"] = "Discord status",
            ["Set.DiscordDesc"] = "Show the version you play on Discord", ["Set.Theme"] = "Theme", ["Set.ThemeDesc"] = "Light, dark or system",
            ["Set.Language"] = "Language", ["Set.Memory"] = "Memory (GB)", ["Set.Crash"] = "Crash detection", ["Menu.Reload"] = "Reload", ["Menu.Copy"] = "Copy",
        },
    };

    public static void Use(string lang)
    {
        var table = Tables[lang];
        Application.Strings = key => table.TryGetValue(key, out var v) ? v : null;
        Application.Language = lang;
    }
}

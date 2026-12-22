using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;

namespace Nelian.Forms.Hosting;

/// <summary>Builds the single self-contained page a form runs in.</summary>
internal static class HtmlPage
{
    private static readonly Lazy<string> Js = new(() => Resource("Nelian.Forms.runtime.js"));
    private static readonly Lazy<string> Css = new(() => Resource("Nelian.Forms.runtime.css"));

    public static string Build(string title, JsonObject config, string theme, string os, IEnumerable<string>? stylesheets = null, string? headScript = null)
    {
        // System.Text.Json escapes < > & by default, so the config cannot close the script tag.
        string cfg = config.ToJsonString();
        var sb = new StringBuilder(Js.Value.Length + Css.Value.Length + cfg.Length + 512);
        sb.Append("<!DOCTYPE html><html lang=\"en\" data-theme=\"").Append(WebUtility.HtmlEncode(theme))
          .Append("\" data-os=\"").Append(os).Append("\" data-chrome=\"").Append(WebUtility.HtmlEncode(config["chrome"]?.GetValue<string>() ?? "system")).Append("\"><head><meta charset=\"utf-8\">")
          .Append("<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">")
          .Append("<title>").Append(WebUtility.HtmlEncode(title)).Append("</title>")
          .Append(headScript == null ? "" : "<script>" + headScript + "</script>")
          .Append("<style>").Append(Css.Value).Append("</style>")
          .Append(string.Concat((stylesheets ?? Array.Empty<string>()).Select(href => "<link rel=\"stylesheet\" href=\"" + WebUtility.HtmlEncode(href) + "\">")))
          .Append("<style id=\"nf-states\"></style></head>")
          .Append("<body><div id=\"nf-root\"></div><script>window.__nf=").Append(cfg).Append(";</script>")
          .Append("<script>").Append(Js.Value).Append("</script></body></html>");
        return sb.ToString();
    }

    private static string Resource(string name)
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
            ?? throw new InvalidOperationException("Missing embedded resource " + name);
        using var r = new StreamReader(s, Encoding.UTF8);
        return r.ReadToEnd();
    }
}

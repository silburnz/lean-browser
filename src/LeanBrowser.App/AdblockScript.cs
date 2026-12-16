using System.Text;
using System.Text.RegularExpressions;

namespace LeanBrowser.App;

/// <summary>Builds the per-host page script from inject/adblock.js and adblock-rust's cosmetic output.
/// No CefSharp types here, so the net48 unit tests can run it against the real DLL. Mirrors compose() in tests/adblock-harness.mjs.</summary>
static class AdblockScript
{
    public const string ViaPlaceholder = "__LB_VIA__";
    static readonly Regex ScriptletCall = new(@"(^|\n)try \{\n", RegexOptions.Compiled);

    public static int CountScriptlets(string injected) => string.IsNullOrEmpty(injected) ? 0 : ScriptletCall.Matches(injected).Count;

    /// <summary>Returns the script with the VIA placeholder still in it (fill it with WithVia).</summary>
    public static string Compose(string template, string host, Dictionary<string, object> cosmetic, out int scriptlets)
    {
        object hide = cosmetic.TryGetValue("hide_selectors", out var h) && h != null ? h : Array.Empty<string>();
        object proc = cosmetic.TryGetValue("procedural_actions", out var p) && p != null ? p : Array.Empty<string>();
        bool generichide = cosmetic.TryGetValue("generichide", out var g) && g is bool b && b;
        var injected = cosmetic.TryGetValue("injected_script", out var s) ? s as string ?? "" : "";
        scriptlets = CountScriptlets(injected);
        var cfg = Json.Serialize(new Dictionary<string, object> { ["hide"] = hide, ["proc"] = proc, ["generichide"] = generichide, ["n"] = scriptlets });
        return ReplaceOnce(ReplaceOnce(ReplaceOnce(template, "__LB_HOST__", Json.Serialize(host)), "__LB_CONFIG__", cfg), "__LB_SCRIPTLETS__", injected);
    }

    /// <summary>Fills the VIA placeholder (it sits before the scriptlets, so the first occurrence is ours).</summary>
    public static string WithVia(string script, string via) => ReplaceOnce(script, ViaPlaceholder, "\"" + via + "\"");

    static string ReplaceOnce(string s, string what, string with)
    {
        int i = s.IndexOf(what, StringComparison.Ordinal);
        return i < 0 ? s : s.Substring(0, i) + with + s.Substring(i + what.Length);
    }

    public static string ForHtml(string js) => HtmlInjector.ForHtml(js);
}

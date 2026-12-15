namespace LeanBrowser.App;

static class AppPaths
{
    public static string Root
    {
        get
        {
            var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LeanBrowser");
            Directory.CreateDirectory(d);
            return d;
        }
    }
    public static string UserData => Path.Combine(Root, "WebView2");
    public static string SiteRules => Path.Combine(Root, "sites.txt");
    public static string Bookmarks => Path.Combine(Root, "bookmarks.txt");
    public static string ReadText(string p) => File.Exists(p) ? File.ReadAllText(p) : "";
}

namespace LeanBrowser.App;

/// <summary>A tab is either a WebView2 (Chromium) tab or an IE-mode (MSHTML) tab; the main window only sees this.</summary>
interface IBrowserTab
{
    Control View { get; }
    string Url { get; }
    string Title { get; }
    bool IsIeMode { get; }
    void Navigate(string url);
    void GoBack();
    void GoForward();
    void Reload();
    event EventHandler? StateChanged;
}

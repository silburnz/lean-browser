namespace LeanBrowser.App;

/// <summary>IE mode: the Windows WebBrowser control (MSHTML), which can host ActiveX plugins such as CCTV viewers.</summary>
sealed class IeTab : IBrowserTab
{
    readonly WebBrowser _web = new() { Dock = DockStyle.Fill, ScriptErrorsSuppressed = true };
    public event EventHandler? StateChanged;

    public IeTab()
    {
        _web.DocumentTitleChanged += (_, _) => StateChanged?.Invoke(this, EventArgs.Empty);
        _web.Navigated += (_, _) => StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public Control View => _web;
    public string Url => _web.Url?.ToString() ?? "";
    public string Title => string.IsNullOrEmpty(_web.DocumentTitle) ? Url : _web.DocumentTitle;
    public bool IsIeMode => true;
    public void Navigate(string url) => _web.Navigate(url);
    public void GoBack() { if (_web.CanGoBack) _web.GoBack(); }
    public void GoForward() { if (_web.CanGoForward) _web.GoForward(); }
    public void Reload() => _web.Refresh();
}

using System.Drawing.Drawing2D;

namespace LeanBrowser.App;

/// <summary>One browser tab's container (the page area shown under the header when the tab is selected).</summary>
sealed class BrowserPage : Panel
{
    public bool Pinned;
    public string Tip = "";
    public BrowserPage() { Dock = DockStyle.Fill; Visible = false; TabStop = false; }
}

/// <summary>What the strip needs to draw one tab.</summary>
readonly struct TabLook
{
    public readonly string Title; public readonly bool Private, Ie, Loading, Sleeping;
    /// <summary>Audio icon: 0 none, 1 playing, 2 playing below 100%, 3 muted.</summary>
    public readonly int Audio;
    public TabLook(string title, bool priv, bool ie, bool loading, int audio = 0, bool sleeping = false) { Title = title; Private = priv; Ie = ie; Loading = loading; Audio = audio; Sleeping = sleeping; }
}

/// <summary>Lean Browser's own tab strip (replaces the WinForms TabControl, whose white header ignored the theme).
/// Owner-drawn in the current theme: pinned tabs are small and always first, every normal tab has a close button,
/// "+" opens a new tab, and when tabs no longer fit a "more tabs" button lists them all (menus open inside the window).
/// No animation, no flashing.</summary>
sealed class TabStrip : Control
{
    public readonly List<BrowserPage> Pages = new();
    public BrowserPage? Selected;
    public int HiddenCount;
    public bool PrivateWindow;
    public Func<BrowserPage, TabLook> Look = _ => new TabLook("", false, false, false);

    public event Action<BrowserPage>? SelectRequested, CloseRequested, DuplicateRequested;
    public event Action<BrowserPage, int>? ReorderRequested;
    public event Action<BrowserPage, Point>? TearOffRequested;
    BrowserPage? _dragPage; Point _dragStart; bool _dragging; int _dragInsertIdx = -1; bool _dragOutside;
    public event Action<BrowserPage, Point>? MenuRequested;
    public event Action? NewTabRequested;
    public event Action<Point>? HiddenMenuRequested, MoreMenuRequested;

    readonly ToolTip _tip = new() { ShowAlways = false, InitialDelay = 600 };
    readonly List<(BrowserPage page, Rectangle r)> _layout = new();
    Rectangle _plus, _hiddenBtn, _moreBtn;
    int _hover = -1; string _hoverPart = ""; string _tipShown = "";
    Font? _bold;
    const int PinnedW = 42, MinW = 84, MaxW = 230;

    public TabStrip()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        Dock = DockStyle.Top; TabStop = false;
        Height = Math.Max(30, Font.Height + 16);
    }

    protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); _bold?.Dispose(); _bold = null; Height = Math.Max(30, Font.Height + 16); }

    public static Rectangle CloseRect(Rectangle tab) => new(tab.Right - 22, tab.Top + (tab.Height - 16) / 2, 16, 16);

    /// <summary>Tab widths: pinned tabs fixed and small; the rest share what's left between MinW and MaxW. Tabs that don't fit
    /// go into the "more tabs" list (the selected tab is always kept visible).</summary>
    void DoLayout()
    {
        _layout.Clear();
        int right = Width - 4;
        _hiddenBtn = _moreBtn = Rectangle.Empty;
        int btnW = Font.Height + 14;
        if (HiddenCount > 0)
        {
            var w = TextRenderer.MeasureText("Hidden (" + HiddenCount + ")", Font).Width + 16;
            _hiddenBtn = new Rectangle(right - w, 3, w, Height - 6); right = _hiddenBtn.Left - 4;
        }
        var pinned = Pages.Where(p => p.Pinned).ToList();
        var normal = Pages.Where(p => !p.Pinned).ToList();
        int x = 4;
        int avail = right - x - btnW - 6 - pinned.Count * (PinnedW + 2);
        int fit = Math.Max(1, avail / (MinW + 2));
        bool overflow = normal.Count > fit;
        if (overflow) { avail -= btnW + 4; fit = Math.Max(1, avail / (MinW + 2)); }
        var shown = normal;
        if (overflow)
        {
            int si = Selected != null ? normal.IndexOf(Selected) : -1;
            int start = si >= fit ? si - fit + 1 : 0;
            shown = normal.Skip(start).Take(fit).ToList();
        }
        int per = shown.Count == 0 ? MaxW : Math.Max(MinW, Math.Min(MaxW, avail / shown.Count - 2));
        foreach (var p in pinned) { _layout.Add((p, new Rectangle(x, 4, PinnedW, Height - 4))); x += PinnedW + 2; }
        foreach (var p in shown) { _layout.Add((p, new Rectangle(x, 4, per, Height - 4))); x += per + 2; }
        _plus = new Rectangle(x + 2, 5, btnW, Height - 8);
        if (overflow) _moreBtn = new Rectangle(_plus.Right + 4, 5, btnW, Height - 8);
    }

    public bool Overflowing { get { DoLayout(); return _moreBtn != Rectangle.Empty; } }

    protected override void OnPaint(PaintEventArgs e)
    {
        DoLayout();
        var p = Theme.Current;
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        Color strip = PrivateWindow ? p.Private : p.TabStrip;
        using (var b = new SolidBrush(strip)) g.FillRectangle(b, ClientRectangle);
        using (var line = new Pen(p.Border)) g.DrawLine(line, 0, Height - 1, Width, Height - 1);
        for (int i = 0; i < _layout.Count; i++)
        {
            var (page, r) = _layout[i];
            var look = Look(page);
            bool sel = page == Selected, hov = i == _hover;
            Color back = sel ? (look.Private ? Color.FromArgb(92, 58, 130) : p.TabActive) : hov ? p.Hover : (PrivateWindow ? p.Private : p.TabInactive);
            Color fore = sel ? (look.Private ? Color.White : p.TabActiveText) : (look.Sleeping ? p.DimText : (PrivateWindow ? Color.White : p.TabText));
            using (var path = TopRounded(r, 6)) using (var b = new SolidBrush(back)) g.FillPath(b, path);
            if (sel) using (var acc = new SolidBrush(look.Private ? Color.White : p.Accent)) g.FillRectangle(acc, r.Left + 6, r.Top, r.Width - 12, 2);
            else if (!hov && i + 1 < _layout.Count && _layout[i + 1].page != Selected)
                using (var sep = new Pen(p.Border)) g.DrawLine(sep, r.Right + 1, r.Top + 6, r.Right + 1, r.Bottom - 6);
            var prefix = look.Private ? "\u25cf " : look.Ie ? "IE " : "";
            if (page.Pinned)
            {
                var t = look.Ie ? "IE" : FirstLetter(look.Title);
                if (look.Audio != 0)
                {
                    // pinned tabs are narrow: the letter moves up a little and a small static speaker sits at the bottom
                    var lr = new Rectangle(r.Left, r.Top - 3, r.Width, r.Height);
                    TextRenderer.DrawText(g, t, _bold ??= new Font(Font, FontStyle.Bold), lr, fore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                    DrawSpeaker(g, new Rectangle(r.Left + r.Width / 2 - 6, r.Bottom - 11, 12, 9), look.Audio, fore);
                    continue;
                }
                TextRenderer.DrawText(g, t, _bold ??= new Font(Font, FontStyle.Bold), r, fore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                continue;
            }
            bool showClose = sel || hov || r.Width >= 120;
            int left = r.Left + 8;
            if (look.Audio != 0 && r.Width >= 70)
            {
                DrawSpeaker(g, new Rectangle(left, r.Top + (r.Height - 10) / 2, 14, 10), look.Audio, fore);
                left += 18;
            }
            var tr = new Rectangle(left, r.Top, r.Right - (showClose ? 32 : 12) - left, r.Height);
            TextRenderer.DrawText(g, prefix + (look.Loading ? "\u2026 " : "") + look.Title, Font, tr, fore, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
            if (showClose)
            {
                var cr = CloseRect(r);
                if (hov && _hoverPart == "close") using (var cb = new SolidBrush(sel ? p.Hover : p.Selected)) g.FillEllipse(cb, cr);
                TextRenderer.DrawText(g, "\u00d7", Font, cr, fore, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }
        if (_dragging && !_dragOutside && _dragInsertIdx >= 0 && _layout.Count > 0)
        {
            int xLine = _dragInsertIdx < _layout.Count ? _layout[_dragInsertIdx].r.Left : _layout[_layout.Count - 1].r.Right;
            if (_dragPage != null)
            {
                int fromIdx = Pages.IndexOf(_dragPage);
                if (fromIdx >= 0 && _dragInsertIdx > fromIdx && _dragInsertIdx < _layout.Count)
                    xLine = _layout[_dragInsertIdx].r.Right;
            }
            using var bDrop = new SolidBrush(p.Accent);
            g.FillRectangle(bDrop, Math.Max(2, xLine - 1), 4, 3, Height - 6);
        }
        Button(g, _plus, "+", _hoverPart == "plus");
        if (_moreBtn != Rectangle.Empty) Button(g, _moreBtn, "\u2304", _hoverPart == "more");
        if (_hiddenBtn != Rectangle.Empty) Button(g, _hiddenBtn, "Hidden (" + HiddenCount + ")", _hoverPart == "hidden");
    }

    /// <summary>Static speaker icon (no animation): 1 speaker with waves, 2 speaker with one wave (below 100%), 3 muted (cross).</summary>
    static void DrawSpeaker(Graphics g, Rectangle r, int kind, Color c)
    {
        using var b = new SolidBrush(c);
        using var pen = new Pen(c, 1.3f);
        float x = r.Left, y = r.Top, h = r.Height, mid = y + h / 2f;
        g.FillRectangle(b, x, mid - 2, 3, 4);
        g.FillPolygon(b, new[] { new PointF(x + 3, mid - 2), new PointF(x + 6.5f, y), new PointF(x + 6.5f, y + h), new PointF(x + 3, mid + 2) });
        if (kind == 3)
        {
            g.DrawLine(pen, x + 8.5f, mid - 3, x + 13.5f, mid + 3);
            g.DrawLine(pen, x + 13.5f, mid - 3, x + 8.5f, mid + 3);
        }
        else
        {
            g.DrawArc(pen, x + 5.5f, mid - 3, 6, 6, -60, 120);
            if (kind == 1) g.DrawArc(pen, x + 4.5f, mid - 5, 10, 10, -60, 120);
        }
    }

    void Button(Graphics g, Rectangle r, string text, bool hot)
    {
        var p = Theme.Current;
        if (hot) using (var b = new SolidBrush(p.Hover)) using (var path = TopRounded(r, 5, all: true)) g.FillPath(b, path);
        TextRenderer.DrawText(g, text, Font, r, PrivateWindow ? Color.White : p.TabText, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }

    static string FirstLetter(string s)
    {
        foreach (var c in s ?? "") if (char.IsLetterOrDigit(c)) return char.ToUpperInvariant(c).ToString();
        return "\u2022";
    }

    static GraphicsPath TopRounded(Rectangle r, int rad, bool all = false)
    {
        var path = new GraphicsPath(); int d = rad * 2;
        path.AddArc(r.Left, r.Top, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        if (all) { path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90); }
        else { path.AddLine(r.Right, r.Bottom, r.Left, r.Bottom); }
        path.CloseFigure();
        return path;
    }

    (int index, string part) HitTest(Point pt)
    {
        for (int i = 0; i < _layout.Count; i++)
        {
            var (page, r) = _layout[i];
            if (!r.Contains(pt)) continue;
            return (i, !page.Pinned && CloseRect(r).Contains(pt) ? "close" : "tab");
        }
        if (_plus.Contains(pt)) return (-1, "plus");
        if (_moreBtn.Contains(pt)) return (-1, "more");
        if (_hiddenBtn.Contains(pt)) return (-1, "hidden");
        return (-1, "");
    }

    /// <summary>Computes the clamped drop index for a client point on this tab strip (used for both in-strip reorder and cross-window re-attach).</summary>
    public int DropIndexAt(Point clientPt, bool isPinned, int fromIndex = -1)
    {
        int pinnedCount = Pages.Count(p => p.Pinned);
        int raw = _layout.Count;
        for (int k = 0; k < _layout.Count; k++)
        {
            var r = _layout[k].r;
            if (clientPt.X < r.Left + r.Width / 2) { raw = k; break; }
            if (clientPt.X <= r.Right) { raw = k; break; }
        }
        if (fromIndex >= 0) return LeanBrowser.Core.TabDragRules.ClampDropIndex(fromIndex, raw, isPinned, pinnedCount, Pages.Count);
        int min = isPinned ? 0 : pinnedCount;
        int max = isPinned ? pinnedCount : Pages.Count;
        return Math.Max(min, Math.Min(max, raw));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragPage != null && (e.Button & MouseButtons.Left) != 0)
        {
            if (!_dragging && (Math.Abs(e.X - _dragStart.X) >= LeanBrowser.Core.TabDragRules.DragStartThresholdPx || Math.Abs(e.Y - _dragStart.Y) >= LeanBrowser.Core.TabDragRules.DragStartThresholdPx))
            {
                _dragging = true;
                Capture = true;
                _tip.Hide(this);
            }
            if (_dragging)
            {
                bool outside = LeanBrowser.Core.TabDragRules.IsOutsideStrip(e.Y, Height);
                int fromIdx = Pages.IndexOf(_dragPage);
                int ins = outside || fromIdx < 0 ? -1 : DropIndexAt(e.Location, _dragPage.Pinned, fromIdx);
                if (outside != _dragOutside || ins != _dragInsertIdx)
                {
                    _dragOutside = outside;
                    _dragInsertIdx = ins;
                    Cursor = outside ? Cursors.Hand : Cursors.SizeWE;
                    Invalidate();
                }
                return;
            }
        }
        var (i, part) = HitTest(e.Location);
        if (i != _hover || part != _hoverPart) { _hover = i; _hoverPart = part; Invalidate(); }
        var tip = i >= 0 ? _layout[i].page.Tip : part == "plus" ? "New tab (Ctrl+T)" : part == "more" ? "All tabs" : part == "hidden" ? "Hidden tabs keep running; pick one to show it again" : "";
        if (part == "close") tip = "Close tab (Ctrl+W)";
        if (tip != _tipShown) { _tipShown = tip; if (tip.Length == 0) _tip.Hide(this); else _tip.Show(tip, this, e.X + 12, Height + 2, 4000); }
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (!_dragging) { _hover = -1; _hoverPart = ""; _tipShown = ""; _tip.Hide(this); Invalidate(); } }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        var (i, part) = HitTest(e.Location);
        if (e.Button == MouseButtons.Left && i >= 0 && part == "tab")
        {
            _dragPage = _layout[i].page;
            _dragStart = e.Location;
            _dragging = false;
            _dragOutside = false;
            _dragInsertIdx = -1;
            SelectRequested?.Invoke(_dragPage);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_dragPage != null)
        {
            var dp = _dragPage;
            bool wasDragging = _dragging;
            bool wasOutside = _dragOutside;
            int targetIdx = _dragInsertIdx;
            _dragPage = null; _dragging = false; _dragOutside = false; _dragInsertIdx = -1;
            if (Capture) Capture = false;
            Cursor = Cursors.Default;
            Invalidate();
            if (wasDragging)
            {
                if (wasOutside) TearOffRequested?.Invoke(dp, PointToScreen(e.Location));
                else if (targetIdx >= 0 && targetIdx != Pages.IndexOf(dp)) ReorderRequested?.Invoke(dp, targetIdx);
                return;
            }
        }
        var (i, part) = HitTest(e.Location);
        var screen = PointToScreen(e.Location);
        if (i >= 0)
        {
            var page = _layout[i].page;
            if (e.Button == MouseButtons.Middle) DuplicateRequested?.Invoke(page);
            else if (e.Button == MouseButtons.Left && part == "close" && !page.Pinned) CloseRequested?.Invoke(page);
            else if (e.Button == MouseButtons.Right) MenuRequested?.Invoke(page, screen);
            return;
        }
        if (e.Button != MouseButtons.Left) return;
        if (part == "plus") NewTabRequested?.Invoke();
        else if (part == "more") MoreMenuRequested?.Invoke(PointToScreen(new Point(_moreBtn.Left, _moreBtn.Bottom)));
        else if (part == "hidden") HiddenMenuRequested?.Invoke(PointToScreen(new Point(_hiddenBtn.Left, _hiddenBtn.Bottom)));
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button == MouseButtons.Left && HitTest(e.Location).part == "") NewTabRequested?.Invoke();
    }

    protected override void Dispose(bool disposing) { if (disposing) _tip.Dispose(); base.Dispose(disposing); }
}

namespace LeanBrowser.App;

/// <summary>Keeps every toolbar dropdown, submenu and context menu inside the owning form's client area: picks the opening
/// direction from MenuFitMath before the menu shows, and caps very long menus to the space available (they then scroll).</summary>
static class MenuFit
{
    static readonly HashSet<ToolStripDropDown> Hooked = new();

    /// <summary>Hooks a toolbar's dropdown items (and, as they open, all their submenus).</summary>
    public static void Attach(ToolStrip strip, Form form)
    {
        foreach (ToolStripItem it in strip.Items) if (it is ToolStripDropDownItem dd) Hook(dd, form, submenu: false);
    }

    public static void Hook(ToolStripDropDownItem item, Form form, bool submenu)
    {
        var dd = item.DropDown;
        if (!Hooked.Add(dd)) return;
        dd.Disposed += (_, _) => Hooked.Remove(dd);
        // DropDownOpening runs before WinForms computes where the dropdown goes (Opening is too late for the first show);
        // the menu's own builder handlers were attached earlier, so the items are already there to measure.
        item.DropDownOpening += (_, _) =>
        {
            try
            {
                var bounds = form.RectangleToScreen(form.ClientRectangle);
                var anchor = item.Owner != null ? item.Owner.RectangleToScreen(item.Bounds) : new Rectangle(Cursor.Position, Size.Empty);
                dd.MaximumSize = Size.Empty;
                var size = dd.GetPreferredSize(Size.Empty);
                var d = MenuFitMath.Choose(anchor, size, bounds, submenu);
                int maxH = Math.Max(120, MenuFitMath.MaxHeight(anchor, bounds, d));
                if (size.Height > maxH) dd.MaximumSize = new Size(Math.Min(size.Width, bounds.Width), maxH);
                item.DropDownDirection = d switch
                {
                    MenuFitMath.Dir.BelowLeft => ToolStripDropDownDirection.BelowLeft,
                    MenuFitMath.Dir.AboveRight => ToolStripDropDownDirection.AboveRight,
                    MenuFitMath.Dir.AboveLeft => ToolStripDropDownDirection.AboveLeft,
                    MenuFitMath.Dir.Right => ToolStripDropDownDirection.Right,
                    MenuFitMath.Dir.Left => ToolStripDropDownDirection.Left,
                    _ => ToolStripDropDownDirection.BelowRight,
                };
                foreach (ToolStripItem child in dd.Items) if (child is ToolStripMenuItem mi && mi.HasDropDownItems) Hook(mi, form, submenu: true);
            }
            catch { }
        };
    }

    /// <summary>Shows a context menu at a screen point, flipped/clamped to stay inside the form.</summary>
    public static void ShowAt(ContextMenuStrip menu, Form form, Point screenPoint)
    {
        var bounds = form.RectangleToScreen(form.ClientRectangle);
        foreach (ToolStripItem child in menu.Items) if (child is ToolStripMenuItem mi && mi.HasDropDownItems) Hook(mi, form, submenu: true);
        var size = menu.GetPreferredSize(Size.Empty);
        if (size.Height > bounds.Height) { menu.MaximumSize = new Size(size.Width, bounds.Height); size = new Size(size.Width, bounds.Height); }
        menu.Show(MenuFitMath.AtPoint(screenPoint, size, bounds));
    }
}

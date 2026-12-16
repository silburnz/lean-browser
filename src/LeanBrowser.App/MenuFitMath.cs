using System.Drawing;

namespace LeanBrowser.App;

/// <summary>Where a menu should open so it stays inside the browser window. Pure math (no WinForms), unit-tested.</summary>
static class MenuFitMath
{
    public enum Dir { BelowRight, BelowLeft, AboveRight, AboveLeft, Right, Left }

    /// <summary>For a toolbar dropdown or a submenu anchored to an item. anchor/bounds are screen rectangles; bounds = the form's client area.
    /// submenu=true means it opens beside the item (Right/Left) instead of below/above.</summary>
    public static Dir Choose(Rectangle anchor, Size menu, Rectangle bounds, bool submenu)
    {
        if (submenu)
        {
            bool fitsRight = anchor.Right + menu.Width <= bounds.Right;
            bool fitsLeft = anchor.Left - menu.Width >= bounds.Left;
            return fitsRight || !fitsLeft && (bounds.Right - anchor.Right) >= (anchor.Left - bounds.Left) ? Dir.Right : Dir.Left;
        }
        bool right = anchor.Left + menu.Width <= bounds.Right || (anchor.Right - menu.Width < bounds.Left && (bounds.Right - anchor.Left) >= (anchor.Right - bounds.Left));
        bool below = anchor.Bottom + menu.Height <= bounds.Bottom || (anchor.Top - menu.Height < bounds.Top && (bounds.Bottom - anchor.Bottom) >= (anchor.Top - bounds.Top));
        return below ? (right ? Dir.BelowRight : Dir.BelowLeft) : (right ? Dir.AboveRight : Dir.AboveLeft);
    }

    /// <summary>Screen rectangle the menu will occupy for a direction (mirrors WinForms' placement).</summary>
    public static Rectangle Place(Rectangle anchor, Size menu, Dir d) => d switch
    {
        Dir.BelowRight => new Rectangle(anchor.Left, anchor.Bottom, menu.Width, menu.Height),
        Dir.BelowLeft => new Rectangle(anchor.Right - menu.Width, anchor.Bottom, menu.Width, menu.Height),
        Dir.AboveRight => new Rectangle(anchor.Left, anchor.Top - menu.Height, menu.Width, menu.Height),
        Dir.AboveLeft => new Rectangle(anchor.Right - menu.Width, anchor.Top - menu.Height, menu.Width, menu.Height),
        Dir.Right => new Rectangle(anchor.Right, anchor.Top, menu.Width, menu.Height),
        _ => new Rectangle(anchor.Left - menu.Width, anchor.Top, menu.Width, menu.Height),
    };

    /// <summary>Top-left for a context menu at a point, flipped left/up and clamped so the whole menu is inside bounds.</summary>
    public static Point AtPoint(Point p, Size menu, Rectangle bounds)
    {
        int x = p.X + menu.Width <= bounds.Right ? p.X : p.X - menu.Width;
        int y = p.Y + menu.Height <= bounds.Bottom ? p.Y : p.Y - menu.Height;
        x = Math.Max(bounds.Left, Math.Min(x, bounds.Right - menu.Width));
        y = Math.Max(bounds.Top, Math.Min(y, bounds.Bottom - menu.Height));
        return new Point(x, y);
    }

    /// <summary>Largest height a menu may have inside bounds for the given direction (menus taller than this get scroll arrows).</summary>
    public static int MaxHeight(Rectangle anchor, Rectangle bounds, Dir d) => d switch
    {
        Dir.BelowRight or Dir.BelowLeft => bounds.Bottom - anchor.Bottom,
        Dir.AboveRight or Dir.AboveLeft => anchor.Top - bounds.Top,
        _ => bounds.Height,
    };
}

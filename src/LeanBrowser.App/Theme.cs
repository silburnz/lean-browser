using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace LeanBrowser.App;

/// <summary>Colours for the browser's own interface. Only the browser UI is themed; web pages are never recoloured.</summary>
sealed class Palette
{
    public string Name = "";
    public bool Dark;
    public Color Window, Panel, TitleBar, Border, TabStrip, TabActive, TabInactive, TabActiveText, TabText, Hover, Selected, Button, ButtonBorder;
    public Color Text, DimText, Header, Input, InputText, MenuBack, MenuText, Accent, Private;
}

static class Theme
{
    public static readonly string[] Choices = { "system", "light", "dark", "ledger" };
    public static event Action? Changed;
    public static Palette Current { get; private set; } = Light();
    static readonly List<Form> Known = new();

    public static string Choice
    {
        get { var c = AppState.Settings.Get("ui.theme", "system").ToLowerInvariant(); return Choices.Contains(c) ? c : "system"; }
        set { AppState.Settings.Set("ui.theme", value); AppState.SaveSettings(); Diag.Log("settings", "theme set to " + value); Apply(); }
    }

    static Color Rgb(double r, double g, double b) => Color.FromArgb((int)Math.Round(r * 255), (int)Math.Round(g * 255), (int)Math.Round(b * 255));

    public static bool SystemDark()
    {
        try { using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"); return k?.GetValue("AppsUseLightTheme") is int v && v == 0; }
        catch { return false; }
    }

    public static Palette Light() => new()
    {
        Name = "Light", Dark = false,
        Window = Color.FromArgb(255, 255, 255), Panel = Color.FromArgb(243, 244, 246), TitleBar = Color.FromArgb(243, 244, 246),
        Border = Color.FromArgb(209, 213, 219), TabStrip = Color.FromArgb(229, 231, 235), TabActive = Color.White, TabInactive = Color.FromArgb(229, 231, 235),
        TabActiveText = Color.FromArgb(17, 24, 39), TabText = Color.FromArgb(55, 65, 81), Hover = Color.FromArgb(221, 225, 231), Selected = Color.FromArgb(219, 234, 254),
        Button = Color.FromArgb(243, 244, 246), ButtonBorder = Color.FromArgb(190, 196, 204), Text = Color.FromArgb(17, 24, 39), DimText = Color.FromArgb(90, 98, 110),
        Header = Color.FromArgb(30, 64, 175), Input = Color.White, InputText = Color.FromArgb(17, 24, 39), MenuBack = Color.White, MenuText = Color.FromArgb(17, 24, 39),
        Accent = Color.FromArgb(37, 99, 235), Private = Color.FromArgb(58, 36, 84),
    };

    public static Palette DarkTheme() => new()
    {
        Name = "Dark", Dark = true,
        Window = Color.FromArgb(24, 25, 28), Panel = Color.FromArgb(32, 33, 37), TitleBar = Color.FromArgb(32, 33, 37),
        Border = Color.FromArgb(60, 63, 70), TabStrip = Color.FromArgb(24, 25, 28), TabActive = Color.FromArgb(45, 47, 53), TabInactive = Color.FromArgb(24, 25, 28),
        TabActiveText = Color.FromArgb(240, 240, 242), TabText = Color.FromArgb(190, 192, 198), Hover = Color.FromArgb(55, 58, 66), Selected = Color.FromArgb(48, 66, 100),
        Button = Color.FromArgb(42, 44, 50), ButtonBorder = Color.FromArgb(70, 73, 82), Text = Color.FromArgb(230, 230, 232), DimText = Color.FromArgb(160, 162, 170),
        Header = Color.FromArgb(147, 180, 255), Input = Color.FromArgb(18, 19, 22), InputText = Color.FromArgb(235, 235, 238), MenuBack = Color.FromArgb(36, 38, 43), MenuText = Color.FromArgb(230, 230, 232),
        Accent = Color.FromArgb(96, 150, 255), Private = Color.FromArgb(58, 36, 84),
    };

    /// <summary>Ledger: the palette from our own FragmentMath Ledger theme (original names only).</summary>
    public static Palette Ledger() => new()
    {
        Name = "Ledger", Dark = true,
        Window = Rgb(0.07, 0.08, 0.11), Panel = Rgb(0.13, 0.14, 0.19), TitleBar = Rgb(0.13, 0.14, 0.19),
        Border = Rgb(0.78, 0.62, 0.28), TabStrip = Rgb(0.07, 0.08, 0.11), TabActive = Rgb(0.62, 0.47, 0.16), TabInactive = Rgb(0.13, 0.14, 0.19),
        TabActiveText = Rgb(1, 0.95, 0.8), TabText = Rgb(0.75, 0.75, 0.78), Hover = Rgb(0.24, 0.25, 0.32), Selected = Rgb(0.62, 0.47, 0.16),
        Button = Rgb(0.16, 0.17, 0.22), ButtonBorder = Rgb(0.78, 0.62, 0.28), Text = Rgb(0.85, 0.85, 0.85), DimText = Rgb(0.55, 0.55, 0.58),
        Header = Rgb(0.92, 0.74, 0.32), Input = Rgb(0.02, 0.02, 0.03), InputText = Rgb(0.85, 0.85, 0.85), MenuBack = Rgb(0.10, 0.11, 0.15), MenuText = Rgb(0.85, 0.85, 0.85),
        Accent = Rgb(0.95, 0.85, 0.6), Private = Color.FromArgb(58, 36, 84),
    };

    public static void Init()
    {
        Resolve();
        try
        {
            SystemEvents.UserPreferenceChanged += (_, e) =>
            {
                if (Choice != "system") return;
                var f = Application.OpenForms.Cast<Form>().FirstOrDefault();
                if (f != null && f.IsHandleCreated) f.BeginInvoke(new Action(() => { if (Resolve()) ApplyAll(); }));
            };
        }
        catch { }
    }

    static bool Resolve()
    {
        var before = Current;
        Current = Choice switch { "light" => Light(), "dark" => DarkTheme(), "ledger" => Ledger(), _ => SystemDark() ? DarkTheme() : Light() };
        return before != Current;
    }

    public static void Apply() { Resolve(); ApplyAll(); Changed?.Invoke(); }

    static void ApplyAll()
    {
        foreach (Form f in Application.OpenForms.Cast<Form>().ToList()) ApplyTo(f);
    }

    public static void Register(Form f)
    {
        if (!Known.Contains(f)) { Known.Add(f); f.FormClosed += (_, _) => Known.Remove(f); }
        ApplyTo(f);
        f.ControlAdded += (_, e) => { if (e.Control != null) ApplyControl(e.Control, Current); };
    }

    public static void ApplyTo(Form f)
    {
        if (f.IsDisposed) return;
        var p = Current;
        f.BackColor = p.Window; f.ForeColor = p.Text;
        foreach (Control c in f.Controls) ApplyControl(c, p);
        TitleBar(f, p.Dark);
        f.Invalidate(true);
    }

    static void ApplyControl(Control c, Palette p)
    {
        switch (c)
        {
            case ToolStrip ts:
                ts.Renderer = new ThemeRenderer(p);
                ts.BackColor = p.Panel; ts.ForeColor = p.Text;
                foreach (ToolStripItem it in ts.Items) ApplyItem(it, p);
                break;
            case TextBoxBase tb: tb.BackColor = p.Input; tb.ForeColor = p.InputText; tb.BorderStyle = p.Dark ? BorderStyle.FixedSingle : tb.BorderStyle; break;
            case ComboBox cb: cb.BackColor = p.Input; cb.ForeColor = p.InputText; cb.FlatStyle = p.Dark ? FlatStyle.Flat : FlatStyle.Standard; break;
            case ListView lv: lv.BackColor = p.Window; lv.ForeColor = p.Text; break;
            case ListBox lb: lb.BackColor = p.Input; lb.ForeColor = p.Text; break;
            case Button b:
                b.FlatStyle = p.Dark ? FlatStyle.Flat : FlatStyle.Standard;
                b.BackColor = p.Dark ? p.Button : SystemColors.Control; b.ForeColor = p.Dark ? p.Text : SystemColors.ControlText;
                b.FlatAppearance.BorderColor = p.ButtonBorder; b.UseVisualStyleBackColor = !p.Dark;
                break;
            case CheckBox or RadioButton: c.ForeColor = p.Text; c.BackColor = Color.Transparent; break;
            case LinkLabel ll: ll.LinkColor = p.Accent; ll.ForeColor = p.Text; break;
            case Label l: l.ForeColor = l.Tag as string == "header" ? p.Header : p.Text; break;
            case TabControl tc:
                foreach (TabPage tp in tc.TabPages) { tp.BackColor = p.Window; tp.ForeColor = p.Text; foreach (Control cc in tp.Controls) ApplyControl(cc, p); }
                tc.Invalidate();
                break;
            default:
                if (c is Panel or GroupBox or TableLayoutPanel or FlowLayoutPanel or SplitContainer or UserControl) { c.BackColor = p.Window; c.ForeColor = p.Text; }
                break;
        }
        foreach (Control child in c.Controls) if (c is not TabControl) ApplyControl(child, p);
        if (c.ContextMenuStrip != null) ApplyDropDown(c.ContextMenuStrip, p);
    }

    static void ApplyItem(ToolStripItem it, Palette p)
    {
        if (it is ToolStripTextBox tb) { tb.BackColor = p.Input; tb.ForeColor = p.InputText; tb.BorderStyle = BorderStyle.FixedSingle; }
        else if (it is ToolStripComboBox cb) { cb.BackColor = p.Input; cb.ForeColor = p.InputText; }
        else it.ForeColor = p.Text;
        if (it is ToolStripDropDownItem dd) ApplyDropDown(dd.DropDown, p);
    }

    public static void ApplyDropDown(ToolStripDropDown dd, Palette? pal = null)
    {
        var p = pal ?? Current;
        dd.Renderer = new ThemeRenderer(p);
        dd.BackColor = p.MenuBack; dd.ForeColor = p.MenuText;
        foreach (ToolStripItem it in dd.Items) ApplyItem(it, p);
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    /// <summary>Dark title bar on Windows 10 1809+ (attribute 19) and 2004+ (attribute 20). Ignored elsewhere.</summary>
    public static void TitleBar(Form f, bool dark)
    {
        if (!f.IsHandleCreated) { f.HandleCreated += (_, _) => TitleBar(f, Current.Dark); return; }
        int v = dark ? 1 : 0;
        try { if (DwmSetWindowAttribute(f.Handle, 20, ref v, 4) != 0) DwmSetWindowAttribute(f.Handle, 19, ref v, 4); } catch { }
    }

    /// <summary>Contrast ratio (WCAG) between two colours.</summary>
    public static double Contrast(Color a, Color b)
    {
        double L(Color c) { double f(int v) { var s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); } return 0.2126 * f(c.R) + 0.7152 * f(c.G) + 0.0722 * f(c.B); }
        double la = L(a), lb = L(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }
}

sealed class ThemeColors : ProfessionalColorTable
{
    readonly Palette p;
    public ThemeColors(Palette p) { this.p = p; UseSystemColors = false; }
    public override Color ToolStripGradientBegin => p.Panel;
    public override Color ToolStripGradientMiddle => p.Panel;
    public override Color ToolStripGradientEnd => p.Panel;
    public override Color StatusStripGradientBegin => p.Panel;
    public override Color StatusStripGradientEnd => p.Panel;
    public override Color MenuStripGradientBegin => p.Panel;
    public override Color MenuStripGradientEnd => p.Panel;
    public override Color ToolStripDropDownBackground => p.MenuBack;
    public override Color ImageMarginGradientBegin => p.MenuBack;
    public override Color ImageMarginGradientMiddle => p.MenuBack;
    public override Color ImageMarginGradientEnd => p.MenuBack;
    public override Color MenuItemSelected => p.Hover;
    public override Color MenuItemSelectedGradientBegin => p.Hover;
    public override Color MenuItemSelectedGradientEnd => p.Hover;
    public override Color MenuItemPressedGradientBegin => p.Panel;
    public override Color MenuItemPressedGradientEnd => p.Panel;
    public override Color MenuItemBorder => p.Border;
    public override Color MenuBorder => p.Border;
    public override Color ButtonSelectedHighlight => p.Hover;
    public override Color ButtonSelectedGradientBegin => p.Hover;
    public override Color ButtonSelectedGradientEnd => p.Hover;
    public override Color ButtonSelectedBorder => p.Border;
    public override Color ButtonPressedGradientBegin => p.Selected;
    public override Color ButtonPressedGradientEnd => p.Selected;
    public override Color ButtonCheckedGradientBegin => p.Selected;
    public override Color ButtonCheckedGradientEnd => p.Selected;
    public override Color ButtonCheckedHighlight => p.Selected;
    public override Color CheckBackground => p.Selected;
    public override Color CheckSelectedBackground => p.Selected;
    public override Color SeparatorDark => p.Border;
    public override Color SeparatorLight => p.Panel;
    public override Color ToolStripBorder => p.Border;
    public override Color GripDark => p.Border;
    public override Color OverflowButtonGradientBegin => p.Panel;
    public override Color OverflowButtonGradientEnd => p.Panel;
}

sealed class ThemeRenderer : ToolStripProfessionalRenderer
{
    readonly Palette p;
    public ThemeRenderer(Palette p) : base(new ThemeColors(p)) { this.p = p; RoundedEdges = false; }
    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        if (e.Item is not ToolStripTextBox) e.TextColor = e.Item.Enabled ? (e.Item.ForeColor == SystemColors.ControlText ? p.Text : e.Item.ForeColor) : p.DimText;
        if (e.Item.Owner is ToolStripDropDown && e.Item.Enabled) e.TextColor = p.MenuText;
        base.OnRenderItemText(e);
    }
    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e) { e.ArrowColor = p.Text; base.OnRenderArrow(e); }
}

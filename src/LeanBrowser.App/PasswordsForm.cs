namespace LeanBrowser.App;

/// <summary>Saved logins manager (only while signed in): view, edit, delete; showing a password needs the Windows sign-in again.</summary>
sealed class PasswordsForm : Form
{
    readonly ListView _list = new() { View = View.Details, FullRowSelect = true, Dock = DockStyle.Fill, HideSelection = false };
    readonly TextBox _host = new() { Width = 220 }, _user = new() { Width = 220 }, _pass = new() { Width = 220, UseSystemPasswordChar = true };
    readonly Label _note = new() { AutoSize = true, ForeColor = Color.DimGray };
    readonly NumericUpDown _lock = new() { Minimum = 0, Maximum = 1440, Width = 60, Value = PasswordManager.AutoLockMinutes };
    string? _editingId;

    public PasswordsForm()
    {
        Load += (_, _) => Theme.Register(this);
        Text = "Lean Browser - Saved logins";
        try { Icon = AppIcon.Get(); } catch { }
        Width = 820; Height = 520; MinimumSize = new Size(620, 380); StartPosition = FormStartPosition.CenterParent;
        _list.Columns.Add("Site", 220); _list.Columns.Add("Username", 220); _list.Columns.Add("Password", 140); _list.Columns.Add("Updated", 150);
        _list.SelectedIndexChanged += (_, _) => LoadSelected();

        var edit = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, WrapContents = true, Padding = new Padding(6) };
        Button B(string t, Action a) { var b = new Button { Text = t, AutoSize = true }; b.Click += (_, _) => a(); return b; }
        edit.Controls.AddRange(new Control[] {
            L("Site"), _host, L("Username"), _user, L("Password"), _pass,
            B("Show password", ShowPassword), B("Save changes", SaveEdit), B("Add new", AddNew), B("Delete", Delete),
        });
        var opts = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, WrapContents = true, Padding = new Padding(6) };
        opts.Controls.AddRange(new Control[] { L("Auto-lock after idle minutes (0 = off)"), _lock, B("Apply", () => { PasswordManager.AutoLockMinutes = (int)_lock.Value; Diag.Log("settings", "password auto-lock set to " + (int)_lock.Value + " minute(s)"); _note.Text = "Saved."; }), _note });
        var top = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6) }; top.Controls.Add(_list);
        Controls.Add(top); Controls.Add(edit); Controls.Add(opts);
        PasswordManager.Session.Changed += OnLock;
        FormClosed += (_, _) => PasswordManager.Session.Changed -= OnLock;
        Fill();
    }

    static Label L(string t) => new() { Text = t, AutoSize = true, Margin = new Padding(6, 8, 3, 3) };

    void OnLock() { if (!PasswordManager.Session.Unlocked && !IsDisposed) BeginInvoke(new Action(Close)); }

    void Fill()
    {
        _list.Items.Clear();
        if (!PasswordManager.Session.Unlocked) return;
        foreach (var e in PasswordManager.Session.Entries.OrderBy(e => e.Host))
        {
            var it = new ListViewItem(new[] { e.Host, e.Username, "••••••••", e.Updated }) { Tag = e.Id };
            _list.Items.Add(it);
        }
    }

    VaultEntry? Selected => _list.SelectedItems.Count == 1 && PasswordManager.Session.Unlocked ? PasswordManager.Session.Entries.FirstOrDefault(e => e.Id == (string)_list.SelectedItems[0].Tag!) : null;

    void LoadSelected()
    {
        var e = Selected; _pass.UseSystemPasswordChar = true;
        if (e == null) return;
        _editingId = e.Id; _host.Text = e.Host; _user.Text = e.Username; _pass.Text = e.Password;
    }

    void ShowPassword()
    {
        if (!WinSignIn.Verify(this, "Confirm it's you to show this password")) { _note.Text = "Not verified."; return; }
        _pass.UseSystemPasswordChar = false;
        Diag.Log("passwords", "password shown in the manager after re-verification");
    }

    void SaveEdit()
    {
        var e = Selected; if (e == null || !PasswordManager.Session.Unlocked) return;
        var host = VaultCore.HostKey(_host.Text);
        if (host.Length == 0) { _note.Text = "Enter a site."; return; }
        e.Host = host; e.Username = _user.Text; e.Password = _pass.Text; e.Updated = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
        PasswordManager.SaveVault(); Fill();
        Diag.Log("passwords", "login edited for " + host);
        _note.Text = "Saved.";
    }

    void AddNew()
    {
        if (!PasswordManager.Session.Unlocked) return;
        var host = VaultCore.HostKey(_host.Text);
        if (host.Length == 0) { _note.Text = "Enter a site (for example 192.168.1.64) and username/password, then Add new."; return; }
        VaultCore.Upsert(PasswordManager.Session.Entries, host, _user.Text, _pass.Text);
        PasswordManager.SaveVault(); Fill();
        Diag.Log("passwords", "login added in the manager for " + host);
    }

    void Delete()
    {
        var e = Selected; if (e == null) return;
        if (MessageBox.Show(this, "Delete the saved login for " + e.Host + "?", "Saved logins", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        PasswordManager.Session.Entries.Remove(e); PasswordManager.SaveVault(); Fill();
        Diag.Log("passwords", "login deleted for " + e.Host);
    }
}

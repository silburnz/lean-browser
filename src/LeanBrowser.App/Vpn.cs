using System.ComponentModel;
using System.Diagnostics;
using LeanBrowser.Core;

namespace LeanBrowser.App;

/// <summary>Whole-PC VPN profile switcher. Hands off to official clients; it is not a VPN client itself.</summary>
static class VpnService
{
    public static List<VpnProfile> Profiles = Load();
    public static VpnProfile? Active;

    static List<VpnProfile> Load() => AppPaths.ReadText(AppPaths.Vpn).Split('\n').Select(VpnProfile.Parse).Where(p => p != null).Select(p => p!).ToList();
    public static void Save() => AppPaths.WriteText(AppPaths.Vpn, string.Join("\n", Profiles.Select(p => p.Serialize())));

    public static bool Exists(string path) { try { return File.Exists(Environment.ExpandEnvironmentVariables(path)); } catch { return false; } }

    public static bool IsInstalled(VpnProviderInfo i) => i.CliPaths.Concat(i.AppPaths).Any(Exists);

    public static async Task<string> Run(IReadOnlyList<VpnCommand> cmds)
    {
        var log = new List<string>();
        foreach (var c in cmds)
        {
            var exe = Environment.ExpandEnvironmentVariables(c.FileName);
            if (!File.Exists(exe)) { log.Add("Not installed: " + exe); Diag.Log("vpn", "not installed: " + exe, DiagLevel.Warn); break; }
            if (c.Note != null) log.Add(c.Note);
            try
            {
                if (c.Elevate || c.Arguments.Length == 0)
                {
                    Process? p;
                    if (c.Elevate)
                    {
                        var psi = new ProcessStartInfo(exe, c.Arguments) { UseShellExecute = true, Verb = "runas" };
                        p = Process.Start(psi); // elevated launches go through Windows and aren't in our job
                    }
                    else p = ProcessGroup.StartOutsideJob(exe, c.Arguments); // VPN app keeps running after Lean Browser closes
                    using (p) {
                    if (p != null && c.Arguments.Length > 0) await Task.Run(() => p.WaitForExit(60000));
                    Diag.Log("vpn", "ran " + Path.GetFileName(exe) + " " + c.Arguments + (c.Elevate ? " (admin prompt)" : "") + (p != null && c.Arguments.Length > 0 && p.HasExited ? " -> exit " + p.ExitCode : " -> started"),
                        p != null && c.Arguments.Length > 0 && p.HasExited && p.ExitCode != 0 ? DiagLevel.Warn : DiagLevel.Ok);
                    log.Add((c.Elevate ? "(admin) " : "") + Path.GetFileName(exe) + " " + c.Arguments + (p != null && c.Arguments.Length > 0 && p.HasExited ? " -> exit " + p.ExitCode : ""));
                    }
                }
                else
                {
                    var psi = new ProcessStartInfo(exe, c.Arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                    using var p = Process.Start(psi)!;
                    var outTask = p.StandardOutput.ReadToEndAsync(); var errTask = p.StandardError.ReadToEndAsync();
                    await Task.Run(() => p.WaitForExit(60000));
                    var output = ((await outTask) + " " + (await errTask)).Trim();
                    Diag.Log("vpn", "ran " + Path.GetFileName(exe) + " " + c.Arguments + " -> exit " + (p.HasExited ? p.ExitCode.ToString() : "still running") + (output.Length > 0 ? ": " + output : ""),
                        p.HasExited && p.ExitCode == 0 ? DiagLevel.Ok : DiagLevel.Warn);
                    log.Add(Path.GetFileName(exe) + " " + c.Arguments + " -> exit " + (p.HasExited ? p.ExitCode.ToString() : "still running") + (output.Length > 0 ? ": " + output : ""));
                }
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { Diag.Log("vpn", "cancelled at the Windows admin prompt", DiagLevel.Warn); log.Add("Cancelled at the Windows admin prompt."); break; }
            catch (Exception ex) { Diag.Log("vpn", "command failed: " + ex.Message, DiagLevel.Error); log.Add("Failed: " + ex.Message); break; }
        }
        return string.Join("\n", log);
    }

    public static async Task<string> Switch(VpnProfile? to)
    {
        var log = "";
        if (to != null)
        {
            var info = VpnCatalog.Get(to.Provider);
            Diag.Log("vpn", "switch to " + to.Name + ": provider " + info.Name + (IsInstalled(info) ? " (client found)" : " (client not found)") + (to.UsesConfig ? ", uses a config file" : ""));
        }
        else Diag.Log("vpn", "disconnect requested");
        if (Active != null) log += "Disconnecting " + Active.Name + "...\n" + await Run(Active.Disconnect(Exists)) + "\n";
        Active = null;
        if (to != null) { log += "Connecting " + to.Name + "...\n" + await Run(to.Connect(Exists)); Active = to; }
        return log.Trim();
    }
}

sealed class VpnForm : Form
{
    readonly ListView _providers = new() { View = View.Details, FullRowSelect = true, Width = 760, Height = 250 };
    readonly ListBox _profiles = new() { Width = 360, Height = 120 };
    readonly ComboBox _prov = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
    readonly TextBox _name = new() { Width = 220 };
    readonly TextBox _loc = new() { Width = 220 };
    readonly TextBox _conf = new() { Width = 300 };
    readonly TextBox _log = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Width = 760, Height = 110 };

    public VpnForm()
    {
        Load += (_, _) => Theme.Register(this);
        Text = "VPN profiles (whole PC)"; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false;
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink; StartPosition = FormStartPosition.CenterParent; Padding = new Padding(10); ShowInTaskbar = false;
        _providers.Columns.Add("Provider", 150); _providers.Columns.Add("Installed", 70); _providers.Columns.Add("What Lean Browser can do", 520);
        foreach (var p in VpnCatalog.Providers)
        {
            _providers.Items.Add(new ListViewItem(new[] { p.Name, VpnService.IsInstalled(p) ? "Yes" : "No", p.Automation }));
            _prov.Items.Add(p.Name);
        }
        _prov.SelectedIndex = 0;
        var browse = Btn("Config file...", () =>
        {
            using var d = new OpenFileDialog { Filter = "WireGuard or OpenVPN config|*.conf;*.ovpn|All files|*.*" };
            if (d.ShowDialog(this) == DialogResult.OK) _conf.Text = d.FileName;
        });
        var add = Btn("Add profile", () =>
        {
            var prov = VpnCatalog.Providers[_prov.SelectedIndex].Id;
            var name = _name.Text.Trim().Length > 0 ? _name.Text.Trim() : _prov.Text + (_loc.Text.Trim().Length > 0 ? " " + _loc.Text.Trim() : "");
            VpnService.Profiles.Add(new VpnProfile(name, prov, _loc.Text.Trim(), _conf.Text.Trim()));
            VpnService.Save(); FillProfiles();
        });
        var remove = Btn("Remove", () => { if (_profiles.SelectedIndex >= 0) { VpnService.Profiles.RemoveAt(_profiles.SelectedIndex); VpnService.Save(); FillProfiles(); } });
        var connect = Btn("Connect selected", async () => { if (_profiles.SelectedIndex >= 0) { _log.Text = "Working..."; _log.Text = await VpnService.Switch(VpnService.Profiles[_profiles.SelectedIndex]); } });
        var disconnect = Btn("Disconnect", async () => { _log.Text = "Working..."; _log.Text = await VpnService.Switch(null); });

        var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false };
        flow.Controls.Add(_providers);
        flow.Controls.Add(new Label { Text = "Location examples: NordVPN \"United Kingdom\", Mullvad \"gb lon\", ExpressVPN \"UK - London\", PIA \"uk-london\", Windscribe \"London\". " +
            "For Surfshark, Proton, CyberGhost or IPVanish, download a WireGuard (.conf) or OpenVPN (.ovpn) file from your account and pick it as the config file.",
            AutoSize = true, MaximumSize = new Size(760, 0) });
        flow.Controls.Add(Row(L("Provider"), _prov, L("Name"), _name));
        flow.Controls.Add(Row(L("Location (optional)"), _loc, L("Config"), _conf, browse));
        flow.Controls.Add(Row(add));
        flow.Controls.Add(Row(_profiles, new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Controls = { connect, disconnect, remove } }));
        flow.Controls.Add(_log);
        Controls.Add(flow);
        FillProfiles();
        _log.Text = VpnService.Active != null ? "Active: " + VpnService.Active.Name : "No profile active (switched from Lean Browser).";
    }

    void FillProfiles() { _profiles.Items.Clear(); foreach (var p in VpnService.Profiles) _profiles.Items.Add(p.Name + "  (" + VpnCatalog.Get(p.Provider).Name + (p.UsesConfig ? ", config" : "") + ")"); }
    static Label L(string t) => new() { Text = t, AutoSize = true, Margin = new Padding(3, 7, 3, 3) };
    static Button Btn(string t, Action a) { var b = new Button { Text = t, AutoSize = true }; b.Click += (_, _) => a(); return b; }
    static FlowLayoutPanel Row(params Control[] cs) { var p = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, WrapContents = false, Margin = new Padding(0) }; p.Controls.AddRange(cs); return p; }
}

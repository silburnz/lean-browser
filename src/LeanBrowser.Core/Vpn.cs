namespace LeanBrowser.Core;

public enum VpnProvider { None, NordVPN, Surfshark, ExpressVPN, ProtonVPN, Mullvad, CyberGhost, PrivateInternetAccess, IPVanish, HotspotShield, Windscribe, WireGuardConfig, OpenVpnConfig }

/// <summary>A command to hand off to an official client. Elevate = needs admin (UAC prompt).</summary>
public sealed record VpnCommand(string FileName, string Arguments, bool Elevate = false, string? Note = null);

/// <summary>What Lean Browser knows about one provider's Windows client. Paths are candidates; the first that exists wins.</summary>
public sealed record VpnProviderInfo(VpnProvider Id, string Name, string[] CliPaths, string[] AppPaths, string Automation, bool CliNeedsAdmin = false);

public static class VpnCatalog
{
    const string PF = @"C:\Program Files\";
    const string PF86 = @"C:\Program Files (x86)\";
    const string LAD = @"%LOCALAPPDATA%\";

    public static readonly VpnProviderInfo[] Providers =
    {
        new(VpnProvider.NordVPN, "NordVPN", new[] { PF + @"NordVPN\nordvpn.exe" }, new[] { PF + @"NordVPN\NordVPN.exe" },
            "Full: official CLI connects to a country/group/server and disconnects."),
        new(VpnProvider.Surfshark, "Surfshark", new string[0], new[] { PF + @"Surfshark\Surfshark.exe", PF86 + @"Surfshark\Surfshark.exe" },
            "No Windows CLI: opens the app, or activates a downloaded WireGuard/OpenVPN config."),
        new(VpnProvider.ExpressVPN, "ExpressVPN", new[] { PF86 + @"ExpressVPN\services\expressvpnctl.exe", PF + @"ExpressVPN\expressvpnctl.exe", PF + @"ExpressVPN\services\expressvpnctl.exe" },
            new[] { PF86 + @"ExpressVPN\expressvpn-ui\ExpressVPN.exe", PF + @"ExpressVPN\ExpressVPN.exe" },
            "Full (app 12.69+): expressvpnctl connect \"location\" / smart / disconnect. Needs admin, so Windows asks each time.", CliNeedsAdmin: true),
        new(VpnProvider.ProtonVPN, "Proton VPN", new string[0], new[] { PF + @"Proton\VPN\ProtonVPN.Launcher.exe", PF + @"Proton Technologies\ProtonVPN\ProtonVPN.exe" },
            "No Windows CLI (official CLI is Linux only): opens the app, or activates a downloaded WireGuard/OpenVPN config."),
        new(VpnProvider.Mullvad, "Mullvad", new[] { PF + @"Mullvad VPN\resources\mullvad.exe" }, new[] { PF + @"Mullvad VPN\Mullvad VPN.exe" },
            "Full: mullvad relay set location <country> [city], then connect / disconnect."),
        new(VpnProvider.CyberGhost, "CyberGhost", new string[0], new[] { PF + @"CyberGhost 8\CyberGhost.exe", PF86 + @"CyberGhost 8\CyberGhost.exe", PF + @"CyberGhost\CyberGhost.exe" },
            "No documented Windows CLI: opens the app, or activates a downloaded WireGuard/OpenVPN config."),
        new(VpnProvider.PrivateInternetAccess, "Private Internet Access", new[] { PF + @"Private Internet Access\piactl.exe" }, new[] { PF + @"Private Internet Access\pia-client.exe" },
            "Full: piactl background enable, set region <region>, connect / disconnect."),
        new(VpnProvider.IPVanish, "IPVanish", new string[0], new[] { PF86 + @"IPVanish\IPVanish.exe", PF + @"IPVanish\IPVanish.exe", LAD + @"IPVanish\IPVanish.exe" },
            "No Windows CLI: opens the app, or activates a downloaded OpenVPN/WireGuard config."),
        new(VpnProvider.HotspotShield, "Hotspot Shield", new string[0], new[] { PF86 + @"Hotspot Shield\bin\hsscp.exe", PF + @"Hotspot Shield\HotspotShield.exe", PF86 + @"Hotspot Shield\HotspotShield.exe" },
            "No Windows CLI and no manual configs for consumers: opens the app only."),
        new(VpnProvider.Windscribe, "Windscribe", new[] { PF + @"Windscribe\windscribe-cli.exe" }, new[] { PF + @"Windscribe\Windscribe.exe" },
            "Full: windscribe-cli connect [location] / disconnect (the app must be running)."),
        new(VpnProvider.WireGuardConfig, "WireGuard config (any provider)", new[] { PF + @"WireGuard\wireguard.exe" }, new[] { PF + @"WireGuard\wireguard.exe" },
            "Full: wireguard.exe /installtunnelservice <file.conf> and /uninstalltunnelservice <name>. Needs admin.", CliNeedsAdmin: true),
        new(VpnProvider.OpenVpnConfig, "OpenVPN config (any provider)", new[] { PF + @"OpenVPN\bin\openvpn-gui.exe" }, new[] { PF + @"OpenVPN\bin\openvpn-gui.exe" },
            "Full: openvpn-gui --command connect/disconnect <name> (config in %USERPROFILE%\\OpenVPN\\config)."),
    };

    public static VpnProviderInfo Get(VpnProvider p) => Providers.First(x => x.Id == p);

    /// <summary>First existing path, using the given existence check (File.Exists after env expansion on Windows).</summary>
    public static string? Find(IEnumerable<string> candidates, Func<string, bool> exists) => candidates.FirstOrDefault(exists);
}

/// <summary>
/// A saved whole-PC connection profile. Lean Browser is a switcher, not a VPN client: it only runs a provider's own
/// official CLI, opens its app, or installs/removes a WireGuard/OpenVPN tunnel from a config file the user downloaded.
/// </summary>
public sealed record VpnProfile(string Name, VpnProvider Provider, string Location = "", string ConfigPath = "")
{
    bool IsWg => ConfigPath.EndsWith(".conf", StringComparison.OrdinalIgnoreCase);
    bool IsOvpn => ConfigPath.EndsWith(".ovpn", StringComparison.OrdinalIgnoreCase);
    public bool UsesConfig => IsWg || IsOvpn;

    static string Cli(VpnProvider p, Func<string, bool>? exists) { var i = VpnCatalog.Get(p); return (exists != null ? VpnCatalog.Find(i.CliPaths, exists) : null) ?? i.CliPaths.FirstOrDefault() ?? ""; }
    static string App(VpnProvider p, Func<string, bool>? exists) { var i = VpnCatalog.Get(p); return (exists != null ? VpnCatalog.Find(i.AppPaths, exists) : null) ?? i.AppPaths.FirstOrDefault() ?? ""; }

    /// <summary>Commands to connect, in order.</summary>
    public IReadOnlyList<VpnCommand> Connect(Func<string, bool>? exists = null)
    {
        if (IsWg) return new[] { new VpnCommand(Cli(VpnProvider.WireGuardConfig, exists), "/installtunnelservice " + Q(ConfigPath), Elevate: true) };
        if (IsOvpn) return new[] { new VpnCommand(Cli(VpnProvider.OpenVpnConfig, exists), "--command connect " + Q(ConfigName)) };
        var loc = Location.Trim();
        switch (Provider)
        {
            case VpnProvider.NordVPN: return new[] { new VpnCommand(Cli(Provider, exists), loc.Length > 0 ? "-c -g " + Q(loc) : "-c") };
            case VpnProvider.Mullvad:
                var m = Cli(Provider, exists);
                return loc.Length > 0 ? new[] { new VpnCommand(m, "relay set location " + loc), new VpnCommand(m, "connect") } : new[] { new VpnCommand(m, "connect") };
            case VpnProvider.ExpressVPN: return new[] { new VpnCommand(Cli(Provider, exists), "connect" + (loc.Length > 0 ? " " + Q(loc) : ""), Elevate: true) };
            case VpnProvider.PrivateInternetAccess:
                var p = Cli(Provider, exists);
                var list = new List<VpnCommand> { new(p, "background enable") };
                if (loc.Length > 0) list.Add(new VpnCommand(p, "set region " + loc));
                list.Add(new VpnCommand(p, "connect"));
                return list;
            case VpnProvider.Windscribe: return new[] { new VpnCommand(Cli(Provider, exists), "connect" + (loc.Length > 0 ? " " + Q(loc) : "")) };
            case VpnProvider.None: return Array.Empty<VpnCommand>();
            default:
                return new[] { new VpnCommand(App(Provider, exists), "", Note: VpnCatalog.Get(Provider).Name + " has no Windows command line; opening the app so you can connect there.") };
        }
    }

    public IReadOnlyList<VpnCommand> Disconnect(Func<string, bool>? exists = null)
    {
        if (IsWg) return new[] { new VpnCommand(Cli(VpnProvider.WireGuardConfig, exists), "/uninstalltunnelservice " + Q(ConfigName), Elevate: true) };
        if (IsOvpn) return new[] { new VpnCommand(Cli(VpnProvider.OpenVpnConfig, exists), "--command disconnect " + Q(ConfigName)) };
        return Provider switch
        {
            VpnProvider.NordVPN => new[] { new VpnCommand(Cli(Provider, exists), "-d") },
            VpnProvider.Mullvad => new[] { new VpnCommand(Cli(Provider, exists), "disconnect") },
            VpnProvider.ExpressVPN => new[] { new VpnCommand(Cli(Provider, exists), "disconnect", Elevate: true) },
            VpnProvider.PrivateInternetAccess => new[] { new VpnCommand(Cli(Provider, exists), "disconnect") },
            VpnProvider.Windscribe => new[] { new VpnCommand(Cli(Provider, exists), "disconnect") },
            _ => Array.Empty<VpnCommand>(),
        };
    }

    /// <summary>Tunnel / config name = file name without extension (what WireGuard and OpenVPN GUI use).</summary>
    public string ConfigName
    {
        get
        {
            var f = ConfigPath.Replace('/', '\\');
            int s = f.LastIndexOf('\\'); if (s >= 0) f = f.Substring(s + 1);
            int d = f.LastIndexOf('.'); return d > 0 ? f.Substring(0, d) : f;
        }
    }

    static string Q(string s) => "\"" + s.Replace("\"", "") + "\"";

    public string Serialize() => string.Join("\t", Name.Replace('\t', ' '), Provider.ToString(), Location.Replace('\t', ' '), ConfigPath.Replace('\t', ' '));
    public static VpnProfile? Parse(string line)
    {
        var p = (line ?? "").TrimEnd('\r').Split('\t');
        if (p.Length < 2 || !Enum.TryParse<VpnProvider>(p[1], out var prov)) return null;
        return new VpnProfile(p[0], prov, p.Length > 2 ? p[2] : "", p.Length > 3 ? p[3] : "");
    }
}

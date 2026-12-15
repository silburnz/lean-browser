namespace LeanBrowser.Core;

public enum VpnProvider { None, Surfshark, NordVPN, ProtonVPN, Mullvad, WireGuardConfig, OpenVpnConfig }

/// <summary>A command to hand off to an official client. Elevate = needs admin (WireGuard tunnel services).</summary>
public sealed record VpnCommand(string FileName, string Arguments, bool Elevate = false, string? Note = null);

/// <summary>
/// A saved connection profile. Lean Browser is a switcher, not a VPN client: it only runs the provider's own
/// official CLI, opens its app, or installs/removes a WireGuard/OpenVPN tunnel from a config file the user downloaded.
/// </summary>
public sealed record VpnProfile(string Name, VpnProvider Provider, string Location = "", string ConfigPath = "")
{
    public const string NordExe = @"C:\Program Files\NordVPN\nordvpn.exe";
    public const string MullvadExe = "mullvad"; // on PATH after the Mullvad app installs
    public const string WireGuardExe = @"C:\Program Files\WireGuard\wireguard.exe";
    public const string OpenVpnGuiExe = @"C:\Program Files\OpenVPN\bin\openvpn-gui.exe";
    public const string SurfsharkExe = @"C:\Program Files\Surfshark\Surfshark.exe";
    public const string ProtonExe = @"C:\Program Files\Proton\VPN\ProtonVPN.Launcher.exe";

    /// <summary>Commands to connect, in order. Empty for providers with no CLI and no config (just open the app).</summary>
    public IReadOnlyList<VpnCommand> Connect() => Provider switch
    {
        VpnProvider.NordVPN => new[] { new VpnCommand(NordExe, Location.Length > 0 ? "-c -g " + Q(Location) : "-c") },
        VpnProvider.Mullvad => Location.Length > 0
            ? new[] { new VpnCommand(MullvadExe, "relay set location " + Location), new VpnCommand(MullvadExe, "connect") }
            : new[] { new VpnCommand(MullvadExe, "connect") },
        VpnProvider.WireGuardConfig or VpnProvider.Surfshark or VpnProvider.ProtonVPN when ConfigPath.EndsWith(".conf", StringComparison.OrdinalIgnoreCase)
            => new[] { new VpnCommand(WireGuardExe, "/installtunnelservice " + Q(ConfigPath), Elevate: true) },
        VpnProvider.OpenVpnConfig or VpnProvider.Surfshark or VpnProvider.ProtonVPN when ConfigPath.EndsWith(".ovpn", StringComparison.OrdinalIgnoreCase)
            => new[] { new VpnCommand(OpenVpnGuiExe, "--command connect " + Q(ConfigName)) },
        VpnProvider.Surfshark => new[] { new VpnCommand(SurfsharkExe, "", Note: "Surfshark has no Windows CLI; opening the app.") },
        VpnProvider.ProtonVPN => new[] { new VpnCommand(ProtonExe, "", Note: "Proton VPN has no Windows CLI; opening the app.") },
        _ => Array.Empty<VpnCommand>(),
    };

    public IReadOnlyList<VpnCommand> Disconnect() => Provider switch
    {
        VpnProvider.NordVPN => new[] { new VpnCommand(NordExe, "-d") },
        VpnProvider.Mullvad => new[] { new VpnCommand(MullvadExe, "disconnect") },
        VpnProvider.WireGuardConfig or VpnProvider.Surfshark or VpnProvider.ProtonVPN when ConfigPath.EndsWith(".conf", StringComparison.OrdinalIgnoreCase)
            => new[] { new VpnCommand(WireGuardExe, "/uninstalltunnelservice " + Q(ConfigName), Elevate: true) },
        VpnProvider.OpenVpnConfig or VpnProvider.Surfshark or VpnProvider.ProtonVPN when ConfigPath.EndsWith(".ovpn", StringComparison.OrdinalIgnoreCase)
            => new[] { new VpnCommand(OpenVpnGuiExe, "--command disconnect " + Q(ConfigName)) },
        _ => Array.Empty<VpnCommand>(),
    };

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
}

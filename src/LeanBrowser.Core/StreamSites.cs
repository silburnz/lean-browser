namespace LeanBrowser.Core;

/// <summary>
/// "Play in player" (mpv + yt-dlp) for streaming and video sites, using yt-dlp's extractor list as the guide. Kick's live
/// video is H.264 over MSE, which our (open-codec) Chromium can't decode, so it spins; mpv plays it. Matching is on the host
/// plus a path that looks like a channel, video or live page, so home pages and directories don't offer the button.
/// </summary>
public static class StreamSites
{
    public sealed class Site
    {
        public string Name = "";
        public string[] Hosts = new string[0];
        public Func<string[], bool> PathOk = _ => true;
    }

    static bool One(string[] p) => p.Length == 1;
    static bool Has(string[] p, string seg) => p.Any(x => x.Equals(seg, StringComparison.OrdinalIgnoreCase));
    static bool Digits(string s) => s.Length > 0 && s.All(char.IsDigit);

    static readonly HashSet<string> KickReserved = new(StringComparer.OrdinalIgnoreCase)
    { "browse", "categories", "category", "following", "search", "login", "signup", "settings", "dashboard", "terms-of-service", "privacy-policy", "community-guidelines", "dmca-policy", "about", "contact", "help", "faq", "subscriptions", "messages", "wallet", "transactions", "api", "ads", "brand", "careers" };
    static readonly HashSet<string> TwitchReserved = new(StringComparer.OrdinalIgnoreCase)
    { "directory", "search", "settings", "subscriptions", "inventory", "wallet", "drops", "friends", "messages", "login", "signup", "downloads", "p", "jobs", "turbo", "prime", "store", "following", "payments" };

    public static readonly Site[] Sites =
    {
        new() { Name = "Kick", Hosts = new[] { "kick.com" }, PathOk = p => (One(p) && !KickReserved.Contains(p[0])) || Has(p, "videos") || Has(p, "clips") || Has(p, "video") },
        new() { Name = "Twitch", Hosts = new[] { "twitch.tv", "m.twitch.tv", "clips.twitch.tv" }, PathOk = p => (One(p) && !TwitchReserved.Contains(p[0])) || Has(p, "videos") || Has(p, "clip") || Has(p, "video") || p.Length >= 1 && p[0] != "directory" && p.Length == 2 && p[1] == "clip" },
        new() { Name = "YouTube", Hosts = new[] { "youtube.com", "m.youtube.com", "music.youtube.com", "youtu.be" }, PathOk = p => Has(p, "watch") || Has(p, "live") || Has(p, "shorts") || Has(p, "embed") || (p.Length == 1 && p[0].Length == 11) },
        new() { Name = "Rumble", Hosts = new[] { "rumble.com" }, PathOk = p => p.Length >= 1 && (p[0].StartsWith("v", StringComparison.OrdinalIgnoreCase) && p[0].Contains("-") || Has(p, "embed")) },
        new() { Name = "Facebook", Hosts = new[] { "facebook.com", "m.facebook.com", "fb.watch", "web.facebook.com" }, PathOk = p => Has(p, "videos") || Has(p, "watch") || Has(p, "live") || Has(p, "reel") || Has(p, "share") && Has(p, "v") },
        new() { Name = "Instagram", Hosts = new[] { "instagram.com" }, PathOk = p => Has(p, "live") || Has(p, "reel") || Has(p, "reels") || Has(p, "p") || Has(p, "tv") },
        new() { Name = "X", Hosts = new[] { "x.com", "twitter.com", "mobile.twitter.com" }, PathOk = p => Has(p, "status") || Has(p, "broadcasts") || Has(p, "spaces") },
        new() { Name = "TikTok", Hosts = new[] { "tiktok.com", "m.tiktok.com", "vm.tiktok.com" }, PathOk = p => Has(p, "live") || Has(p, "video") || p.Length >= 1 && p[0].StartsWith("@") && p.Length == 1 },
        new() { Name = "Vimeo", Hosts = new[] { "vimeo.com", "player.vimeo.com" }, PathOk = p => p.Any(Digits) || Has(p, "event") },
        new() { Name = "Dailymotion", Hosts = new[] { "dailymotion.com", "dai.ly" }, PathOk = p => Has(p, "video") || Has(p, "embed") || p.Length == 1 && p[0].StartsWith("x") },
        new() { Name = "DLive", Hosts = new[] { "dlive.tv" }, PathOk = p => One(p) || Has(p, "p") || Has(p, "v") },
        new() { Name = "Trovo", Hosts = new[] { "trovo.live" }, PathOk = p => Has(p, "s") || Has(p, "clip") || Has(p, "video") || One(p) },
        new() { Name = "Bilibili", Hosts = new[] { "bilibili.com", "live.bilibili.com", "bilibili.tv" }, PathOk = p => Has(p, "video") || p.Any(Digits) || p.Any(x => x.StartsWith("BV", StringComparison.Ordinal)) },
        new() { Name = "SOOP", Hosts = new[] { "sooplive.co.kr", "play.sooplive.co.kr", "afreecatv.com", "play.afreecatv.com", "vod.sooplive.co.kr" }, PathOk = p => p.Length >= 1 },
        new() { Name = "Odysee", Hosts = new[] { "odysee.com" }, PathOk = p => p.Length >= 2 || p.Length == 1 && p[0].Contains(":") },
        new() { Name = "BitChute", Hosts = new[] { "bitchute.com", "old.bitchute.com" }, PathOk = p => Has(p, "video") || Has(p, "embed") },
        new() { Name = "Streamable", Hosts = new[] { "streamable.com" }, PathOk = p => p.Length >= 1 },
        new() { Name = "Reddit", Hosts = new[] { "reddit.com", "old.reddit.com", "v.redd.it" }, PathOk = p => Has(p, "comments") },
        new() { Name = "Niconico", Hosts = new[] { "nicovideo.jp", "live.nicovideo.jp", "nico.ms" }, PathOk = p => Has(p, "watch") || p.Length >= 1 },
        new() { Name = "Mixcloud", Hosts = new[] { "mixcloud.com" }, PathOk = p => p.Length >= 2 || Has(p, "live") },
        new() { Name = "SoundCloud", Hosts = new[] { "soundcloud.com" }, PathOk = p => p.Length >= 2 },
        new() { Name = "Bandcamp", Hosts = new[] { "bandcamp.com" }, PathOk = p => Has(p, "track") || Has(p, "album") },
        new() { Name = "Pluto TV", Hosts = new[] { "pluto.tv" }, PathOk = p => Has(p, "live-tv") || Has(p, "on-demand") },
        new() { Name = "Parler / Rokfin and others", Hosts = new[] { "rokfin.com" }, PathOk = p => Has(p, "post") || Has(p, "stream") },
        new() { Name = "Vidlii", Hosts = new[] { "vidlii.com" }, PathOk = p => Has(p, "watch") },
        new() { Name = "PeerTube", Hosts = new[] { "framatube.org", "tilvids.com" }, PathOk = p => Has(p, "w") || Has(p, "videos") },
        new() { Name = "Archive.org", Hosts = new[] { "archive.org" }, PathOk = p => Has(p, "details") },
        new() { Name = "Ted", Hosts = new[] { "ted.com" }, PathOk = p => Has(p, "talks") },
        new() { Name = "BBC iPlayer", Hosts = new[] { "bbc.co.uk" }, PathOk = p => Has(p, "iplayer") && (Has(p, "episode") || Has(p, "live")) },
        new() { Name = "Steam broadcast", Hosts = new[] { "steamcommunity.com" }, PathOk = p => Has(p, "broadcast") },
        new() { Name = "Nimo TV", Hosts = new[] { "nimo.tv" }, PathOk = p => Has(p, "live") || One(p) },
        new() { Name = "Huya", Hosts = new[] { "huya.com" }, PathOk = p => One(p) },
        new() { Name = "Douyu", Hosts = new[] { "douyu.com" }, PathOk = p => One(p) || Has(p, "topic") },
        new() { Name = "Picarto", Hosts = new[] { "picarto.tv" }, PathOk = p => One(p) || Has(p, "videopopout") },
        new() { Name = "Caffeine", Hosts = new[] { "caffeine.tv" }, PathOk = p => One(p) },
        new() { Name = "Livestream / Vimeo events", Hosts = new[] { "livestream.com" }, PathOk = p => p.Length >= 2 },
        new() { Name = "Telegram video", Hosts = new[] { "t.me" }, PathOk = p => p.Length == 2 && Digits(p[1]) },
    };

    static string Host(Uri u) { var h = u.Host.ToLowerInvariant(); return h.StartsWith("www.") ? h.Substring(4) : h; }

    /// <summary>The streaming site for this host (subdomains match too), or null.</summary>
    public static Site? SiteForHost(string host)
    {
        var h = (host ?? "").ToLowerInvariant(); if (h.StartsWith("www.")) h = h.Substring(4);
        if (h.Length == 0) return null;
        foreach (var s in Sites) foreach (var x in s.Hosts) if (h == x || h.EndsWith("." + x, StringComparison.Ordinal)) return s;
        return null;
    }

    /// <summary>Site name when this URL looks like a stream, video or channel page on a known streaming site; "" otherwise.</summary>
    public static string StreamSiteOf(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https")) return "";
        var site = SiteForHost(Host(u));
        if (site == null) return "";
        var parts = u.AbsolutePath.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return "";
        if (u.Host.EndsWith("fb.watch") || u.Host.EndsWith("youtu.be") || u.Host.EndsWith("dai.ly") || u.Host.EndsWith("v.redd.it")) return site.Name;
        return site.PathOk(parts) ? site.Name : "";
    }

    /// <summary>Should the toolbar offer "Play in player"? YouTube keeps its own rule (live/premiere/can't play, handled by its
    /// page script) since normal YouTube videos play fine; other streaming pages always offer it; any page whose video failed
    /// to decode offers it too.</summary>
    public static bool Offer(string url, bool youTubeLiveOrCantPlay, bool decodeFailed)
    {
        if (decodeFailed) return url.StartsWith("http", StringComparison.OrdinalIgnoreCase);
        var name = StreamSiteOf(url);
        if (name == "YouTube") return youTubeLiveOrCantPlay;
        return name.Length > 0;
    }

    /// <summary>MediaError codes that mean "this browser can't play it" (3 = decode, 4 = source/codec not supported).</summary>
    public static bool IsDecodeFailure(int mediaErrorCode) => mediaErrorCode == 3 || mediaErrorCode == 4;
}

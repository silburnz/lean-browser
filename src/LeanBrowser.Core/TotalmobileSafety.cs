using System.Text.RegularExpressions;

namespace LeanBrowser.Core;

/// <summary>
/// Hard rule from Neil: built-in Totalmobile features never click Book, Allocate or Release.
/// Merges the deny lists from Auto Refresh (lib/locate-refresh.js UNSAFE_RE) and Total Filters (lib/safety.js DANGER).
/// The same patterns are shipped into the injected page scripts; this copy lets C# double-check and be unit-tested.
/// </summary>
public static class TotalmobileSafety
{
    static readonly Regex Danger = new(
        @"\b(bookings?|booked|book\b|book\s*appt|book\s*appointment|allocat(?:e|ed|ion|ing)|manual\s+allocation|reassign|assign(?:ment|ed)?|release(?:d)?|save[ -]?order|save[ -]?job|submit[ -]?order|confirm[ -]?booking)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>True if a control with this visible text / title / aria-label must never be clicked by the browser.</summary>
    public static bool IsForbidden(string? controlText) => Danger.IsMatch(controlText ?? "");

    public static string DangerPatternForJs => Danger.ToString();
}

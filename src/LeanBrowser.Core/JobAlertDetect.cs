using System.Text.RegularExpressions;

namespace LeanBrowser.Core;

/// <summary>Port of job-alert/detect.js: an emergency is a row whose Order Target Date has a clock time and Status is New.</summary>
public static class JobAlertDetect
{
    static readonly Regex TimeRe = new(@"\b((?:[01]?\d|2[0-3]):[0-5]\d(?::[0-5]\d)?(?:\s*[AaPp][Mm])?)\b");
    static readonly Regex JobRe = new(@"[A-Za-z]{2,}\d+[A-Za-z0-9]*");

    public static string NormalizeHeader(string? t) => Regex.Replace((t ?? "").Replace('\u00a0', ' '), @"\s+", " ").Trim().ToLowerInvariant();

    public static string? ExtractTime(string? text)
    {
        var m = TimeRe.Match((text ?? "").Replace('\u00a0', ' '));
        return m.Success ? m.Groups[1].Value.Trim() : null;
    }

    public static bool HasTime(string? text) => ExtractTime(text) != null;

    public static bool MatchesStatus(string? cell, string? wanted)
    {
        var w = NormalizeHeader(wanted);
        return w.Length > 0 && NormalizeHeader(cell) == w;
    }

    public static string? ExtractJobNumber(string? orderText)
    {
        var text = (orderText ?? "").Replace('\u00a0', ' ').Trim();
        if (text.Length == 0) return null;
        var before = text.Split('(')[0].Trim();
        var m = JobRe.Match(before);
        if (m.Success) return m.Value.ToUpperInvariant();
        var tok = before.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return tok?.ToUpperInvariant();
    }

    /// <summary>statusFilter null = status column missing or filter turned off (time-only alerts, as in 1.2.0).</summary>
    public static bool IsEmergency(string? targetDate, string? status, string? statusFilter = "New")
        => HasTime(targetDate) && (statusFilter == null || status == null || MatchesStatus(status, statusFilter));
}

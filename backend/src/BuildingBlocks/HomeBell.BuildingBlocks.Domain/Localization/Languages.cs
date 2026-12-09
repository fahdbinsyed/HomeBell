using System.Text.RegularExpressions;

namespace HomeBell.BuildingBlocks.Domain.Localization;

/// <summary>A shipped language (plan 15, ADR-0022). Draft languages are not reviewed by a native speaker yet.</summary>
public sealed record LanguageInfo(bool Reviewed, bool RightToLeft, string EnglishName);

/// <summary>
/// The languages HomeBell ships and the server-written notification text, both generated from packages/copy
/// (<c>Languages.g.cs</c>). A school turns some on; each person picks one of them.
/// </summary>
public static partial class Languages
{
    public const string Default = "en";

    /// <summary>Unicode first-strong isolate / pop: keeps a Latin name or phone model from scrambling right-to-left text.</summary>
    private const char Isolate = '⁨';
    private const char PopIsolate = '⁩';

    public static IReadOnlyCollection<string> All => List.Keys;

    public static bool IsKnown(string? code) => code is not null && List.ContainsKey(code);

    /// <summary>Whether a school or person may choose <paramref name="code"/>: reviewed, or any shipped language when drafts are allowed.</summary>
    public static bool IsAllowed(string? code, bool allowDrafts) =>
        code is not null && List.TryGetValue(code, out var l) && (l.Reviewed || allowDrafts);

    /// <summary>
    /// The language for one person: their own choice when <paramref name="allowed"/> has it, else the school's default,
    /// else English. Without a school (<paramref name="allowed"/> null) any shipped language they chose is used.
    /// </summary>
    public static string Pick(string? chosen, IReadOnlyCollection<string>? allowed, string? schoolDefault)
    {
        if (chosen is not null && IsKnown(chosen) && (allowed is null || allowed.Contains(chosen)))
        {
            return chosen;
        }

        return schoolDefault is not null && IsKnown(schoolDefault) ? schoolDefault : Default;
    }

    /// <summary>Notification title and body in <paramref name="language"/> (English when missing), values filled in.</summary>
    public static (string Title, string Body) Notification(string language, string key, IReadOnlyDictionary<string, string>? values)
    {
        var lang = Notify.TryGetValue(language, out var texts) && texts.ContainsKey(key) ? language : Default;
        if (!Notify[lang].TryGetValue(key, out var text))
        {
            throw new ArgumentException($"Unknown notification text '{key}'.", nameof(key));
        }

        var rtl = List.TryGetValue(lang, out var info) && info.RightToLeft;
        return (Fill(text.Title, values, rtl), Fill(text.Body, values, rtl));
    }

    private static string Fill(string text, IReadOnlyDictionary<string, string>? values, bool rtl) =>
        values is null
            ? text
            : Placeholder().Replace(text, m => values.TryGetValue(m.Groups[1].Value, out var v) ? (rtl ? $"{Isolate}{v}{PopIsolate}" : v) : m.Value);

    [GeneratedRegex(@"\{(\w+)\}")]
    private static partial Regex Placeholder();
}

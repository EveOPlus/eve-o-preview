#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using EveOPreview.UI;

namespace EveOPreview.Services.Logs;

internal sealed record LogMessagePattern(string Category, LogEventKind Kind, LogTextPattern Text,
    DamageDirection? Direction = null, CombatEffect Effect = CombatEffect.Damage,
    int? MessageId = null, bool RequiresDamageColor = false);

internal sealed record LogLanguageDefinition(LogLanguage Language, string Listener, string Session,
    string[] ChannelKeys, string LocalName, string SystemSender, LogTextPattern LocalMessage,
    LogMessagePattern[] Messages, string[] HitQualities)
{
    internal IReadOnlyDictionary<string, LogMessagePattern[]> ByCategory { get; } = Messages
        .GroupBy(x => x.Category, StringComparer.Ordinal).ToDictionary(x => x.Key, x => x.ToArray(), StringComparer.Ordinal);
    internal LogMessagePattern[] Repairs { get; } = Messages.Where(x => x.Kind == LogEventKind.Repair).ToArray();
}

/// <summary>Language selection and bounded grammar matching; templates live in EveLogLanguageCatalog.</summary>
internal static class EveLogLanguages
{
    // Log numeric rendering is independent of the operating system culture. The
    // templates alone do not establish decimal-comma rendering: do not guess it.
    internal const string Number = @"(?:[0-9]{1,3}(?:,[0-9]{3})+|[0-9]+)(?:\.[0-9]+)?";
    internal static readonly LogLanguageDefinition[] All = EveLogLanguageCatalog.Create();
    private static readonly Dictionary<LogLanguage, LogLanguageDefinition[]> Manual = All.ToDictionary(x => x.Language, x => new[] { x });
    private static readonly Dictionary<LogLanguage, LogLanguageDefinition[]> Automatic = All.ToDictionary(x => x.Language,
        preferred => All.OrderBy(x => x.Language == preferred.Language ? 0 : 1).ToArray());
    private static readonly Dictionary<LogMessagePattern, LogLanguageDefinition[]> SharedWording = IndexSharedWording();

    private static Dictionary<LogMessagePattern, LogLanguageDefinition[]> IndexSharedWording()
    {
        var shared = new Dictionary<LogMessagePattern, LogLanguageDefinition[]>(ReferenceEqualityComparer.Instance);
        var groups = All.SelectMany(language => language.Messages.Select(rule => (language, rule)))
            .GroupBy(x => (x.rule.Category, x.rule.Kind, x.rule.Direction, x.rule.Effect, Text: x.rule.Text.ToString()));
        foreach (var group in groups)
        {
            var languages = group.Select(x => x.language).DistinctBy(x => x.Language).ToArray();
            if (languages.Length > 1)
                foreach (var item in group) shared.Add(item.rule, languages);
        }
        return shared;
    }

    internal static IEnumerable<LogLanguageDefinition> Candidates(LogLanguage preference, LogLanguage detected)
    {
        if (preference != LogLanguage.Automatic) return Manual.GetValueOrDefault(preference) ?? [];
        // Headers are hints because files can mix localized and English messages.
        return Automatic.GetValueOrDefault(detected) ?? All;
    }

    internal static LogLanguage? Resolve(LogLanguage preference, LogLanguage detected, LogLanguageDefinition candidate,
        LogMessagePattern rule, Match match, string text)
    {
        if (!SharedWording.TryGetValue(rule, out var shared)) return candidate.Language;
        if (rule.Kind == LogEventKind.Damage)
        {
            // French and Spanish share "de". A complete Spanish shield repair must
            // win over the French damage fragment, even with an unrelated header.
            // A veto lets automatic mode try the other grammar. Manual mode
            // leaves the foreign message unclassified.
            foreach (var other in shared)
            {
                if (other.Language == candidate.Language) continue;
                foreach (var repair in other.Repairs)
                    if (repair.Text.Match(text).Success) return null;
            }

            // Only a native hit quality distinguishes otherwise identical hits.
            // English quality and translated name hints supply no such evidence.
            var suffix = match.Groups["suffix"].ValueSpan;
            int split = suffix.LastIndexOf(" - ", StringComparison.Ordinal);
            var quality = split < 0 ? suffix : suffix[(split + 3)..];
            foreach (var language in shared)
                foreach (string native in language.HitQualities)
                    if (quality.SequenceEqual(native))
                        return language.Language == candidate.Language ? candidate.Language : null;
        }
        return preference != LogLanguage.Automatic || candidate.Language == detected ? candidate.Language : LogLanguage.Automatic;
    }

    internal static bool IsLocalChannel(string? name) => All.Any(x => x.LocalName.Equals(name, StringComparison.Ordinal));
    internal static bool IsLocalFile(string name) => All.Any(x => name.StartsWith(x.LocalName + "_", StringComparison.OrdinalIgnoreCase));
}

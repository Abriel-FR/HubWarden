using HubWarden.Core.Settings;

namespace HubWarden.Modules.Disk.Tidy;

/// <summary>
/// The rules written by the user: one word is enough, the first rule that matches wins.
/// Whole words, singular or plural, whatever the case and accents. ".csv" stands for a type of file.
/// </summary>
public static class TidyUserRules
{
    // A shorter word would be found by chance in almost any text.
    private const int ShortestInText = 3;

    /// <summary>The words of a rule, as typed.</summary>
    public static IReadOnlyList<string> WordsOf(string? words) =>
    [
        .. (words ?? string.Empty).Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(w => w.StartsWith("*.", StringComparison.Ordinal) ? w[1..] : w)
            .Where(w => w.Any(char.IsLetterOrDigit))
            .Distinct(StringComparer.OrdinalIgnoreCase),
    ];

    /// <summary>The rule for a file name, and the word that decided (null for a type of file).</summary>
    public static (TidyUserRule Rule, string? Word)? Find(IReadOnlyList<TidyUserRule> rules, string fileName)
    {
        ArgumentNullException.ThrowIfNull(rules);
        if (rules.Count == 0)
        {
            return null;
        }

        var name = new TidyWords(Path.GetFileNameWithoutExtension(fileName));
        var extension = Path.GetExtension(fileName);
        foreach (var rule in rules)
        {
            foreach (var word in WordsOf(rule.Words))
            {
                if (IsType(word) ? word.Equals(extension, StringComparison.OrdinalIgnoreCase) : Has(name, word))
                {
                    return (rule, IsType(word) ? null : word);
                }
            }
        }

        return null;
    }

    /// <summary>The same with the text of a document that nothing else recognised.</summary>
    public static TidyContent? FindInText(IReadOnlyList<TidyUserRule> rules, string text, bool isOcr)
    {
        ArgumentNullException.ThrowIfNull(rules);
        if (rules.Count == 0)
        {
            return null;
        }

        var words = new TidyWords(text, isOcr);
        foreach (var rule in rules)
        {
            if (WordsOf(rule.Words).FirstOrDefault(w => !IsType(w) && w.Count(char.IsLetterOrDigit) >= ShortestInText && Has(words, w)) is { } word)
            {
                return new TidyContent(TidyKind.Custom, [word], null, null) { Folder = rule.Folder };
            }
        }

        return null;
    }

    private static bool IsType(string word) => word[0] == '.';

    private static bool Has(TidyWords words, string word) =>
        words.Spells(word) || words.Spells(word + "s") || (word.Length > 3 && word[^1] is 's' or 'S' && words.Spells(word[..^1]));
}

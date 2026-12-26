using System.Globalization;
using System.Text;

namespace HubWarden.Modules.Disk.Tidy;

/// <summary>
/// The words of a file name, in lower case and without accents: "Facture_EDF-2026" and "FactureEDF2026" both give facture, edf, 2026.
/// Whole words only, so that "caf" is not found in "cafe".
/// </summary>
public sealed class TidyWords
{
    private readonly string[] _words;

    public TidyWords(string name) => _words = Split(name);

    public IReadOnlyList<string> All => _words;

    public string? First => _words.Length > 0 ? _words[0] : null;

    public bool Has(string word) => _words.Contains(word, StringComparer.Ordinal);

    public string? FirstOf(params ReadOnlySpan<string> words)
    {
        foreach (var word in words)
        {
            if (Has(word))
            {
                return word;
            }
        }

        return null;
    }

    /// <summary>True if words in a row spell the name, spaces aside: "credit agricole" matches "CreditAgricole" and "credit-agricole".</summary>
    public bool Spells(string name) => PlaceOf(name) >= 0;

    /// <summary>Which word starts the name, or -1.</summary>
    public int PlaceOf(string name) => PlaceOf(string.Concat(Split(name)), 0);

    /// <summary>How many times the name is there.</summary>
    public int CountOf(string name)
    {
        var wanted = string.Concat(Split(name));
        var count = 0;
        for (var place = PlaceOf(wanted, 0); place >= 0; place = PlaceOf(wanted, place + 1))
        {
            count++;
        }

        return count;
    }

    private int PlaceOf(string wanted, int from)
    {
        if (wanted.Length == 0)
        {
            return -1;
        }

        for (var start = from; start < _words.Length; start++)
        {
            var length = 0;
            for (var i = start; i < _words.Length && string.CompareOrdinal(wanted, length, _words[i], 0, _words[i].Length) == 0; i++)
            {
                length += _words[i].Length;
                if (length == wanted.Length)
                {
                    return start;
                }
            }
        }

        return -1;
    }

    /// <summary>Same folder name, whatever the case and accents.</summary>
    public static bool SameName(string a, string b) => string.Equals(Plain(a), Plain(b), StringComparison.OrdinalIgnoreCase);

    internal static string Plain(string text)
    {
        var plain = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark))
        {
            plain.Append(c == '’' ? '\'' : c);
        }

        return plain.ToString();
    }

    private static string[] Split(string name)
    {
        var text = new StringBuilder(name.Length + 8);
        var previous = ' ';
        foreach (var c in Plain(name))
        {
            var newWord = (char.IsUpper(c) && char.IsLower(previous)) || (char.IsLetterOrDigit(previous) && char.IsDigit(c) != char.IsDigit(previous));
            if (newWord)
            {
                text.Append(' ');
            }

            text.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
            previous = c;
        }

        return text.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }
}

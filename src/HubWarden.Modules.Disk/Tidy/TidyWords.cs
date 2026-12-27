using System.Globalization;
using System.Text;

namespace HubWarden.Modules.Disk.Tidy;

/// <summary>
/// The words of a file name, in lower case and without accents: "Facture_EDF-2026" and "FactureEDF2026" both give facture, edf, 2026.
/// Whole words only, so that "caf" is not found in "cafe".
/// </summary>
public sealed class TidyWords
{
    // One wrong letter in this many: "échogrophie" is accepted, short words have to be right.
    private const int LettersPerMistake = 8;

    private readonly string[] _words;
    private readonly bool _acceptsMistakes;

    /// <summary>Splits a name or a text into words.</summary>
    /// <param name="acceptsMistakes">For a text read in a picture, where a letter is often taken for another.</param>
    public TidyWords(string name, bool acceptsMistakes = false)
    {
        _words = Split(name);
        _acceptsMistakes = acceptsMistakes;
    }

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

        var accepted = _acceptsMistakes ? wanted.Length / LettersPerMistake : 0;
        for (var start = from; start < _words.Length; start++)
        {
            var length = 0;
            var mistakes = 0;
            for (var i = start; i < _words.Length && length + _words[i].Length <= wanted.Length; i++)
            {
                mistakes += Differences(wanted.AsSpan(length, _words[i].Length), _words[i]);
                if (mistakes > accepted)
                {
                    break;
                }

                length += _words[i].Length;
                if (length == wanted.Length)
                {
                    return start;
                }
            }
        }

        return -1;
    }

    private static int Differences(ReadOnlySpan<char> a, ReadOnlySpan<char> b)
    {
        var count = 0;
        for (var i = 0; i < a.Length; i++)
        {
            count += a[i] == b[i] ? 0 : 1;
        }

        return count;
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

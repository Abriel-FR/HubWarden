using System.Globalization;

namespace HubWarden.Core.Localization;

/// <summary>
/// Interface texts. The English text is written in the code and is also the key: <c>T("Scan")</c>.
/// Another language is a table "English text → translation" set once at start-up, before any view is created.
/// A missing translation shows the English text, never an error. Logs and the elevated helper stay in English.
/// </summary>
public static class L10n
{
    private static IReadOnlyDictionary<string, string> _texts = new Dictionary<string, string>();
    private static bool _zeroIsSingular;

    /// <summary>Two-letter code of the language in use ("en" or "fr").</summary>
    public static string Language { get; private set; } = "en";

    /// <summary>Format of sizes and percentages: "1.5 GB" in English, the Windows format in French ("1,5 Go").</summary>
    public static CultureInfo Numbers => Language == "en" ? CultureInfo.InvariantCulture : CultureInfo.CurrentCulture;

    /// <summary>A file date: "2026-12-26 18:05", or the usual order of the language.</summary>
    public static string FileDate(DateTime local) => T("{0:yyyy-MM-dd HH:mm}", local);

    /// <summary>Sets the language of every text read from now on.</summary>
    public static void Use(string language, IReadOnlyDictionary<string, string> texts)
    {
        ArgumentNullException.ThrowIfNull(texts);
        Language = language;
        _texts = texts;
        _zeroIsSingular = language == "fr"; // French: "0 fichier", "1 fichier", "2 fichiers".
    }

    /// <summary>The text in the current language.</summary>
    public static string T(string english) => _texts.TryGetValue(english, out var text) ? text : english;

    /// <summary>A text with values: <c>T("{0} of {1}", a, b)</c>. Numbers and dates follow the Windows region.</summary>
    public static string T(string english, params object?[] values) =>
        string.Format(CultureInfo.CurrentCulture, T(english), values);

    /// <summary>A text that depends on a count, given as {0}: <c>N(n, "{0} file", "{0} files")</c>. Extra values start at {1}.</summary>
    public static string N(long count, string one, string many, params object?[] values)
    {
        var singular = count == 1 || (count == 0 && _zeroIsSingular);
        return T(singular ? one : many, [count, .. values]);
    }
}

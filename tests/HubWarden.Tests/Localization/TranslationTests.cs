using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using HubWarden.Core.Localization;
using HubWarden.Core.Settings;
using HubWarden.Presentation.Languages;

namespace HubWarden.Tests.Localization;

/// <summary>The language is shared by the whole process, so tests that change it run alone.</summary>
[CollectionDefinition(nameof(LanguageTestGroup), DisableParallelization = true)]
public sealed class LanguageTestGroup;

/// <summary>Reads the source code: every text of the interface must have a French translation.</summary>
public sealed partial class TranslationTests
{
    private const string CSharpString = """("(?:[^"\\]|\\.)*")""";

    [GeneratedRegex(@"(?<![\w.])T\(\s*" + CSharpString)]
    private static partial Regex TextCall();

    [GeneratedRegex(@"(?<![\w.])N\(\s*[^""]+?,\s*" + CSharpString + @"\s*,\s*" + CSharpString)]
    private static partial Regex CountCall();

    [GeneratedRegex(@"\{app:T Text='([^']*)'\}")]
    private static partial Regex XamlText();

    [GeneratedRegex(@"\s(?:Text|Content|Header|PlaceholderText|Title|Message|Description|Label|OnContent|OffContent|ToolTipService\.ToolTip|AutomationProperties\.Name)=""([^""{]*[A-Za-z]{2}[^""{]*)""|<x:String>([^<]+)<")]
    private static partial Regex XamlLiteral();

    [GeneratedRegex(@"\{(\d+)[^}]*\}")]
    private static partial Regex Placeholder();

    private static string Source()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Join(folder.FullName, "global.json")))
        {
            folder = folder.Parent ?? throw new DirectoryNotFoundException("Repository not found above the tests.");
        }

        return Path.Join(folder.FullName, "src");
    }

    private static IEnumerable<string> Files(string pattern) =>
        Directory.EnumerateFiles(Source(), pattern, SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    private static HashSet<string> TextsInCode()
    {
        var texts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var code in Files("*.cs").Select(f => string.Join('\n', File.ReadLines(f).Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)))))
        {
            foreach (var literal in TextCall().Matches(code).Select(m => m.Groups[1].Value)
                .Concat(CountCall().Matches(code).SelectMany(m => new[] { m.Groups[1].Value, m.Groups[2].Value })))
            {
                texts.Add(JsonSerializer.Deserialize<string>(literal)!); // Same escapes as C# for the texts we write.
            }
        }

        foreach (var text in Files("*.xaml").SelectMany(f => XamlText().Matches(File.ReadAllText(f))).Select(m => m.Groups[1].Value))
        {
            texts.Add(System.Net.WebUtility.HtmlDecode(text));
        }

        return texts;
    }

    [Fact]
    public void Every_text_has_a_french_translation()
    {
        var french = AppLanguages.Load("fr");
        var missing = TextsInCode().Where(t => !french.TryGetValue(t, out var text) || string.IsNullOrWhiteSpace(text)).Order(StringComparer.Ordinal).ToList();
        Assert.True(missing.Count == 0, $"{missing.Count} without translation in Presentation/Languages/fr.*.json:\n{string.Join('\n', missing)}");
    }

    [Fact]
    public void No_translation_is_left_over()
    {
        var code = TextsInCode();
        var unused = AppLanguages.Load("fr").Keys.Where(k => !code.Contains(k)).Order(StringComparer.Ordinal).ToList();
        Assert.True(unused.Count == 0, $"{unused.Count} unused:\n{string.Join('\n', unused)}");
    }

    [Fact]
    public void Views_have_no_text_outside_the_translations()
    {
        string[] names = ["Hub", "Warden", "English", "Français"];
        var found = Files("*.xaml")
            .SelectMany(f => XamlLiteral().Matches(File.ReadAllText(f)).Select(m => (File: Path.GetFileName(f), Text: m.Groups[1].Value + m.Groups[2].Value)))
            .Where(t => !names.Contains(t.Text) && !t.Text.StartsWith("&#x", StringComparison.Ordinal))
            .Select(t => $"{t.File}: {t.Text}");
        Assert.Empty(found);
    }

    [Fact]
    public void Translations_keep_the_same_values()
    {
        static string Values(string text) => string.Join(',', Placeholder().Matches(text).Select(m => m.Groups[1].Value).Distinct().Order(StringComparer.Ordinal));
        Assert.All(AppLanguages.Load("fr"), t => Assert.Equal(Values(t.Key), Values(t.Value)));
    }

    [Fact]
    public void A_text_is_translated_in_one_file_only()
    {
        var keys = Files("fr.*.json")
            .SelectMany(f => JsonDocument.Parse(File.ReadAllText(f)).RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Empty(keys.GroupBy(k => k, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key));
    }

    [Theory]
    [InlineData(AppLanguage.System, "fr-CA", "fr")]
    [InlineData(AppLanguage.System, "de-DE", "en")]
    [InlineData(AppLanguage.English, "fr-FR", "en")]
    [InlineData(AppLanguage.French, "en-US", "fr")]
    public void Language_follows_Windows_unless_chosen(AppLanguage choice, string windows, string expected) =>
        Assert.Equal(expected, AppLanguages.Resolve(choice, CultureInfo.GetCultureInfo(windows)));
}

[Collection(nameof(LanguageTestGroup))]
public sealed class L10nTests : IDisposable
{
    public void Dispose() => AppLanguages.Apply(AppLanguage.English, CultureInfo.InvariantCulture);

    [Fact]
    public void French_texts_and_plurals()
    {
        AppLanguages.Apply(AppLanguage.French, CultureInfo.InvariantCulture);
        Assert.Equal("Paramètres", L10n.T("Settings"));
        Assert.Equal("Not translated", L10n.T("Not translated"));
        Assert.Equal("0 one", L10n.N(0, "{0} one", "{0} many"));
        Assert.Equal("2 many of 5", L10n.N(2, "{0} one of {1}", "{0} many of {1}", 5));
    }

    [Fact]
    public void English_uses_the_plural_for_zero()
    {
        AppLanguages.Apply(AppLanguage.English, CultureInfo.InvariantCulture);
        Assert.Equal("0 many", L10n.N(0, "{0} one", "{0} many"));
        Assert.Equal("1 one", L10n.N(1, "{0} one", "{0} many"));
    }
}

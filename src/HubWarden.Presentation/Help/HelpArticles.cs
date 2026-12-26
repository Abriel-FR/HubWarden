using CommunityToolkit.Mvvm.ComponentModel;
using HubWarden.Presentation.Updates;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Presentation.Help;

/// <summary>One line of a list in a guide: a bullet or a step number, then the text.</summary>
public sealed record HelpPoint(string Marker, string Text);

/// <summary>A titled part of a guide: an optional paragraph, then bullets or numbered steps.</summary>
public sealed record HelpSection(string Heading, string Text, IReadOnlyList<HelpPoint> Points)
{
    public bool HasText => Text.Length > 0;

    public bool HasPoints => Points.Count > 0;
}

/// <summary>A question of the FAQ and its answer.</summary>
public sealed record HelpQuestion(string Question, string Answer);

/// <summary>
/// One entry of the Help menu: a guide (sections) or the FAQ (questions).
/// Everything is shipped inside the app: Help works offline and loads nothing.
/// </summary>
public sealed record HelpTopic(string Group, string Title, string Intro, IReadOnlyList<HelpSection> Sections, IReadOnlyList<HelpQuestion> Questions)
{
    /// <summary>Set on the first topic of each group, so the menu shows the group name above it.</summary>
    public bool StartsGroup { get; init; }

    public bool IsFaq => Questions.Count > 0;

    /// <summary>True when the topic mentions every word of the search (title, text, questions, answers).</summary>
    public bool Matches(string search)
    {
        if (string.IsNullOrWhiteSpace(search))
        {
            return true;
        }

        var all = string.Join(
            ' ',
            new[] { Title, Intro }
                .Concat(Sections.SelectMany(s => s.Points.Select(p => p.Text).Prepend(s.Text).Prepend(s.Heading)))
                .Concat(Questions.SelectMany(q => new[] { q.Question, q.Answer }))).Replace('’', '\'');
        return search.Replace('’', '\'').Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .All(word => all.Contains(word, StringComparison.CurrentCultureIgnoreCase));
    }
}

/// <summary>The Help page (ST-04, v2 after client feedback): user guide per screen, FAQ, search.</summary>
public sealed class HelpViewModel : ObservableObject
{
    public static string GuideGroup => T("User guide");
    public static string FaqGroup => T("Questions");

    private HelpTopic _selected;
    private string _search = string.Empty;
    private IReadOnlyList<HelpTopic> _visible = Topics;

    public HelpViewModel()
    {
        _selected = Topics[0];
    }

    public static IReadOnlyList<HelpTopic> Topics { get; } = MarkGroups(HelpContent.All);

    /// <summary>Topics shown in the menu: all of them, or those matching the search.</summary>
    public IReadOnlyList<HelpTopic> Visible
    {
        get => _visible;
        private set => SetProperty(ref _visible, value);
    }

    public string Search
    {
        get => _search;
        set
        {
            if (SetProperty(ref _search, value ?? string.Empty))
            {
                Visible = Topics.Where(t => t.Matches(_search)).ToList();
                OnPropertyChanged(nameof(HasNoResult));
                if (Visible.Count > 0 && !Visible.Contains(Selected))
                {
                    Selected = Visible[0];
                }
            }
        }
    }

    public bool HasNoResult => Visible.Count == 0;

    public HelpTopic Selected
    {
        get => _selected;
        set => SetProperty(ref _selected, value ?? _selected);
    }

    public static Uri ProjectPage => SettingsViewModel.ProjectPage;

    public static Uri ReleaseNotesPage => SettingsViewModel.ReleaseNotesPage;

    /// <summary>Opens GitHub's form in the browser. Nothing is filled in or sent by HubWarden.</summary>
    public static Uri ReportProblemPage => new($"https://github.com/{AppUpdate.Repository}/issues/new");

    private static List<HelpTopic> MarkGroups(IEnumerable<HelpTopic> topics)
    {
        var result = new List<HelpTopic>();
        foreach (var topic in topics)
        {
            result.Add(topic with { StartsGroup = result.Count == 0 || result[^1].Group != topic.Group });
        }

        return result;
    }
}

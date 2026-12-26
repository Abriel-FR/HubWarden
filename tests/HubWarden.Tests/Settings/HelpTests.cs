using HubWarden.Core.Network;
using HubWarden.Presentation.Help;

namespace HubWarden.Tests.Settings;

public sealed class HelpTests
{
    [Fact]
    public void Guides_cover_every_screen_and_the_faq_comes_last()
    {
        var titles = HelpViewModel.Topics.Select(t => t.Title).ToList();
        foreach (var screen in new[] { "Home", "Storage", "Drivers", "Vulnerabilities", "Registry", "Settings" })
        {
            Assert.Contains(titles, t => t.StartsWith(screen, StringComparison.Ordinal));
        }

        Assert.True(HelpViewModel.Topics[^1].IsFaq);
        Assert.True(HelpViewModel.Topics[^1].Questions.Count >= 10);
        Assert.Equal(titles.Count, titles.Distinct().Count());
    }

    [Fact]
    public void Every_topic_has_content_and_groups_are_marked_once()
    {
        Assert.All(HelpViewModel.Topics, t =>
        {
            Assert.False(string.IsNullOrWhiteSpace(t.Intro));
            Assert.True(t.Sections.Count > 0 || t.Questions.Count > 0);
            Assert.All(t.Sections, s => Assert.True(s.HasText || s.HasPoints));
        });
        Assert.Equal(2, HelpViewModel.Topics.Count(t => t.StartsGroup));
    }

    [Fact]
    public void Steps_are_numbered_and_bullets_are_dots()
    {
        var start = HelpViewModel.Topics[0].Sections[0];
        Assert.Equal(["1.", "2.", "3.", "4.", "5."], start.Points.Select(p => p.Marker));
        Assert.Equal("•", HelpViewModel.Topics[0].Sections[1].Points[0].Marker);
    }

    [Fact]
    public void Search_finds_faq_answers_and_keeps_a_visible_selection()
    {
        var vm = new HelpViewModel { Search = "smartscreen" };

        Assert.Single(vm.Visible);
        Assert.True(vm.Selected.IsFaq);

        vm.Search = "no such word anywhere";
        Assert.True(vm.HasNoResult);

        vm.Search = string.Empty;
        Assert.Equal(HelpViewModel.Topics.Count, vm.Visible.Count);
    }

    [Fact]
    public void Search_needs_every_word()
    {
        var vm = new HelpViewModel { Search = "roll back" };
        Assert.All(vm.Visible, t => Assert.True(t.Matches("roll") && t.Matches("back")));
        Assert.Contains(vm.Visible, t => t.Title.StartsWith("Drivers", StringComparison.Ordinal));
    }

    [Fact]
    public void Help_links_point_to_the_project_on_github_only()
    {
        foreach (var uri in new[] { HelpViewModel.ProjectPage, HelpViewModel.ReleaseNotesPage, HelpViewModel.ReportProblemPage })
        {
            Assert.Equal("https", uri.Scheme);
            Assert.Equal("github.com", uri.Host);
            Assert.StartsWith("/Abriel-FR/HubWarden", uri.AbsolutePath, StringComparison.Ordinal);
            Assert.Empty(uri.Query);
        }
    }

    [Fact]
    public void Help_names_the_same_sources_as_the_enforced_site_list()
    {
        var vulnerabilities = HelpViewModel.Topics.Single(t => t.Title.StartsWith("Vulnerabilities", StringComparison.Ordinal));
        Assert.True(vulnerabilities.Matches("NVD CISA"));
        Assert.Contains(NetworkPolicy.Domains, d => d.Host == "nvd.nist.gov");
        Assert.Contains(NetworkPolicy.Domains, d => d.Host == "www.cisa.gov");
    }
}

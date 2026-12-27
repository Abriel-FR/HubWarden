using HubWarden.Modules.Cve;
using HubWarden.Modules.Cve.Data;
using HubWarden.Presentation.Cve;

namespace HubWarden.Tests.Cve;

public class PublisherSiteTests
{
    [Theory]
    [InlineData("https://example.com/download", "https://example.com/download")]
    [InlineData("http://www.example.com", "https://www.example.com/")]
    [InlineData(" www.example.com/app ", "https://www.example.com/app")]
    [InlineData("https://example.com/a?machine=42#id", "https://example.com/a")]
    public void Keeps_a_plain_public_address(string declared, string expected) =>
        Assert.Equal(expected, PublisherSite.Clean(declared)?.AbsoluteUri);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("+1 555 0100")]
    [InlineData("mailto:help@example.com")]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData("ms-settings:appsfeatures")]
    [InlineData(@"\\server\share\setup.exe")]
    [InlineData("https://192.168.1.10/setup")]
    [InlineData("https://localhost/setup")]
    [InlineData("https://nas.local/setup")]
    [InlineData("https://python.org@evil.example/")]
    [InlineData("https://example.com:8443/")]
    public void Refuses_anything_else(string? declared) => Assert.Null(PublisherSite.Clean(declared));

    [Fact]
    public void A_look_alike_name_is_shown_in_ascii() =>
        Assert.StartsWith("xn--", PublisherSite.DisplayHost(PublisherSite.Clean("https://pythоn.org/")!), StringComparison.Ordinal);

    [Fact]
    public void Official_page_wins_over_the_declared_one()
    {
        var python = new InstalledSoftware("Python 3.11.9 (64-bit)", "Python Software Foundation", "3.11.9150.0", null, InstallScope.User, new Uri("https://other.example/"));
        var other = python with { Name = "Some tool" };

        Assert.Equal("https://www.python.org/downloads/", PublisherSite.Of(python)?.AbsoluteUri);
        Assert.Equal("https://other.example/", PublisherSite.Of(other)?.AbsoluteUri);
        Assert.Null(PublisherSite.Of(other with { Website = null }));
        Assert.Equal("Publisher's website (python.org)", new SoftwareRowViewModel(python).PublisherLinkText);
    }

    [Fact]
    public void Official_pages_are_already_clean_https_addresses() =>
        Assert.All(VulnerabilityMatcher.OfficialSites, site => Assert.Equal(site, PublisherSite.Clean(site)?.AbsoluteUri));

    [Fact]
    public void Merging_two_entries_keeps_the_declared_address()
    {
        var list = SoftwareInventory.Build(
        [
            new("Tool", null, "1.0", null, false, null, null, InstallScope.Machine, HelpUrl: "https://tool.example/"),
            new("Tool", "Maker", "1.0", "20261001", false, null, null, InstallScope.Machine),
        ]);

        var tool = Assert.Single(list);
        Assert.Equal("Maker", tool.Publisher);
        Assert.Equal("https://tool.example/", tool.Website?.AbsoluteUri);
    }

    [Fact]
    public void An_old_copy_is_to_uninstall_not_to_update()
    {
        var old = new InstalledSoftware("WhatsApp (Outdated)", "WhatsApp", "2.2314.11", null, InstallScope.User);
        var cve = new CveSummary("CVE-2025-30401", DateTimeOffset.UnixEpoch, 6.7, "Medium", "Flaw", false, false);

        var row = new SoftwareRowViewModel(old, new SoftwareMatch(old, MatchConfidence.Medium, [cve], "2.2450.6"));

        Assert.False(row.CanUpdate);
        Assert.True(row.ShouldUninstall);
        Assert.Contains("uninstall", row.FixText, StringComparison.Ordinal);
    }
}

using HubWarden.Core.Health;
using HubWarden.Presentation.Home;

namespace HubWarden.Tests.Home;

public sealed class HealthScoreTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_healthy_pc_scores_100()
    {
        var result = HealthScore.Compute(
            new HealthSnapshot(
                new DiskHealth(Now, @"C:\", 50, 100, []),
                new DriverHealth(Now, 40, 0, 3),
                new VulnerabilityHealth(Now, Now, 0, 0, 4, []),
                new RegistryHealth(Now, 0, 2, 0)),
            Now);

        Assert.Equal(100, result.Score);
        Assert.Equal("Good shape", result.Label);
        Assert.Empty(result.Actions);
        Assert.All(result.TabKinds.Values, k => Assert.Equal("Good", k));
    }

    [Fact]
    public void Sure_findings_lower_the_score_with_caps_and_the_biggest_action_first()
    {
        var result = HealthScore.Compute(
            new HealthSnapshot(
                new DiskHealth(Now, @"C:\", 96, 100, []),
                new DriverHealth(Now, 40, 1, 0),
                new VulnerabilityHealth(Now, Now, 10, 3, 50, []),
                new RegistryHealth(Now, 25, 9, 1)),
            Now);

        // cve: 30 (cap) + 20 (cap) ; disk 10 ; drivers 5 ; registry 5 + 3
        Assert.Equal(100 - 30 - 20 - 10 - 5 - 5 - 3, result.Score);
        Assert.Equal("At risk", result.Label);

        // Card rings: 100 minus twice the area's points; no result means no ring value.
        Assert.Equal(0, result.AreaScore("cve"));
        Assert.Equal(80, result.AreaScore("disk"));
        Assert.Equal(90, result.AreaScore("drivers"));
        Assert.Equal(84, result.AreaScore("registry"));
        Assert.Null(result.AreaScore("security"));
        Assert.Equal("Critical", result.Kind);
        Assert.Equal("cve", result.Actions[0].TabId);
        Assert.Equal(30, result.Actions[0].Points);
        Assert.Equal("Critical", result.TabKinds["cve"]);
        Assert.Equal("Critical", result.TabKinds["disk"]);
    }

    [Fact]
    public void Security_choices_and_unknown_points_never_count()
    {
        var checks = SecurityRules.Order.Select((id, i) => new SecurityCheck(id, id, i % 2 == 0 ? SecurityState.Optional : SecurityState.Unknown, string.Empty)).ToList();

        var result = HealthScore.Compute(new HealthSnapshot(Security: new SecurityHealth(Now, checks)), Now);

        Assert.Equal(100, result.Score);
        Assert.Empty(result.Actions);
    }

    [Fact]
    public void An_open_door_costs_half_its_weight_and_says_what_to_close()
    {
        var checks = new List<SecurityCheck> { new(SecurityRules.RemoteDesktopId, "Remote Desktop", SecurityState.Warning, "Open") };

        var action = Assert.Single(HealthScore.Compute(new HealthSnapshot(Security: new SecurityHealth(Now, checks)), Now).Actions);

        Assert.Equal(("security", 5, "Close Remote Desktop if you do not use it"), (action.TabId, action.Points, action.Text));
    }

    [Fact]
    public void To_check_items_never_count()
    {
        var result = HealthScore.Compute(
            new HealthSnapshot(Vulnerabilities: new VulnerabilityHealth(Now, Now, 0, 0, 30, []), Registry: new RegistryHealth(Now, 0, 12, 0)),
            Now);

        Assert.Equal(100, result.Score);
    }

    [Fact]
    public void Old_results_are_not_counted_but_flagged()
    {
        var result = HealthScore.Compute(new HealthSnapshot(Drivers: new DriverHealth(Now.AddDays(-20), 40, 2, 0)), Now);

        Assert.Equal(100, result.Score);
        Assert.Equal(["drivers"], result.Stale);
        Assert.Equal("Neutral", result.TabKinds["drivers"]);
    }

    [Fact]
    public void Without_the_vulnerability_database_nothing_is_assumed()
    {
        var result = HealthScore.Compute(new HealthSnapshot(Vulnerabilities: new VulnerabilityHealth(Now, null, 0, 0, 0, [])), Now);

        Assert.Equal(100, result.Score);
        Assert.Equal("Neutral", result.TabKinds["cve"]);
    }

    [Fact]
    public void Windows_protections_count_only_when_windows_says_they_are_off()
    {
        var security = new SecurityHealth(Now,
        [
            new SecurityCheck("antivirus", "Antivirus", SecurityState.Off, "Off"),
            new SecurityCheck("uac", "User Account Control", SecurityState.Warning, "Never asks"),
            new SecurityCheck("firewall", "Firewall", SecurityState.Unknown, "Not reported"),
        ]);

        var result = HealthScore.Compute(new HealthSnapshot(Security: security), Now);

        Assert.Equal(100 - 20 - 5, result.Score);
        Assert.Equal("security", result.Actions[0].TabId);
        Assert.Equal("Turn on Antivirus", result.Actions[0].Text);
        Assert.Equal("Critical", result.TabKinds["security"]);
        Assert.True(result.AreaScore("security") < 100, "A protection turned off must lower its own sector.");
    }

    [Theory]
    [InlineData("AMD Ryzen 5 5600X 6-Core Processor", "Ryzen 5 5600X")]
    [InlineData("Intel(R) Core(TM) i7-12700K CPU @ 3.60GHz", "Core i7-12700K")]
    [InlineData("13th Gen Intel(R) Core(TM) i5-13400F", "13th Gen Core i5-13400F")]
    public void Processor_names_are_shortened_for_the_tile(string full, string expected) =>
        Assert.Equal(expected, HomeViewModel.ShortProcessor(full));

    [Theory]
    [InlineData("NVIDIA GeForce RTX 4070", "RTX 4070")]
    [InlineData("AMD Radeon RX 7800 XT + Microsoft Basic Display Adapter", "RX 7800 XT")]
    [InlineData("Intel(R) UHD Graphics 770", "UHD Graphics 770")]
    public void Graphics_names_are_shortened_for_the_tile(string full, string expected) =>
        Assert.Equal(expected, HomeViewModel.ShortGraphics(full));
}

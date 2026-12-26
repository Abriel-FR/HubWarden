using System.Globalization;
using System.Text.RegularExpressions;
using HubWarden.Core.Health;
using HubWarden.Core.Settings;
using HubWarden.Presentation.Home;
using HubWarden.Presentation.Languages;
using HubWarden.Presentation.Report;
using HubWarden.Tests.Localization;

namespace HubWarden.Tests.Report;

/// <summary>Alone: one test changes the language of the process.</summary>
[Collection(nameof(LanguageTestGroup))]
public sealed partial class HealthReportTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 9, 42, 0, TimeSpan.Zero);
    private readonly string _cache = Path.Join(Path.GetTempPath(), $"hw-report-{Guid.NewGuid():N}.json");

    public void Dispose()
    {
        File.Delete(_cache);
        AppLanguages.Apply(AppLanguage.English, CultureInfo.InvariantCulture);
    }

    [GeneratedRegex("""<script|\son\w+=|javascript:|<iframe|<img|<link|@import|url\((?!#)|(?:href|src)=""", RegexOptions.IgnoreCase)]
    private static partial Regex Active();

    private sealed class FakeSystem : ISystemInfo
    {
        public MachineInfo ReadMachine() => new("PC-SALON", "Windows 11 Home 24H2", "AMD Ryzen 5 5600X 6-Core Processor", "NVIDIA GeForce RTX 4070", 34359738368,
            [new DiskSpace(@"C:\", 1_000_000_000_000, 380_000_000_000)]);

        public IReadOnlyList<SecurityCheck> ReadSecurity() =>
            [new("antivirus", "Antivirus", SecurityState.Good, "SomeShield Free"), new("uac", "User Account Control", SecurityState.Good, "On")];
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static HealthSnapshot Full()
    {
        var flaw = new FlawItem("7-Zip", "CVE-2025-0411", "HIGH", "Opening a crafted archive <script>alert(1)</script> can run code.", true);
        return new HealthSnapshot(
            new DiskHealth(Now, @"C:\", 620_000_000_000, 1_000_000_000_000, [new FolderSize(@"C:\Secret & Co", 5_000_000_000)]),
            new DriverHealth(Now, 143, 1, 2, ["Anna's headset"]),
            new VulnerabilityHealth(Now, Now, 1, 1, 3, [flaw], [new VulnerableProgram("7-Zip", "23.01", 3, flaw, "24.09")]),
            new RegistryHealth(Now, 12, 1, 0));
    }

    private async Task<HomeViewModel> HomeAsync(HealthSnapshot snapshot)
    {
        HealthStore.Save(_cache, snapshot);
        static T None<T>() => throw new InvalidOperationException("No check expected.");
        var home = new HomeViewModel(
            new FakeSystem(),
            new FixedClock(),
            new HomeChecks(_ => None<Task<DriverHealth>>(), _ => None<Task<RegistryHealth>>(), _ => None<Task<VulnerabilityHealth>>(), (_, _) => None<Task<DiskHealth>>()),
            _cache,
            drives: () => [new DriveHealthItem(@"C:\", DriveHealthState.Healthy, "Healthy · 41 °C")]);
        await home.EnsureLoadedAsync();
        return home;
    }

    private static string Decode(string html) => System.Net.WebUtility.HtmlDecode(html);

    [Fact]
    public async Task The_full_report_says_what_Home_says()
    {
        var home = await HomeAsync(Full());

        var html = HealthReport.Build(home, ReportAudience.Owner, "1.5.0", Now);
        var text = Decode(html);

        Assert.All(
            ["PC-SALON", "Ryzen 5 5600X", $">{home.ScoreText}<", home.ScoreLabel, "7-Zip 23.01", "CVE-2025-0411", "24.09", "Anna's headset", "SomeShield Free", "41 °C", @"C:\Secret & Co", "HubWarden 1.5.0"],
            expected => Assert.Contains(expected, text, StringComparison.Ordinal));
        Assert.All(home.Health.Actions, a => Assert.Contains($"{a.Text}<span>+{a.Points}<", text, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_version_to_share_names_no_PC_program_device_or_folder()
    {
        var html = Decode(HealthReport.Build(await HomeAsync(Full()), ReportAudience.Sharing, "1.5.0", Now));

        Assert.All(
            ["PC-SALON", "7-Zip", "CVE-2025", "24.09", "Anna", "SomeShield", "Secret"],
            secret => Assert.DoesNotContain(secret, html, StringComparison.OrdinalIgnoreCase));
        Assert.Contains("1 vulnerable program", html, StringComparison.Ordinal);
        Assert.Contains("Ryzen 5 5600X", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ReportAudience.Owner)]
    [InlineData(ReportAudience.Sharing)]
    public async Task The_page_cannot_run_or_load_anything(ReportAudience audience)
    {
        var html = HealthReport.Build(await HomeAsync(Full()), audience, "1.5.0", Now);

        Assert.DoesNotMatch(Active(), html);
        Assert.Contains("default-src 'none'", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Results_saved_by_an_older_version_and_missing_ones_still_make_a_report()
    {
        var old = Full() with
        {
            Disk = null,
            Registry = null,
            Drivers = new DriverHealth(Now, 143, 1, 2),
            Vulnerabilities = new VulnerabilityHealth(Now, Now, 2, 1, 3, []),
        };

        var text = Decode(HealthReport.Build(await HomeAsync(old), ReportAudience.Owner, "1.5.0", Now));

        Assert.Contains("Refresh Home before the next export", text, StringComparison.Ordinal);
        Assert.Contains("Not checked yet", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Export_saves_the_chosen_version_and_opens_it()
    {
        var home = await HomeAsync(Full());
        var file = _cache + ".html";
        string? suggested = null;
        string? opened = null;
        home.ChooseReportAsync = () => Task.FromResult<ReportAudience?>(ReportAudience.Sharing);
        home.PickReportPathAsync = name =>
        {
            suggested = name;
            return Task.FromResult<string?>(file);
        };
        home.OpenReportAsync = path =>
        {
            opened = path;
            return Task.FromResult(true);
        };
        try
        {
            await home.ExportReportCommand.ExecuteAsync(null);

            Assert.Equal("HubWarden health report 2026-12-27", suggested);
            Assert.Equal(file, opened);
            Assert.True(home.ExportSucceeded);
            Assert.Contains(file, home.ExportMessage, StringComparison.Ordinal);
            Assert.DoesNotContain("PC-SALON", await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken), StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task Cancelling_saves_nothing_and_a_failed_save_is_explained()
    {
        var home = await HomeAsync(Full());
        var picked = 0;
        home.ChooseReportAsync = () => Task.FromResult<ReportAudience?>(null);
        home.PickReportPathAsync = _ =>
        {
            picked++;
            return Task.FromResult<string?>(Path.Join(_cache + "-missing", "report.html"));
        };

        await home.ExportReportCommand.ExecuteAsync(null);
        Assert.Equal(0, picked);
        Assert.False(home.HasExportMessage);

        home.ChooseReportAsync = () => Task.FromResult<ReportAudience?>(ReportAudience.Owner);
        await home.ExportReportCommand.ExecuteAsync(null);
        Assert.False(home.ExportSucceeded);
        Assert.StartsWith("The report could not be saved", home.ExportMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_report_follows_the_language_of_the_app()
    {
        AppLanguages.Apply(AppLanguage.French, CultureInfo.InvariantCulture);

        var html = HealthReport.Build(await HomeAsync(Full()), ReportAudience.Owner, "1.5.0", Now);

        Assert.Contains("<html lang=\"fr\">", html, StringComparison.Ordinal);
        Assert.Contains("Rapport de santé du PC", Decode(html), StringComparison.Ordinal);
    }
}

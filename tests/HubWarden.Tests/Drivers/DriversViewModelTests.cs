using HubWarden.Modules.Drivers;
using HubWarden.Presentation.Drivers;
using static HubWarden.Tests.Drivers.DriverInventoryTests;

namespace HubWarden.Tests.Drivers;

public class DriversViewModelTests
{
    private static DriversViewModel Create(params InstalledDriver[] drivers) => Create(drivers, []);

    internal static DriversViewModel Create(InstalledDriver[] drivers, DriverOffer[] offers) =>
        new(
            _ => Task.FromResult<IReadOnlyList<InstalledDriver>>(drivers),
            _ => Task.FromResult<IReadOnlyList<DriverOffer>>(offers),
            e => e.Message,
            TimeProvider.System);

    [Fact]
    public async Task Windows_drivers_are_counted_apart_and_hidden_by_default()
    {
        var vm = Create(Driver("Audio"), Driver("Root port", inf: "machine.inf"), Driver("Broken", inf: "usb.inf", problem: 43));
        await vm.EnsureLoadedAsync();

        Assert.Equal(2, vm.DriverCount);
        Assert.Equal(1, vm.SystemCount);
        Assert.Equal(1, vm.ProblemCount);
        Assert.Equal(["Broken", "Audio"], vm.Rows.Select(r => r.Name));
        Assert.Equal("Broken", vm.SelectedRow?.Name);

        vm.Filter = DriverFilter.System;
        Assert.Equal(["Root port"], vm.Rows.Select(r => r.Name));
        Assert.True(vm.IsSystemFilter);
    }

    [Fact]
    public async Task Search_matches_name_category_and_publisher()
    {
        var vm = Create(Driver("Audio"), Driver("Wi-Fi", category: "Network", provider: "Intel"));
        await vm.EnsureLoadedAsync();

        vm.SearchText = "intel";
        Assert.Equal(["Wi-Fi"], vm.Rows.Select(r => r.Name));
        vm.SearchText = "sound";
        Assert.Equal(["Audio"], vm.Rows.Select(r => r.Name));
        vm.FilterCommand.Execute("Problems");
        Assert.Empty(vm.Rows);
        Assert.True(vm.IsEmpty);
    }

    [Fact]
    public async Task Cards_filter_the_list_and_clicking_the_active_card_goes_back_to_all()
    {
        var vm = Create(Driver("Audio"), Driver("Root port", inf: "machine.inf"));
        await vm.EnsureLoadedAsync();
        Assert.False(vm.HasProblems);

        vm.FilterCommand.Execute("UpToDate");
        Assert.True(vm.IsUpToDateFilter);
        Assert.Equal(["Audio"], vm.Rows.Select(r => r.Name));

        vm.FilterCommand.Execute("UpToDate");
        Assert.Equal(DriverFilter.All, vm.Filter);

        vm.FilterCommand.Execute("System");
        vm.FilterCommand.Execute("System");
        Assert.True(vm.IsAllFilter);
    }

    [Fact]
    public async Task Read_error_is_shown_instead_of_crashing()
    {
        var vm = new DriversViewModel(_ => throw new InvalidOperationException("boom"), _ => Task.FromResult<IReadOnlyList<DriverOffer>>([]), e => e.Message, TimeProvider.System);
        await vm.EnsureLoadedAsync();
        Assert.True(vm.HasError);
        Assert.Equal("boom", vm.Error);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public void Row_meta_joins_category_publisher_version_and_date()
    {
        var row = new DriverRowViewModel(Driver("Audio"), new DateOnly(2026, 12, 16));
        Assert.Equal("Sound · Realtek · 1.2.3.4 · 2024-08-12", row.Meta);
        Assert.Equal("Up to date", row.StatusText);
    }

    [Fact]
    public async Task Windows_update_offer_marks_the_driver_and_fills_the_counters()
    {
        var offer = new DriverOffer("guid-1", "Realtek - Audio - 6.0.9733.1", "PCI\\VEN_Audio", "Realtek", "Audio", new DateOnly(2025, 10, 3));
        var vm = Create([Driver("Audio"), Driver("Wi-Fi")], [offer]);
        await vm.EnsureLoadedAsync();
        Assert.Equal(0, vm.UpdateCount);
        Assert.Contains("Check for updates", vm.Summary, StringComparison.Ordinal);

        await vm.CheckUpdatesCommand.ExecuteAsync(null);

        Assert.Equal(1, vm.UpdateCount);
        Assert.Equal(1, vm.UpToDateCount);
        var row = vm.Rows.Single(r => r.Name == "Audio");
        Assert.Equal(DriverStatus.UpdateAvailable, row.Status);
        Assert.Equal("6.0.9733.1 · 2025-10-03", row.OfferedText);
        Assert.Equal("Critical", row.StatusKind);
        Assert.Contains("checked with Windows Update", vm.Summary, StringComparison.Ordinal);

        vm.Filter = DriverFilter.Updates;
        Assert.Equal(["Audio"], vm.Rows.Select(r => r.Name));
    }

    [Fact]
    public async Task Windows_update_failure_keeps_the_local_list()
    {
        var vm = new DriversViewModel(
            _ => Task.FromResult<IReadOnlyList<InstalledDriver>>([Driver("Audio")]),
            _ => throw new InvalidOperationException("offline"),
            e => "No internet: " + e.Message,
            TimeProvider.System);
        await vm.CheckUpdatesCommand.ExecuteAsync(null);

        Assert.False(vm.HasError);
        Assert.Equal("No internet: offline", vm.UpdateError);
        Assert.Single(vm.Rows);
        Assert.Contains("Check for updates", vm.Summary, StringComparison.Ordinal);
    }
}

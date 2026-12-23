using System.Buffers.Binary;
using HubWarden.Core.Health;

namespace HubWarden.Tests.Disk;

public class DriveHealthTests
{
    private static byte[] Log(byte warnings = 0, ushort kelvin = 314, byte spare = 100, byte wear = 7)
    {
        var log = new byte[NvmeHealthLog.Length];
        log[0] = warnings;
        BinaryPrimitives.WriteUInt16LittleEndian(log.AsSpan(1), kelvin);
        log[3] = spare;
        log[4] = 10;
        log[5] = wear;
        BinaryPrimitives.WriteUInt64LittleEndian(log.AsSpan(48), 48_000_000);
        BinaryPrimitives.WriteUInt64LittleEndian(log.AsSpan(128), 8_214);
        BinaryPrimitives.WriteUInt64LittleEndian(log.AsSpan(160), 3);
        return log;
    }

    private static DriveHealth Nvme(byte[] log, WindowsDriveVerdict verdict = WindowsDriveVerdict.Healthy) =>
        new("SSD", DriveBus.Nvme, true, verdict, NvmeHealthLog.Parse(log));

    [Fact]
    public void Nvme_log_fields_are_read_at_the_offsets_of_the_specification()
    {
        var log = NvmeHealthLog.Parse(Log());

        Assert.NotNull(log);
        Assert.Equal(NvmeWarnings.None, log.Warnings);
        Assert.Equal(41, log.TemperatureCelsius);
        Assert.Equal(100, log.SparePercent);
        Assert.Equal(10, log.SpareThresholdPercent);
        Assert.Equal(7, log.WearPercent);
        Assert.Equal(24.576e12, log.BytesWritten);
        Assert.Equal(8_214, log.PowerOnHours);
        Assert.Equal(3, log.MediaErrors);
    }

    [Fact]
    public void Data_that_cannot_be_a_health_log_is_ignored()
    {
        Assert.Null(NvmeHealthLog.Parse(new byte[100]));
        Assert.Null(NvmeHealthLog.Parse(new byte[NvmeHealthLog.Length]));
        Assert.Null(NvmeHealthLog.Parse(Log(spare: 255)));
    }

    [Fact]
    public void Missing_temperature_is_unknown_not_minus_273() =>
        Assert.Null(NvmeHealthLog.Parse(Log(kelvin: 0))!.TemperatureCelsius);

    [Theory]
    [InlineData(0, 7, DriveHealthState.Healthy)]
    [InlineData(0, 89, DriveHealthState.Healthy)]
    [InlineData(0, 90, DriveHealthState.Watch)]
    [InlineData(0, 255, DriveHealthState.Watch)]
    [InlineData(2, 7, DriveHealthState.Watch)]
    [InlineData(1, 7, DriveHealthState.Critical)]
    [InlineData(4, 7, DriveHealthState.Critical)]
    [InlineData(8, 7, DriveHealthState.Critical)]
    [InlineData(10, 7, DriveHealthState.Critical)]
    public void Nvme_state_follows_what_the_drive_reports(byte warnings, byte wear, DriveHealthState expected) =>
        Assert.Equal(expected, Nvme(Log(warnings, wear: wear)).State);

    [Theory]
    [InlineData(DriveBus.Sata, WindowsDriveVerdict.Healthy, DriveHealthState.Healthy)]
    [InlineData(DriveBus.Sata, WindowsDriveVerdict.Warning, DriveHealthState.Watch)]
    [InlineData(DriveBus.Sata, WindowsDriveVerdict.Unhealthy, DriveHealthState.Critical)]
    [InlineData(DriveBus.Sata, WindowsDriveVerdict.Unknown, DriveHealthState.NotReported)]
    [InlineData(DriveBus.Usb, WindowsDriveVerdict.Healthy, DriveHealthState.NotReported)]
    [InlineData(DriveBus.Usb, WindowsDriveVerdict.Unhealthy, DriveHealthState.Critical)]
    public void Without_a_log_the_windows_verdict_counts_except_a_blind_healthy_on_usb(DriveBus bus, WindowsDriveVerdict verdict, DriveHealthState expected) =>
        Assert.Equal(expected, new DriveHealth("Drive", bus, null, verdict, null).State);

    [Fact]
    public void Windows_verdict_wins_over_a_clean_log() =>
        Assert.Equal(DriveHealthState.Critical, Nvme(Log(), WindowsDriveVerdict.Unhealthy).State);

    [Fact]
    public void The_worst_drive_of_a_volume_counts()
    {
        var bad = Nvme(Log(warnings: 4));
        Assert.Same(bad, DriveHealth.Worst([DriveHealth.NotReported, bad, Nvme(Log())]));
        Assert.Same(DriveHealth.NotReported, DriveHealth.Worst([]));
    }
}

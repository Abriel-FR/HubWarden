using System.Buffers.Binary;

namespace HubWarden.Core.Health;

/// <summary>What an NVMe drive says about itself (SMART / Health Information log, page 02h of the NVMe specification).</summary>
public sealed record NvmeHealthLog(
    NvmeWarnings Warnings,
    int? TemperatureCelsius,
    int SparePercent,
    int SpareThresholdPercent,
    int WearPercent,
    double BytesWritten,
    double PowerOnHours,
    double MediaErrors)
{
    public const int Length = 512;

    // One "data unit" of the log is 1000 blocks of 512 bytes.
    private const double DataUnitBytes = 512_000;

    /// <summary>Null when the data is too short or cannot be a health log (some controllers answer with zeros).</summary>
    public static NvmeHealthLog? Parse(ReadOnlySpan<byte> log)
    {
        if (log.Length < Length)
        {
            return null;
        }

        var kelvin = BinaryPrimitives.ReadUInt16LittleEndian(log[1..]);
        var spare = log[3];
        var threshold = log[4];
        var hours = BinaryPrimitives.ReadUInt128LittleEndian(log[128..]);
        if (spare > 100 || threshold > 100 || (kelvin == 0 && spare == 0 && hours == UInt128.Zero))
        {
            return null;
        }

        var celsius = kelvin - 273;
        return new NvmeHealthLog(
            (NvmeWarnings)log[0],
            celsius is > -40 and < 150 ? celsius : null,
            spare,
            threshold,
            log[5],
            ReadUInt128(log[48..]) * DataUnitBytes,
            (double)hours,
            ReadUInt128(log[160..]));
    }

    private static double ReadUInt128(ReadOnlySpan<byte> value) => (double)BinaryPrimitives.ReadUInt128LittleEndian(value);
}

/// <summary>"Critical warning" bits of the NVMe health log.</summary>
[Flags]
public enum NvmeWarnings
{
    None = 0,
    SpareLow = 1,
    Temperature = 2,
    ReliabilityDegraded = 4,
    ReadOnly = 8,
    BackupFailed = 16,
    PersistentMemory = 32,
}

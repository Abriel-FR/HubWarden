using System.Buffers.Binary;
using System.Management;
using System.Runtime.InteropServices;
using System.Text;
using HubWarden.Core.Health;
using HubWarden.Core.Logging;
using Microsoft.Win32.SafeHandles;

namespace HubWarden.Platform;

/// <summary>
/// Drive health without admin rights: drives are opened with no access to their content (access 0, metadata only) and
/// asked two standard read-only questions, "which drive are you?" and, for NVMe, "what is your health log?".
/// Windows' own verdict (Storage API, the one of "Get-PhysicalDisk") completes it. No command is sent through to SATA or USB drives.
/// </summary>
public sealed partial class DriveHealthReader : IDriveHealthReader
{
    private const uint IoctlStorageQueryProperty = 0x002D1400;
    private const uint IoctlVolumeGetVolumeDiskExtents = 0x00560000;
    private const uint ShareReadWrite = 0x3;
    private const uint OpenExisting = 3;

    private const int StorageDeviceProperty = 0;
    private const int StorageDeviceProtocolSpecificProperty = 50;
    private const int ProtocolTypeNvme = 3;
    private const int NvmeDataTypeLogPage = 2;
    private const int NvmeHealthLogPage = 2;

    // STORAGE_PROPERTY_QUERY header, then STORAGE_PROTOCOL_SPECIFIC_DATA (10 DWORDs), then the log itself.
    private const int QueryHeader = 8;
    private const int ProtocolData = 40;

    public IReadOnlyDictionary<string, DriveHealth> Read(IReadOnlyList<string> roots)
    {
        ArgumentNullException.ThrowIfNull(roots);
        var verdicts = ReadVerdicts();
        var result = new Dictionary<string, DriveHealth>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots)
        {
            result[root] = ReadVolume(root, verdicts);
        }

        return result;
    }

    private static DriveHealth ReadVolume(string root, Dictionary<uint, (WindowsDriveVerdict Verdict, bool? IsSsd)> verdicts)
    {
        // Only "X:\" is ever opened, whatever the caller gives.
        if (root.Length < 2 || !char.IsAsciiLetter(root[0]) || root[1] != ':')
        {
            return DriveHealth.NotReported;
        }

        using var volume = Open($@"\\.\{root[0]}:");
        if (volume.IsInvalid)
        {
            return DriveHealth.NotReported;
        }

        var numbers = ReadDriveNumbers(volume);
        return numbers.Count == 1
            ? ReadDrive(volume, numbers[0], verdicts)
            : DriveHealth.Worst(numbers.Select(n =>
            {
                using var drive = Open($@"\\.\PhysicalDrive{n}");
                return drive.IsInvalid ? DriveHealth.NotReported : ReadDrive(drive, n, verdicts);
            }));
    }

    private static DriveHealth ReadDrive(SafeFileHandle handle, uint number, Dictionary<uint, (WindowsDriveVerdict Verdict, bool? IsSsd)> verdicts)
    {
        var (model, bus) = ReadDescriptor(handle);

        // Laptops often put an NVMe drive behind an Intel "RAID" controller: ask it too, it simply refuses if it cannot answer.
        var nvme = bus is DriveBus.Nvme or DriveBus.Raid ? ReadNvmeLog(handle) : null;
        var known = verdicts.TryGetValue(number, out var windows);
        return new DriveHealth(
            model,
            bus,
            nvme is not null || bus == DriveBus.Nvme ? true : known ? windows.IsSsd : null,
            known ? windows.Verdict : WindowsDriveVerdict.Unknown,
            nvme);
    }

    // VOLUME_DISK_EXTENTS: count (padded to 8 bytes), then 24 bytes per extent starting with the drive number.
    private static List<uint> ReadDriveNumbers(SafeFileHandle volume)
    {
        var buffer = new byte[8 + (24 * 32)];
        var read = Query(volume, IoctlVolumeGetVolumeDiskExtents, [], buffer);
        var numbers = new List<uint>();
        if (read < 8)
        {
            return numbers;
        }

        var count = BinaryPrimitives.ReadUInt32LittleEndian(buffer);
        for (var i = 0; i < count && 8 + (24 * (i + 1)) <= read; i++)
        {
            var number = BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(8 + (24 * i)));
            if (!numbers.Contains(number))
            {
                numbers.Add(number);
            }
        }

        return numbers;
    }

    // STORAGE_DEVICE_DESCRIPTOR: product text offset at 16, bus type at 28.
    private static (string Model, DriveBus Bus) ReadDescriptor(SafeFileHandle handle)
    {
        var query = new byte[12];
        BinaryPrimitives.WriteInt32LittleEndian(query, StorageDeviceProperty);
        var buffer = new byte[1024];
        var read = Query(handle, IoctlStorageQueryProperty, query, buffer);
        if (read < 32)
        {
            return (string.Empty, DriveBus.Unknown);
        }

        var offset = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(16));
        var model = string.Empty;
        if (offset > 0 && offset < read)
        {
            var text = buffer.AsSpan(offset, read - offset);
            var end = text.IndexOf((byte)0);
            model = Encoding.ASCII.GetString(end < 0 ? text : text[..end]).Trim();
        }

        var bus = (DriveBus)BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(28));
        return (model, bus);
    }

    // Layout and checks from https://learn.microsoft.com/windows/win32/fileio/working-with-nvme-devices
    private static NvmeHealthLog? ReadNvmeLog(SafeFileHandle handle)
    {
        var buffer = new byte[QueryHeader + ProtocolData + NvmeHealthLog.Length];
        var span = buffer.AsSpan();
        BinaryPrimitives.WriteInt32LittleEndian(span, StorageDeviceProtocolSpecificProperty);
        BinaryPrimitives.WriteInt32LittleEndian(span[8..], ProtocolTypeNvme);
        BinaryPrimitives.WriteInt32LittleEndian(span[12..], NvmeDataTypeLogPage);
        BinaryPrimitives.WriteInt32LittleEndian(span[16..], NvmeHealthLogPage);
        BinaryPrimitives.WriteInt32LittleEndian(span[24..], ProtocolData);
        BinaryPrimitives.WriteInt32LittleEndian(span[28..], NvmeHealthLog.Length);

        var answer = new byte[buffer.Length];
        var read = Query(handle, IoctlStorageQueryProperty, buffer, answer);
        if (read < QueryHeader + ProtocolData)
        {
            return null;
        }

        var offset = BinaryPrimitives.ReadInt32LittleEndian(answer.AsSpan(24));
        var length = BinaryPrimitives.ReadInt32LittleEndian(answer.AsSpan(28));
        return offset >= ProtocolData && length >= NvmeHealthLog.Length && offset <= read - QueryHeader - NvmeHealthLog.Length
            ? NvmeHealthLog.Parse(answer.AsSpan(QueryHeader + offset, NvmeHealthLog.Length))
            : null;
    }

    private static Dictionary<uint, (WindowsDriveVerdict Verdict, bool? IsSsd)> ReadVerdicts()
    {
        var verdicts = new Dictionary<uint, (WindowsDriveVerdict, bool?)>();
        try
        {
            using var searcher = new ManagementObjectSearcher(
                new ManagementScope(@"\\.\root\Microsoft\Windows\Storage"),
                new ObjectQuery("SELECT DeviceId, HealthStatus, MediaType FROM MSFT_PhysicalDisk"),
                new System.Management.EnumerationOptions { Timeout = TimeSpan.FromSeconds(10), ReturnImmediately = true, Rewindable = false });
            using var drives = searcher.Get();
            foreach (var item in drives)
            {
                using (item)
                {
                    if (uint.TryParse(item["DeviceId"] as string, out var number))
                    {
                        verdicts[number] = (
                            item["HealthStatus"] is ushort h && Enum.IsDefined((WindowsDriveVerdict)h) ? (WindowsDriveVerdict)h : WindowsDriveVerdict.Unknown,
                            item["MediaType"] switch { (ushort)3 => false, (ushort)4 => true, _ => null });
                    }
                }
            }
        }
        catch (Exception e) when (e is ManagementException or COMException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            AppLog.Current.Error("disk", "Windows did not give its drive verdicts", e);
        }

        return verdicts;
    }

    private static SafeFileHandle Open(string path) => CreateFile(path, 0, ShareReadWrite, 0, OpenExisting, 0, 0);

    /// <summary>Bytes returned, or 0 when the drive refuses the question.</summary>
    private static int Query(SafeFileHandle handle, uint code, byte[] input, byte[] output) =>
        DeviceIoControl(handle, code, input, input.Length, output, output.Length, out var read, 0) ? read : 0;

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeviceIoControl(
        SafeFileHandle device, uint code, byte[] input, int inputLength, [Out] byte[] output, int outputLength, out int returned, nint overlapped);
}

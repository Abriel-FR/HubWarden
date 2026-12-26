using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Modules.Drivers;

/// <summary>
/// Lists the devices present on this PC with their driver, through SetupAPI.
/// Read-only and works without administrator rights. Nothing leaves the PC.
/// </summary>
[SupportedOSPlatform("windows")]
internal static unsafe partial class DeviceInventory
{
    private const uint DigcfPresent = 0x2;
    private const uint DigcfAllClasses = 0x4;
    private const uint DevpropTypeString = 0x12;
    private const uint DevpropTypeStringList = 0x2012;
    private const uint DevpropTypeFileTime = 0x10;
    private const uint DevpropTypeUInt32 = 0x7;

    private static readonly Guid DeviceKeys = new("a45c254e-df1c-4efd-8020-67d146a850e0");
    private static readonly Guid DriverKeys = new("a8b865dd-2e3d-4094-ad97-e593a70c75d6");
    private static readonly Guid StatusKeys = new("4340a6c5-93fa-4706-972c-7b648008a5a7");
    private static readonly Guid InstanceKeys = new("78c34fc8-104a-4aca-9ea4-524d52996e57");

    private static readonly DevPropKey DeviceDesc = new(DeviceKeys, 2);
    private static readonly DevPropKey HardwareIds = new(DeviceKeys, 3);
    private static readonly DevPropKey CompatibleIds = new(DeviceKeys, 4);
    private static readonly DevPropKey Manufacturer = new(DeviceKeys, 13);
    private static readonly DevPropKey FriendlyName = new(DeviceKeys, 14);
    private static readonly DevPropKey DriverDate = new(DriverKeys, 2);
    private static readonly DevPropKey DriverVersion = new(DriverKeys, 3);
    private static readonly DevPropKey DriverDesc = new(DriverKeys, 4);
    private static readonly DevPropKey DriverInfPath = new(DriverKeys, 5);
    private static readonly DevPropKey DriverProvider = new(DriverKeys, 9);
    private static readonly DevPropKey ProblemCode = new(StatusKeys, 3);
    private static readonly DevPropKey InstanceId = new(InstanceKeys, 256);

    public static IReadOnlyList<InstalledDriver> ReadAll(CancellationToken cancellationToken)
    {
        var set = SetupDiGetClassDevsW(null, null, 0, DigcfPresent | DigcfAllClasses);
        if (set == -1)
        {
            throw new InvalidOperationException(T("Windows could not list the devices (error {0}).", Marshal.GetLastPInvokeError()));
        }

        try
        {
            var classNames = new Dictionary<Guid, string>();
            var drivers = new List<InstalledDriver>();
            var data = new SpDevInfoData { CbSize = (uint)sizeof(SpDevInfoData) };
            for (uint i = 0; SetupDiEnumDeviceInfo(set, i, &data); i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (Read(set, &data) is { } driver)
                {
                    drivers.Add(driver with { Category = ClassName(classNames, data.ClassGuid) });
                }
            }

            return drivers;
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
    }

    private static InstalledDriver? Read(nint set, SpDevInfoData* data)
    {
        var version = String(set, data, DriverVersion);
        var problem = Property(set, data, ProblemCode, DevpropTypeUInt32) is { } p ? DevicePropertyParser.ReadUInt32(p) : 0;

        // Devices without a driver only matter when Windows flags them (e.g. "no driver installed").
        if (version.Length == 0 && (problem == 0 || problem == InstalledDriver.DisabledProblemCode))
        {
            return null;
        }

        var name = FirstNonEmpty(String(set, data, FriendlyName), String(set, data, DeviceDesc), String(set, data, DriverDesc));
        var inf = Path.GetFileName(String(set, data, DriverInfPath));
        var date = Property(set, data, DriverDate, DevpropTypeFileTime) is { } d ? DevicePropertyParser.ReadFileTimeDate(d) : null;
        var ids = StringList(set, data, HardwareIds).Concat(StringList(set, data, CompatibleIds)).ToArray();

        return new InstalledDriver(
            InstanceId: String(set, data, InstanceId),
            DeviceName: name.Length > 0 ? name : T("Unknown device"),
            Category: string.Empty,
            Provider: String(set, data, DriverProvider),
            Manufacturer: String(set, data, Manufacturer),
            Version: version,
            Date: date,
            InfName: inf,
            HardwareIds: ids,
            ProblemCode: problem);
    }

    private static string FirstNonEmpty(params ReadOnlySpan<string> values)
    {
        foreach (var value in values)
        {
            if (value.Length > 0)
            {
                return value;
            }
        }

        return string.Empty;
    }

    private static IReadOnlyList<string> StringList(nint set, SpDevInfoData* data, DevPropKey key) =>
        Property(set, data, key, DevpropTypeStringList) is { } bytes ? DevicePropertyParser.ReadStringList(bytes) : [];

    private static string String(nint set, SpDevInfoData* data, DevPropKey key) =>
        Property(set, data, key, DevpropTypeString) is { } bytes ? DevicePropertyParser.ReadString(bytes) : string.Empty;

    private static byte[]? Property(nint set, SpDevInfoData* data, DevPropKey key, uint expectedType)
    {
        uint type = 0;
        uint required = 0;
        SetupDiGetDevicePropertyW(set, data, &key, &type, null, 0, &required, 0);
        if (required == 0 || required > 64 * 1024)
        {
            return null;
        }

        var buffer = new byte[required];
        fixed (byte* p = buffer)
        {
            if (!SetupDiGetDevicePropertyW(set, data, &key, &type, p, required, &required, 0) || type != expectedType)
            {
                return null;
            }
        }

        return buffer;
    }

    private static string ClassName(Dictionary<Guid, string> cache, Guid classGuid)
    {
        if (cache.TryGetValue(classGuid, out var name))
        {
            return name;
        }

        var buffer = stackalloc char[256];
        uint required = 0;
        name = SetupDiGetClassDescriptionW(&classGuid, buffer, 256, &required)
            ? new string(buffer).Trim()
            : T("Other devices");
        cache[classGuid] = name;
        return name;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDevInfoData
    {
        public uint CbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public nint Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct DevPropKey(Guid fmtId, uint pid)
    {
        public readonly Guid FmtId = fmtId;
        public readonly uint Pid = pid;
    }

    [LibraryImport("setupapi.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint SetupDiGetClassDevsW(Guid* classGuid, string? enumerator, nint hwndParent, uint flags);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiDestroyDeviceInfoList(nint set);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiEnumDeviceInfo(nint set, uint index, SpDevInfoData* data);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiGetDevicePropertyW(nint set, SpDevInfoData* data, DevPropKey* key, uint* type, byte* buffer, uint size, uint* required, uint flags);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiGetClassDescriptionW(Guid* classGuid, char* buffer, uint size, uint* required);
}

using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Modules.Drivers;

public enum DriverStatus
{
    UpToDate,
    UpdateAvailable,
    Old,
    Problem,
}

/// <summary>Plain-English text for device problems and statuses (English UI; localised later).</summary>
public static class DriverText
{
    public static string Status(DriverStatus status) => status switch
    {
        DriverStatus.UpdateAvailable => T("Update available"),
        DriverStatus.Old => T("Old"),
        DriverStatus.Problem => T("Problem"),
        _ => T("Up to date"),
    };

    /// <summary>Device Manager problem codes (CM_PROB_*) most users meet, in plain words.</summary>
    public static string Problem(int code) => code switch
    {
        0 => T("Working properly."),
        1 or 18 => T("The driver is not set up correctly. Reinstalling it usually fixes this."),
        3 => T("The driver may be damaged, or Windows is low on memory."),
        10 => T("The device cannot start."),
        12 => T("The device cannot find enough free resources."),
        14 => T("The device needs a restart of the PC to work."),
        19 => T("Windows cannot start the device: its settings in the registry are damaged."),
        21 => T("Windows is removing the device."),
        InstalledDriver.DisabledProblemCode => T("The device is turned off (disabled in Device Manager)."),
        24 => T("The device is not present or not working properly."),
        28 => T("No driver is installed for this device."),
        31 => T("Windows cannot load the driver for this device."),
        39 => T("Windows cannot load the driver: it may be damaged or missing."),
        43 => T("Windows stopped the device because it reported problems."),
        45 => T("The device is not connected right now."),
        48 => T("Windows blocked the driver because it is known to cause problems."),
        52 => T("Windows cannot check the driver's digital signature."),
        _ => T("Windows reports a problem with this device (code {0}).", code),
    };
}

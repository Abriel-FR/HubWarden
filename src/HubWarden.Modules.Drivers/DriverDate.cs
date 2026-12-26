using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Modules.Drivers;

public static class DriverDate
{
    public static string Format(DateOnly? date) =>
        date is { } d ? T("{0:yyyy-MM-dd}", d) : T("unknown date");
}

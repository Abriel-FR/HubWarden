using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Core.Health;

/// <summary>Antivirus state from Windows Security Center's product list (WMI root\\SecurityCenter2, AntiVirusProduct).</summary>
public static class AntivirusProducts
{
    /// <summary>
    /// Reads productState as Security Center documents it in practice: bits 12-15 = real-time state
    /// (1 on, 2 snoozed, 3 expired, 0 off), bits 4-7 = definitions (0 up to date).
    /// </summary>
    public static SecurityCheck? Read(IReadOnlyList<(string Name, int State)> products)
    {
        if (products.Count == 0)
        {
            return null;
        }

        static bool Outdated(int state) => ((state >> 4) & 0xF) != 0;

        var on = products.Where(p => RealTime(p.State) == 1).ToList();
        if (on.Count > 0)
        {
            var current = on.FirstOrDefault(p => !Outdated(p.State));
            return current.Name is not null
                ? new SecurityCheck("antivirus", T("Antivirus"), SecurityState.Good, current.Name)
                : new SecurityCheck("antivirus", T("Antivirus"), SecurityState.Warning, T("{0}: definitions out of date", on[0].Name));
        }

        var snoozed = products.FirstOrDefault(p => RealTime(p.State) == 2);
        if (snoozed.Name is not null)
        {
            return new SecurityCheck("antivirus", T("Antivirus"), SecurityState.Warning, T("{0}: paused", snoozed.Name));
        }

        var name = products[0].Name;
        return RealTime(products[0].State) == 3
            ? new SecurityCheck("antivirus", T("Antivirus"), SecurityState.Off, T("{0}: subscription expired", name))
            : new SecurityCheck("antivirus", T("Antivirus"), SecurityState.Off, T("{0}: real-time protection is off", name));
    }

    /// <summary>True when the real-time protection of a product is on or only paused.</summary>
    public static bool AnyActive(IReadOnlyList<(string Name, int State)> products) =>
        products.Any(p => RealTime(p.State) is 1 or 2);

    private static int RealTime(int state) => (state >> 12) & 0xF;
}

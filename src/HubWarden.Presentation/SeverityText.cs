using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Presentation;

/// <summary>NVD severity ("CRITICAL", "HIGH"...) as shown to the user.</summary>
public static class SeverityText
{
    public static string Of(string severity) => severity?.ToUpperInvariant() switch
    {
        "CRITICAL" => T("Critical"),
        "HIGH" => T("High"),
        "MEDIUM" => T("Medium"),
        "LOW" => T("Low"),
        "NONE" => T("None"),
        _ => T("Unknown"),
    };
}

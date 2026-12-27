using HubWarden.Core.Health;
using HubWarden.Core.Modules;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Modules.Security;

/// <summary>Windows protections, explained. Read-only: the user changes the settings in Windows.</summary>
public sealed class SecurityModule(ISystemInfo system, TimeProvider clock) : IFeatureModule
{
    public string Id => "security";

    public string Title => T("Security");

    public string Description => T("HubWarden reads and explains, you change the settings in Windows.");

    public string IconGlyph => "\uE72E";

    public int Order => 60;

    /// <summary>Every value is readable by a standard user.</summary>
    public bool RequiresElevation => false;

    public async Task<ScanResult> ScanAsync(IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        var checks = await Task.Run(system.ReadSecurity, cancellationToken).ConfigureAwait(false);
        return new ScanResult(Id, clock.GetUtcNow(), checks
            .Where(c => c.State is SecurityState.Off or SecurityState.Warning)
            .Select(c => new ScanFinding(c.Name, c.Detail, c.State == SecurityState.Off ? Severity.High : Severity.Medium))
            .ToList());
    }
}

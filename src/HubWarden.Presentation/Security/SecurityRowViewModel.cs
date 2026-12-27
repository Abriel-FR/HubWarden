using HubWarden.Core.Health;
using HubWarden.Modules.Security;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Presentation.Security;

/// <summary>One line of the Security tab and its details.</summary>
public sealed class SecurityRowViewModel(SecurityCheck check)
{
    public SecurityCheck Check { get; } = check;

    public SecurityAdvice Advice { get; } = SecurityAdvice.For(check);

    public string Name => Check.Name;

    public string Detail => Check.Detail;

    public string Kind => KindOf(Check.State);

    public string StateText => TextOf(Check.State);

    /// <summary>Read as one sentence by screen readers.</summary>
    public string Spoken => $"{Name}, {Detail}, {StateText}";

    public bool IsTodo => Check.State is SecurityState.Off or SecurityState.Warning;

    public bool IsOptional => Check.State == SecurityState.Optional;

    public bool HasNote => Advice.Note.Length > 0;

    public bool HasAction => Advice.OpensGuide || Advice.Screen != WindowsScreen.None;

    public string ActionText => Advice.OpensGuide ? T("Open the guide") : (IsTodo || IsOptional) && Check.Hint != SecurityHint.OtherAntivirus ? T("Open this setting") : T("See in Windows");

    /// <summary>Pill colour: a choice or an unknown value is grey, never alarming.</summary>
    public static string KindOf(SecurityState state) => state switch
    {
        SecurityState.Good => "Good",
        SecurityState.Warning => "Warning",
        SecurityState.Off => "Critical",
        _ => "Neutral",
    };

    public static string TextOf(SecurityState state) => state switch
    {
        SecurityState.Good => T("In place"),
        SecurityState.Warning => T("To improve"),
        SecurityState.Off => T("To fix"),
        SecurityState.Optional => T("Optional"),
        _ => T("Unknown"),
    };
}

/// <summary>Rows of one group, in the shape a grouped list needs.</summary>
public sealed class SecurityRowGroup(string name, IEnumerable<SecurityRowViewModel> rows) : List<SecurityRowViewModel>(rows)
{
    public string Name { get; } = name;
}

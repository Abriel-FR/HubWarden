using CommunityToolkit.Mvvm.ComponentModel;
using HubWarden.Core.Health;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Presentation.Security;

/// <summary>One numbered step of the guide.</summary>
public sealed record GuideStep(string Number, string Title, string Text);

/// <summary>
/// "Turn on Secure Boot": what must be true first, then the steps. The way to the BIOS opens only when the PC starts
/// in UEFI mode and the user has confirmed what HubWarden cannot know.
/// </summary>
public sealed class SecureBootGuideViewModel(SecureBootSetup setup) : ObservableObject
{
    private bool _keyConfirmed;
    private bool _onlyWindowsConfirmed;

    /// <summary>Only a PC known to start in UEFI mode is ready: in the old mode, Windows would no longer start.</summary>
    public bool IsReady => setup.Firmware == FirmwareMode.Uefi;

    public bool IsBlocked => !IsReady;

    public bool HasTpm => setup.TpmVersion > 0;

    /// <summary>False only when Windows says the drive is not encrypted.</summary>
    public bool NeedsKey => IsReady && setup.Encryption != DriveEncryption.Off;

    public bool NeedsNoKey => IsReady && !NeedsKey;

    public string Subtitle => IsReady
        ? T("The BIOS opens outside Windows: print the guide or take a photo of it before you start.")
        : T("This PC is not ready: HubWarden advises you not to turn it on now.");

    public string BlockedTitle => setup.Firmware == FirmwareMode.Bios ? T("The PC starts in the old BIOS mode") : T("Windows does not say how the PC starts");

    public string BlockedText => setup.Firmware == FirmwareMode.Bios
        ? T("Windows was installed in this mode. Turning Secure Boot on would stop it from starting.")
        : T("Without this answer, HubWarden cannot tell whether Windows would still start.");

    public string TpmText => T("Version {0}. Nothing to change here.", setup.TpmVersion == 1 ? "1.2" : "2.0");

    public string KeyText => setup.Encryption == DriveEncryption.Unknown
        ? T("Windows does not say whether its drive is encrypted. If it is, it may ask for this 48-digit key at the next start.")
        : T("The Windows drive is encrypted. Windows may ask for this 48-digit key at the next start.");

    public string BoardText => setup.Board.Length > 0 ? T("Motherboard found: {0}", setup.Board) : T("Names change from one PC to another: the website of its maker has the exact ones.");

    public bool KeyConfirmed
    {
        get => _keyConfirmed;
        set => Set(ref _keyConfirmed, value);
    }

    public bool OnlyWindowsConfirmed
    {
        get => _onlyWindowsConfirmed;
        set => Set(ref _onlyWindowsConfirmed, value);
    }

    public bool CanOpen => IsReady && OnlyWindowsConfirmed && (KeyConfirmed || !NeedsKey);

    public bool MustConfirm => IsReady && !CanOpen;

    public IReadOnlyList<GuideStep> Steps { get; } =
    [
        new("1", T("Open the BIOS from Windows"), T("Next to Advanced startup, choose Restart now, then Troubleshoot, Advanced options, UEFI Firmware Settings.")),
        new("2", T("Find \"Secure Boot\""), T("It is usually in the Security or Boot menu. Choose Enabled, in Standard mode.")),
        new("3", T("Save and exit"), T("Often the F10 key. Change nothing else.")),
        new("4", T("Come back here"), T("HubWarden reads the state again and tells you whether Secure Boot is on.")),
    ];

    public GuideStep FirstStep => Steps[0];

    public IReadOnlyList<GuideStep> NextSteps => [.. Steps.Skip(1)];

    private void Set(ref bool field, bool value)
    {
        if (SetProperty(ref field, value))
        {
            OnPropertyChanged(string.Empty);
        }
    }
}

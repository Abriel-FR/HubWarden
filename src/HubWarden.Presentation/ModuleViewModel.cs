using System.Windows.Input;
using System.Collections.ObjectModel;
using HubWarden.Core.Logging;
using HubWarden.Core.Modules;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.Presentation;

/// <summary>Generic tab: scan button, progress, findings. Module-specific tabs can derive or replace it.</summary>
public sealed class ModuleViewModel : ObservableObject
{
    private readonly IFeatureModule _module;
    private double _progress;
    private string _status = T("Ready.");
    private bool _hasError;
    private bool _isScanning;

    public ModuleViewModel(IFeatureModule module)
    {
        ArgumentNullException.ThrowIfNull(module);
        _module = module;
        ScanCommand = new AsyncRelayCommand(ScanAsync);
        CancelCommand = ScanCommand.CreateCancelCommand();
    }

    public string Id => _module.Id;

    public string Title => _module.Title;

    public string Description => _module.Description;

    public string IconGlyph => _module.IconGlyph;

    public bool RequiresElevation => _module.RequiresElevation;

    public ObservableCollection<ScanFinding> Findings { get; } = [];

    public IAsyncRelayCommand ScanCommand { get; }

    public ICommand CancelCommand { get; }

    public double Progress
    {
        get => _progress;
        private set => SetProperty(ref _progress, value);
    }

    public string Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    public bool HasError
    {
        get => _hasError;
        private set => SetProperty(ref _hasError, value);
    }

    public bool IsScanning
    {
        get => _isScanning;
        private set => SetProperty(ref _isScanning, value);
    }

    private async Task ScanAsync(CancellationToken cancellationToken)
    {
        IsScanning = true;
        HasError = false;
        Findings.Clear();
        Progress = 0;
        Status = T("Scanning...");

        // Created here, on the UI thread, so reports come back on it.
        var progress = new Progress<ScanProgress>(p =>
        {
            Progress = Math.Clamp(p.Percent, 0, 100);
            Status = p.Status;
        });

        try
        {
            var result = await _module.ScanAsync(progress, cancellationToken);
            foreach (var finding in result.Findings)
            {
                Findings.Add(finding);
            }

            Status = result.Findings.Count == 0
                ? T("Scan completed at {0:t}. Nothing found.", result.CompletedAt.ToLocalTime())
                : T("Scan completed at {0:t}. {1} item(s) found.", result.CompletedAt.ToLocalTime(), result.Findings.Count);
        }
        catch (OperationCanceledException)
        {
            Status = T("Scan cancelled.");
        }
#pragma warning disable CA1031 // A failing module must not crash the app; the message is shown to the user.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            HasError = true;
            Status = T("Scan failed: {0}", ex.Message);
            AppLog.Current.Error(_module.Id, "scan failed", ex);
        }
        finally
        {
            IsScanning = false;
        }
    }
}

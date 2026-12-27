using HubWarden.Core.Logging;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using static HubWarden.Core.Localization.L10n;

namespace HubWarden.App.Views;

/// <summary>
/// Opens a page of the Windows Settings app. HyperlinkButton.NavigateUri does nothing, silently, with an
/// "ms-settings:" address in this app, so buttons call this from their Click event instead.
/// </summary>
internal static class WindowsSettings
{
    /// <summary>Opens the page, or tells the user that Windows could not.</summary>
    /// <param name="page">Fixed address written in the code, never a value read on the PC.</param>
    /// <param name="owner">Where to say so when Windows refuses.</param>
    public static async Task OpenAsync(string page, XamlRoot owner)
    {
        var opened = false;
        try
        {
            opened = await Windows.System.Launcher.LaunchUriAsync(new Uri(page));
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            AppLog.Current.Error("app", $"{page} not opened", e);
        }

        AppLog.Current.Info("app", $"open {page}: {(opened ? "done" : "refused")}");
        if (!opened)
        {
            await new ContentDialog
            {
                XamlRoot = owner,
                Content = T("Windows could not open this page."),
                CloseButtonText = T("Close"),
            }.ShowAsync();
        }
    }
}

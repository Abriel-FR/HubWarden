using HubWarden.Core.Localization;
using Microsoft.UI.Xaml.Markup;

namespace HubWarden.App;

/// <summary>
/// Translated text in XAML: <c>{app:T Text='Scan'}</c>. Write apostrophes as ’ (a straight one would end the text).
/// </summary>
[MarkupExtensionReturnType(ReturnType = typeof(string))]
public sealed partial class TExtension : MarkupExtension
{
    public string Text { get; set; } = string.Empty;

    protected override object ProvideValue() => L10n.T(Text);
}

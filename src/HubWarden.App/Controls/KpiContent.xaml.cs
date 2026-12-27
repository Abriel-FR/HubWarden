using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace HubWarden.App.Controls;

/// <summary>Figure and label of a filter card (Drivers, Vulnerabilities, Registry).</summary>
public sealed partial class KpiContent : UserControl
{
    public static readonly DependencyProperty ValueProperty =
        DependencyProperty.Register(nameof(Value), typeof(int), typeof(KpiContent), new PropertyMetadata(0));

    public static readonly DependencyProperty LabelProperty =
        DependencyProperty.Register(nameof(Label), typeof(string), typeof(KpiContent), new PropertyMetadata(string.Empty));

    public KpiContent() => InitializeComponent();

    public int Value
    {
        get => (int)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    /// <summary>Neutral, Good, Warning or Critical.</summary>
    public string Kind { get; set; } = "Neutral";

    // Zero never takes a colour: amber or red means there is something to look at.
    public static Visibility ShowIf(string kind, int value, string expected) =>
        StatusPill.Show(value == 0 ? "None" : kind, expected);
}

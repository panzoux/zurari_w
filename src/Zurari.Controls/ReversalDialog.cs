using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Zurari.Controls;

/// <summary>
/// The question before an undo or a redo that cannot put everything back (7e): how many can and
/// cannot, why, and 続行 / 中止. Looks like <see cref="ConflictDialog"/>. Shows what it is told and
/// reports clicks; its keys are the report window's, which keeps the keyboard.
/// </summary>
public sealed class ReversalDialog : Border
{
    private readonly TextBlock heading = new() { FontWeight = FontWeights.SemiBold };
    private readonly TextBlock reasons = new() { Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock help = new() { Foreground = Frozen(0x60), Margin = new Thickness(0, 8, 0, 0) };
    private readonly Button go;

    /// <summary>Builds the dialog.</summary>
    public ReversalDialog()
    {
        Background = Brushes.White;
        BorderBrush = Frozen(0x88);
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(4);
        Padding = new Thickness(14, 12, 14, 12);
        MinWidth = 420;
        MaxWidth = 640;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;

        go = BuildButton("続行", 'Y', go: true);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(go);
        buttons.Children.Add(BuildButton("中止", 'N', go: false));

        var panel = new StackPanel();
        panel.Children.Add(heading);
        panel.Children.Add(reasons);
        panel.Children.Add(buttons);
        panel.Children.Add(help);
        Child = panel;
    }

    /// <summary>続行 was clicked.</summary>
    public event EventHandler? GoClicked;

    /// <summary>中止 was clicked.</summary>
    public event EventHandler? StopClicked;

    /// <summary>All the text shown, top to bottom, for tests.</summary>
    public string ShownText => string.Join("\n", heading.Text, reasons.Text, help.Text);

    /// <summary>Whether 続行 is offered, for tests.</summary>
    public bool CanGo => go.Visibility == Visibility.Visible;

    /// <summary>Shows the question; <paramref name="canGo"/> is whether anything is left to go ahead with.</summary>
    public void Show(string headingText, string reasonLines, bool canGo, string helpText)
    {
        heading.Text = headingText;
        reasons.Text = reasonLines;
        help.Text = helpText;
        go.Visibility = canGo ? Visibility.Visible : Visibility.Collapsed;
    }

    private Button BuildButton(string label, char key, bool go)
    {
        var text = new TextBlock();
        text.Inlines.Add(new Run(label + "("));
        text.Inlines.Add(new Underline(new Run(key.ToString())));
        text.Inlines.Add(new Run(")"));
        var button = new Button
        {
            Content = text,
            Padding = new Thickness(6, 1, 6, 1),
            Margin = new Thickness(0, 0, 6, 0),
            Focusable = false,
        };
        button.Click += (_, _) => (go ? GoClicked : StopClicked)?.Invoke(this, EventArgs.Empty);
        System.Windows.Automation.AutomationProperties.SetName(button, label);
        return button;
    }

    private static SolidColorBrush Frozen(byte grey)
    {
        var brush = new SolidColorBrush(Color.FromRgb(grey, grey, grey));
        brush.Freeze();
        return brush;
    }
}

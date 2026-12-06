using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Zurari.Controls;

/// <summary>A button of the same-name dialog.</summary>
public enum ConflictChoice
{
    /// <summary>上書き (O).</summary>
    Overwrite,

    /// <summary>新しければ上書き (N).</summary>
    OverwriteIfNewer,

    /// <summary>スキップ (S).</summary>
    Skip,

    /// <summary>改名 (R).</summary>
    Rename,

    /// <summary>キャンセル (C).</summary>
    Cancel,
}

/// <summary>Which button of the same-name dialog was clicked.</summary>
/// <param name="choice">The button.</param>
public sealed class ConflictChoiceEventArgs(ConflictChoice choice) : EventArgs
{
    /// <summary>The button.</summary>
    public ConflictChoice Choice { get; } = choice;
}

/// <summary>
/// The same-name dialog (7d): which item, both sides' date, size and folder, and the five answers;
/// or, renaming, the source's name and a box for the new one. Shows what it is told and reports
/// clicks and typing - the keys are the window's (<c>KeyMap.ResolveConflictDialogKey</c>), since
/// nothing behind the dialog may act while it is open.
/// </summary>
public sealed class ConflictDialog : Border
{
    private static readonly Brush Grey = Frozen(Color.FromRgb(0x60, 0x60, 0x60));
    private static readonly Brush Red = Frozen(Color.FromRgb(0xC0, 0x00, 0x00));
    private static readonly FontFamily Mono = new("Consolas, MS Gothic");

    private readonly TextBlock heading = new() { FontFamily = Mono };
    private readonly TextBlock sourceLine = new() { FontFamily = Mono };
    private readonly TextBlock destLine = new() { FontFamily = Mono };
    private readonly StackPanel buttons = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock sourceName = new() { FontFamily = Mono };
    private readonly TextBox nameBox = new() { FontFamily = Mono, MinWidth = 260, Margin = new Thickness(0, 2, 0, 0) };
    private readonly TextBlock error = new() { Foreground = Red, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock help = new() { Foreground = Grey, Margin = new Thickness(0, 8, 0, 0) };
    private readonly StackPanel question = new();
    private readonly StackPanel renaming = new();
    private bool syncing;

    /// <summary>Builds the dialog.</summary>
    public ConflictDialog()
    {
        Background = Brushes.White;
        BorderBrush = Frozen(Color.FromRgb(0x88, 0x88, 0x88));
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(4);
        Padding = new Thickness(14, 12, 14, 12);
        MinWidth = 480;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        Focusable = true;
        FocusVisualStyle = null;

        AddButton("上書き", 'O', ConflictChoice.Overwrite);
        AddButton("新しければ上書き", 'N', ConflictChoice.OverwriteIfNewer);
        AddButton("スキップ", 'S', ConflictChoice.Skip);
        AddButton("改名", 'R', ConflictChoice.Rename);
        AddButton("キャンセル", 'C', ConflictChoice.Cancel);

        question.Children.Add(sourceLine);
        question.Children.Add(destLine);
        question.Children.Add(buttons);

        var newNameRow = new DockPanel();
        var newNameLabel = new TextBlock { Text = "新しい名: ", FontFamily = Mono, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(newNameLabel, Dock.Left);
        newNameRow.Children.Add(newNameLabel);
        newNameRow.Children.Add(nameBox);
        renaming.Children.Add(sourceName);
        renaming.Children.Add(newNameRow);
        renaming.Children.Add(error);

        nameBox.TextChanged += (_, _) =>
        {
            if (!syncing)
            {
                NameTextChanged?.Invoke(this, EventArgs.Empty);
            }
        };

        var panel = new StackPanel();
        panel.Children.Add(heading);
        panel.Children.Add(question);
        panel.Children.Add(renaming);
        panel.Children.Add(help);
        Child = panel;
    }

    /// <summary>A button was clicked.</summary>
    public event EventHandler<ConflictChoiceEventArgs>? ChoiceClicked;

    /// <summary>The user typed in the new-name box; read <see cref="NameText"/>.</summary>
    public event EventHandler? NameTextChanged;

    /// <summary>The new-name box's text.</summary>
    public string NameText => nameBox.Text;

    /// <summary>The new-name box, for the window to focus.</summary>
    public TextBox NameBox => nameBox;

    /// <summary>Whether the dialog shows the new-name box (otherwise the buttons), for tests.</summary>
    public bool IsRenaming => renaming.Visibility == Visibility.Visible;

    /// <summary>All the text shown, top to bottom, for tests.</summary>
    public string ShownText => IsRenaming
        ? string.Join("\n", heading.Text, sourceName.Text, "新しい名: " + nameBox.Text, error.Text, help.Text)
        : string.Join("\n", heading.Text, sourceLine.Text, destLine.Text, help.Text);

    /// <summary>Shows the question: the heading, the src and dest lines, the buttons.</summary>
    public void ShowQuestion(string headingText, string sourceText, string destText, string helpText)
    {
        heading.Text = headingText;
        sourceLine.Text = sourceText;
        destLine.Text = destText;
        help.Text = helpText;
        question.Visibility = Visibility.Visible;
        renaming.Visibility = Visibility.Collapsed;
    }

    /// <summary>
    /// Shows the new-name box under <paramref name="headingText"/>. <paramref name="text"/> is set
    /// only when it differs, so the caret stays where the user is typing.
    /// </summary>
    public void ShowRename(string headingText, string sourceNameText, string text, string? errorText, string helpText)
    {
        ArgumentNullException.ThrowIfNull(text);
        heading.Text = headingText;
        sourceName.Text = sourceNameText;
        help.Text = helpText;
        error.Text = errorText ?? string.Empty;
        error.Visibility = errorText is null ? Visibility.Collapsed : Visibility.Visible;
        if (nameBox.Text != text)
        {
            syncing = true;
            try
            {
                nameBox.Text = text;
                nameBox.CaretIndex = text.Length;
            }
            finally
            {
                syncing = false;
            }
        }

        question.Visibility = Visibility.Collapsed;
        renaming.Visibility = Visibility.Visible;
    }

    private void AddButton(string label, char key, ConflictChoice choice)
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
            ToolTip = $"{key}  (Shift+{key}: 残りすべて)",
        };
        if (choice is ConflictChoice.Rename or ConflictChoice.Cancel)
        {
            button.ToolTip = key.ToString();
        }

        button.Click += (_, _) => ChoiceClicked?.Invoke(this, new ConflictChoiceEventArgs(choice));
        buttons.Children.Add(button);
        AutomationProperties(button, label);
    }

    private static void AutomationProperties(Button button, string label) =>
        System.Windows.Automation.AutomationProperties.SetName(button, label);

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Zurari.Controls;

/// <summary>One row of a <see cref="ListPicker"/>: what it reads as, and a dimmer detail beside it.</summary>
/// <param name="Label">The row's name.</param>
/// <param name="Detail">Shown after it, dimmer - a path. Empty for none.</param>
/// <param name="IsCurrent">Marked grey as the one already in use - the tab on screen; the highlight's blue wins.</param>
public sealed record ListPickerItem(string Label, string Detail, bool IsCurrent = false);

/// <summary>The filter text of a <see cref="ListPicker"/> as the user left it.</summary>
public sealed class ListPickerTextEventArgs(string text) : EventArgs
{
    /// <summary>The new text.</summary>
    public string Text { get; } = text;
}

/// <summary>A row of a <see cref="ListPicker"/> the user pointed at.</summary>
public sealed class ListPickerRowEventArgs(int index) : EventArgs
{
    /// <summary>The row's index among the rows shown.</summary>
    public int Index { get; } = index;
}

/// <summary>
/// A filterable list: a title, a text box to type the filter into, the rows that pass it and a count.
/// Generic (7c): used for the pins, the history and the copy destination, and later the operation log.
/// </summary>
/// <remarks>
/// <para>
/// A dumb view, like the rest of this assembly. It filters nothing and decides nothing: the host draws
/// it with <see cref="Show"/> from its own state and is told what the user did - text typed
/// (<see cref="TextEdited"/>), a row pressed (<see cref="RowClicked"/>), clicked
/// (<see cref="RowChosen"/>) or double-clicked (<see cref="RowActivated"/>). Keys reach the host through the ordinary <c>PreviewKeyDown</c>,
/// which bubbles out of the text box.
/// </para>
/// <para>
/// The list never takes keyboard focus, so typing always goes to the text box - IME included - and
/// clicking a row does not pull focus out of it.
/// </para>
/// </remarks>
public sealed class ListPicker : Border
{
    /// <summary>Frozen: a static brush is shared by every UI thread that builds a picker (tests run several).</summary>
    private static readonly Brush DetailBrush = Frozen(Color.FromRgb(0x80, 0x80, 0x80));

    private static readonly Brush HoverBrush = Frozen(Color.FromRgb(0xF0, 0xF6, 0xFD));

    private static readonly Style RowStyle = BuildRowStyle();

    private readonly TextBlock title = new() { Foreground = DetailBrush, Margin = new Thickness(0, 0, 0, 4) };

    private readonly TextBlock status = new() { Foreground = DetailBrush, Margin = new Thickness(0, 0, 0, 4) };

    private readonly ListBox list = new()
    {
        Focusable = false,
        BorderThickness = new Thickness(0),
        MaxHeight = 360,
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
    };

    private IReadOnlyList<ListPickerItem>? shownRows;

    /// <summary>The row the left button went down on.</summary>
    private ListBoxItem? pressedRow;

    /// <summary>Set while <see cref="Show"/> writes the text box or the selection, so those writes are not reported back.</summary>
    private bool syncing;

    /// <summary>Builds the picker.</summary>
    public ListPicker()
    {
        Background = Brushes.White;
        BorderBrush = new SolidColorBrush(Color.FromRgb(0xB0, 0xB0, 0xB0));
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(4);
        Padding = new Thickness(8);
        Width = 520;

        Input = new TextBox { Margin = new Thickness(0, 0, 0, 4), Padding = new Thickness(2, 1, 2, 1) };
        Input.TextChanged += (_, _) =>
        {
            if (!syncing)
            {
                TextEdited?.Invoke(this, new ListPickerTextEventArgs(Input.Text));
            }
        };

        list.SelectionChanged += (_, _) =>
        {
            if (!syncing && list.SelectedIndex >= 0)
            {
                RowClicked?.Invoke(this, new ListPickerRowEventArgs(list.SelectedIndex));
            }
        };
        list.PreviewMouseLeftButtonDown += (_, e) => pressedRow = RowAt(e);
        list.PreviewMouseLeftButtonUp += (_, e) =>
        {
            var pressed = pressedRow;
            pressedRow = null;
            if (pressed is not null && ReferenceEquals(pressed, RowAt(e)))
            {
                RowChosen?.Invoke(this, new ListPickerRowEventArgs(list.Items.IndexOf(pressed)));
            }
        };
        list.MouseDoubleClick += (_, e) =>
        {
            if (list.SelectedIndex >= 0)
            {
                RowActivated?.Invoke(this, new ListPickerRowEventArgs(list.SelectedIndex));
                e.Handled = true;
            }
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);

        var header = new DockPanel();
        DockPanel.SetDock(status, Dock.Right);
        header.Children.Add(status);
        header.Children.Add(title);

        var panel = new StackPanel();
        panel.Children.Add(header);
        panel.Children.Add(Input);
        panel.Children.Add(list);
        Child = panel;
    }

    /// <summary>The user changed the filter text; carries the new text.</summary>
    public event EventHandler<ListPickerTextEventArgs>? TextEdited;

    /// <summary>The user pressed and released the button on one row; carries its index among the rows shown.</summary>
    public event EventHandler<ListPickerRowEventArgs>? RowChosen;

    /// <summary>The user pressed a row that was not highlighted; carries its index among the rows shown.</summary>
    public event EventHandler<ListPickerRowEventArgs>? RowClicked;

    /// <summary>The user double-clicked a row; carries its index among the rows shown.</summary>
    public event EventHandler<ListPickerRowEventArgs>? RowActivated;

    /// <summary>The filter text box, for the host to give keyboard focus to.</summary>
    public TextBox Input { get; }

    /// <summary>The rows currently shown, for tests.</summary>
    public int RowCount => list.Items.Count;

    /// <summary>The element of the row at <paramref name="index"/>, for tests.</summary>
    public ListBoxItem RowElement(int index) => (ListBoxItem)list.Items[index];

    /// <summary>The highlighted row, for tests.</summary>
    public int SelectedRow => list.SelectedIndex;

    /// <summary>
    /// Draws the picker. <paramref name="rows"/> are rebuilt only when it is a different list than last
    /// time, so moving the highlight costs nothing; the text box is written only when it differs, so the
    /// caret does not jump while typing.
    /// </summary>
    public void Show(string heading, string text, IReadOnlyList<ListPickerItem> rows, int selected, string count)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(rows);
        syncing = true;
        try
        {
            title.Text = heading;
            status.Text = count;
            if (!string.Equals(Input.Text, text, StringComparison.Ordinal))
            {
                Input.Text = text;
                Input.CaretIndex = text.Length;
            }

            if (!ReferenceEquals(rows, shownRows))
            {
                shownRows = rows;
                list.Items.Clear();
                foreach (var row in rows)
                {
                    list.Items.Add(RowFor(row));
                }
            }

            list.SelectedIndex = selected >= 0 && selected < list.Items.Count ? selected : -1;
            if (list.SelectedItem is { } item)
            {
                list.ScrollIntoView(item);
            }
        }
        finally
        {
            syncing = false;
        }
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private ListBoxItem? RowAt(MouseButtonEventArgs e) =>
        e.OriginalSource is DependencyObject source
            ? ItemsControl.ContainerFromElement(list, source) as ListBoxItem
            : null;

    /// <summary>
    /// The row's own colours in place of the system's, which paint the highlight grey because the
    /// list never has the keyboard: hover faint, the current one grey, the highlight the cursor's blue.
    /// </summary>
    private static Style BuildRowStyle()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(PaddingProperty, new Thickness(4, 2, 4, 2));
        border.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));

        var style = new Style(typeof(ListBoxItem));
        style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
        style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(ListBoxItem)) { VisualTree = border }));
        AddRowColour(style, IsMouseOverProperty, true, HoverBrush);
        AddRowColour(style, TagProperty, CurrentTag, CursorBrushes.Weak);
        AddRowColour(style, ListBoxItem.IsSelectedProperty, true, CursorBrushes.Strong);
        style.Seal();
        return style;
    }

    private const string CurrentTag = "current";

    /// <summary>Added in order: a later one wins over an earlier one.</summary>
    private static void AddRowColour(Style style, DependencyProperty property, object value, Brush brush)
    {
        var trigger = new Trigger { Property = property, Value = value };
        trigger.Setters.Add(new Setter(Control.BackgroundProperty, brush));
        style.Triggers.Add(trigger);
    }

    private static ListBoxItem RowFor(ListPickerItem row)
    {
        var line = new DockPanel { LastChildFill = true };
        var label = new TextBlock { Text = row.Label, Margin = new Thickness(0, 0, 12, 0) };
        DockPanel.SetDock(label, Dock.Left);
        line.Children.Add(label);
        line.Children.Add(new TextBlock
        {
            Text = row.Detail,
            Foreground = DetailBrush,
            TextTrimming = TextTrimming.CharacterEllipsis,
            HorizontalAlignment = HorizontalAlignment.Right,
        });
        return new ListBoxItem
        {
            Content = line,
            Focusable = false,
            Style = RowStyle,
            Tag = row.IsCurrent ? CurrentTag : null,
        };
    }
}

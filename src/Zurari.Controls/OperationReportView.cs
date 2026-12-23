using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Zurari.Controls;

/// <summary>How a row of an <see cref="OperationReportView"/> is drawn.</summary>
public enum ReportRowTone
{
    /// <summary>Done.</summary>
    Normal,

    /// <summary>Skipped: grey.</summary>
    Dim,

    /// <summary>Failed: red.</summary>
    Error,
}

/// <summary>Whether a row can be undone, as its last column shows it.</summary>
public enum ReportUndoMark
{
    /// <summary>✓, green.</summary>
    Available,

    /// <summary>×, amber.</summary>
    Unavailable,

    /// <summary>-, grey.</summary>
    NotApplicable,

    /// <summary>済, grey: already undone.</summary>
    Done,
}

/// <summary>One report in the list on the left: <c>14:32 移動 4</c>.</summary>
/// <param name="Label">What it reads as.</param>
public sealed record ReportListItem(string Label);

/// <summary>One row of the shown report.</summary>
/// <param name="Source">元 - usually just the name.</param>
/// <param name="Destination">先 - where it went, or what happened to it (ごみ箱).</param>
/// <param name="Result">結果 - OK / 失敗 / スキップ.</param>
/// <param name="Undo">The last column's mark.</param>
/// <param name="Tone">How the row is coloured.</param>
public sealed record ReportRowItem(string Source, string Destination, string Result, ReportUndoMark Undo, ReportRowTone Tone);

/// <summary>An index the user pointed at in an <see cref="OperationReportView"/>.</summary>
public sealed class ReportIndexEventArgs(int index) : EventArgs
{
    /// <summary>The report's or the row's index.</summary>
    public int Index { get; } = index;
}

/// <summary>
/// The operation report window (7d): recent reports on the left, the shown report's rows on the right
/// (元 / 先 / 結果 / 取消), and a detail line for the highlighted row underneath.
/// </summary>
/// <remarks>
/// A dumb view like <see cref="ListPicker"/>: the host draws it with <see cref="Show"/> and hears about
/// clicks. It takes keyboard focus itself (there is no text box), so the host's <c>PreviewKeyDown</c>
/// on it sees the keys; its lists never take focus.
/// </remarks>
public sealed class OperationReportView : Border
{
    private static readonly Brush Grey = Frozen(Color.FromRgb(0x80, 0x80, 0x80));
    private static readonly Brush Red = Frozen(Color.FromRgb(0xC0, 0x00, 0x00));
    private static readonly Brush Green = Frozen(Color.FromRgb(0x1E, 0x8C, 0x3A));
    private static readonly Brush Amber = Frozen(Color.FromRgb(0xB0, 0x6A, 0x00));

    private static readonly GridLength[] Columns =
        [new(24), new(1, GridUnitType.Star), new(1, GridUnitType.Star), new(56), new(52)];

    private readonly TextBlock title = new() { FontWeight = FontWeights.SemiBold };

    private readonly TextBlock summary = new() { Foreground = Grey };

    private readonly ListBox reportList = new()
    {
        Focusable = false,
        BorderThickness = new Thickness(0),
        Width = 150,
    };

    // A row looks like a column row: no system selection colours, only the cursor brush painted by
    // PaintCursor - strong where the keys are, weak in the other list, as in the main window.
    private static readonly Style PlainItem = BuildPlainItem();

    /// <summary>A ticked row: the main window's marked colour.</summary>
    private static readonly Brush Marked = Frozen(Color.FromRgb(0xCC, 0xE8, 0xFF));

    private readonly TextBlock undoHeading = new() { Text = "取消", HorizontalAlignment = HorizontalAlignment.Center };

    private bool rowsFocused = true;

    private readonly TextBlock help = new()
    {
        Foreground = Grey,
        Margin = new Thickness(0, 6, 0, 0),

    };

    private readonly ListBox rowList = new()
    {
        Focusable = false,
        BorderThickness = new Thickness(0),
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
    };

    private readonly TextBlock detail = new()
    {
        Foreground = Grey,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 6, 0, 0),
        MinHeight = 32,
    };

    private IReadOnlyList<ReportListItem>? shownReports;

    private IReadOnlyList<ReportRowItem>? shownRows;

    private bool syncing;

    /// <summary>Builds the window.</summary>
    public OperationReportView()
    {
        Background = Brushes.White;
        BorderBrush = Frozen(Color.FromRgb(0xB0, 0xB0, 0xB0));
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(4);
        Padding = new Thickness(8);
        Width = 760;
        Focusable = true;
        FocusVisualStyle = null;

        reportList.SelectionChanged += (_, _) =>
        {
            if (!syncing && reportList.SelectedIndex >= 0)
            {
                ReportClicked?.Invoke(this, new ReportIndexEventArgs(reportList.SelectedIndex));
            }
        };
        rowList.SelectionChanged += (_, _) =>
        {
            if (!syncing && rowList.SelectedIndex >= 0)
            {
                RowClicked?.Invoke(this, new ReportIndexEventArgs(rowList.SelectedIndex));
            }
        };
        rowList.MouseDoubleClick += (_, e) =>
        {
            if (rowList.SelectedIndex >= 0)
            {
                RowActivated?.Invoke(this, new ReportIndexEventArgs(rowList.SelectedIndex));
                e.Handled = true;
            }
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(rowList, ScrollBarVisibility.Disabled);

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(summary, Dock.Right);
        header.Children.Add(summary);
        header.Children.Add(title);

        var heading = Line(
            new TextBlock(), new TextBlock { Text = "元" }, new TextBlock { Text = "先" }, new TextBlock { Text = "結果" }, undoHeading);
        foreach (UIElement cell in heading.Children)
        {
            ((TextBlock)cell).Foreground = Grey;
        }

        heading.Margin = new Thickness(6, 0, 6, 2);

        var right = new DockPanel { Margin = new Thickness(8, 0, 0, 0) };
        DockPanel.SetDock(heading, Dock.Top);
        DockPanel.SetDock(detail, Dock.Bottom);
        right.Children.Add(heading);
        right.Children.Add(detail);
        right.Children.Add(rowList);

        var body = new DockPanel { Height = 320 };
        DockPanel.SetDock(reportList, Dock.Left);
        body.Children.Add(reportList);
        body.Children.Add(right);

        var panel = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(help, Dock.Bottom);
        panel.Children.Add(header);
        panel.Children.Add(help);
        panel.Children.Add(body);
        reportList.ItemContainerStyle = PlainItem;
        rowList.ItemContainerStyle = PlainItem;
        Child = panel;
    }

    /// <summary>The user clicked a report in the list on the left.</summary>
    public event EventHandler<ReportIndexEventArgs>? ReportClicked;

    /// <summary>The user clicked a row.</summary>
    public event EventHandler<ReportIndexEventArgs>? RowClicked;

    /// <summary>The user double-clicked a row.</summary>
    public event EventHandler<ReportIndexEventArgs>? RowActivated;

    /// <summary>The user clicked a row's check box.</summary>
    public event EventHandler<ReportIndexEventArgs>? TickClicked;

    /// <summary>A row's cells as drawn, for tests: check box, 元, 先, 結果, 取消.</summary>
    public string RowText(int index) =>
        string.Join("|", Array.ConvertAll(CellsOf((ListBoxItem)rowList.Items[index]), cell => cell.Text));

    /// <summary>The last column's heading, for tests.</summary>
    public string UndoHeading => undoHeading.Text;

    /// <summary>Rows shown, for tests.</summary>
    public int RowCount => rowList.Items.Count;

    /// <summary>The highlighted row, for tests.</summary>
    public int SelectedRow => rowList.SelectedIndex;

    /// <summary>The highlighted report, for tests.</summary>
    public int SelectedReport => reportList.SelectedIndex;

    /// <summary>The detail line, for tests.</summary>
    public string DetailText => detail.Text;

    /// <summary>The key line at the bottom, for tests.</summary>
    public string HelpText => help.Text;

    /// <summary>Whether the rows (not the list of reports) are framed as having the keys, for tests.</summary>
    public bool RowsFocused => rowsFocused;

    /// <summary>The background of a row as drawn, for tests: <c>reports</c> picks the list.</summary>
    public Brush? RowBackground(bool reports, int index)
    {
        var list = reports ? reportList : rowList;
        return index >= 0 && index < list.Items.Count && list.Items[index] is ListBoxItem item ? item.Background : null;
    }

    /// <summary>
    /// Draws the window. Lists are rebuilt only when they are a different list than last time, so
    /// moving the highlight is cheap.
    /// </summary>
    public void Show(
        string heading,
        string counts,
        IReadOnlyList<ReportListItem> reports,
        int selectedReport,
        IReadOnlyList<ReportRowItem> rows,
        int selectedRow,
        string detailText,
        bool rowsFocused,
        string helpText,
        IReadOnlySet<int>? ticked = null,
        string undoColumn = "取消")
    {
        ArgumentNullException.ThrowIfNull(reports);
        ArgumentNullException.ThrowIfNull(rows);
        syncing = true;
        try
        {
            title.Text = heading;
            summary.Text = counts;
            detail.Text = detailText;
            help.Text = helpText;
            undoHeading.Text = undoColumn;
            this.rowsFocused = rowsFocused;

            if (!ReferenceEquals(reports, shownReports))
            {
                shownReports = reports;
                reportList.Items.Clear();
                foreach (var report in reports)
                {
                    reportList.Items.Add(new ListBoxItem { Content = report.Label, Focusable = false });
                }
            }

            if (!ReferenceEquals(rows, shownRows))
            {
                shownRows = rows;
                rowList.Items.Clear();
                foreach (var row in rows)
                {
                    rowList.Items.Add(RowFor(row, rowList.Items.Count));
                }
            }

            reportList.SelectedIndex = selectedReport >= 0 && selectedReport < reportList.Items.Count ? selectedReport : -1;
            rowList.SelectedIndex = selectedRow >= 0 && selectedRow < rowList.Items.Count ? selectedRow : -1;
            if (rowList.SelectedItem is { } item)
            {
                rowList.ScrollIntoView(item);
            }

            PaintCursor(reportList, strong: !rowsFocused);
            PaintCursor(rowList, strong: rowsFocused, ticked);
            for (var i = 0; i < rows.Count; i++)
            {
                if (rows[i].Undo == ReportUndoMark.Available)
                {
                    CellsOf((ListBoxItem)rowList.Items[i])[0].Text = ticked?.Contains(i) == true ? "☑" : "☐";
                }
            }
        }
        finally
        {
            syncing = false;
        }
    }

    private static void PaintCursor(ListBox list, bool strong, IReadOnlySet<int>? ticked = null)
    {
        for (var i = 0; i < list.Items.Count; i++)
        {
            if (list.Items[i] is ListBoxItem item)
            {
                item.Background = i != list.SelectedIndex
                    ? ticked?.Contains(i) == true ? Marked : Brushes.Transparent
                    : strong ? CursorBrushes.Strong : CursorBrushes.Weak;
            }
        }
    }

    private static Style BuildPlainItem()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(
            FrameworkElement.HorizontalAlignmentProperty, new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
        border.AppendChild(content);

        var style = new Style(typeof(ListBoxItem));
        style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(ListBoxItem)) { VisualTree = border }));
        style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(6, 2, 6, 2)));
        style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
        style.Setters.Add(new Setter(UIElement.FocusableProperty, false));
        style.Seal();
        return style;
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Grid Line(params TextBlock[] cells)
    {
        var grid = new Grid();
        for (var i = 0; i < cells.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = Columns[i] });
            cells[i].TextTrimming = TextTrimming.CharacterEllipsis;
            cells[i].Margin = new Thickness(0, 0, 8, 0);
            Grid.SetColumn(cells[i], i);
            grid.Children.Add(cells[i]);
        }

        return grid;
    }

    private static TextBlock[] CellsOf(ListBoxItem item)
    {
        var children = ((Grid)item.Content).Children;
        var cells = new TextBlock[children.Count];
        children.CopyTo(cells, 0);
        return cells;
    }

    private ListBoxItem RowFor(ReportRowItem row, int index)
    {
        var tone = row.Tone switch
        {
            ReportRowTone.Error => Red,
            ReportRowTone.Dim => Grey,
            _ => null,
        };
        var (mark, markBrush) = row.Undo switch
        {
            ReportUndoMark.Available => ("✓", Green),
            ReportUndoMark.Unavailable => ("×", Amber),
            ReportUndoMark.Done => ("済", Grey),
            _ => ("-", Grey),
        };

        // Transparent, so a click between the strokes of the box counts too.
        var tick = new TextBlock { Background = Brushes.Transparent };
        if (row.Undo == ReportUndoMark.Available)
        {
            tick.MouseLeftButtonDown += (_, e) =>
            {
                TickClicked?.Invoke(this, new ReportIndexEventArgs(index));
                e.Handled = true;
            };
        }

        var cells = new[]
        {
            tick,
            new TextBlock { Text = row.Source },
            new TextBlock { Text = row.Destination },
            new TextBlock { Text = row.Result },
            new TextBlock { Text = mark, Foreground = markBrush, HorizontalAlignment = HorizontalAlignment.Center },
        };
        if (tone is not null)
        {
            for (var i = 1; i < 4; i++)
            {
                cells[i].Foreground = tone;
            }
        }

        return new ListBoxItem { Content = Line(cells), Focusable = false };
    }

    /// <inheritdoc/>
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);

        // A click anywhere inside keeps the keyboard here, where the keys are read.
        Focus();
    }
}

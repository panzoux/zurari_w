using System.Collections.Immutable;

namespace Zurari.Controls;

/// <summary>
/// The view-local state of one <see cref="ColumnBrowser"/>: what the host keeps to show a pane again
/// the way it was left (<see cref="ColumnBrowser.CaptureLayout"/> / <see cref="ColumnBrowser.ShowLayout"/>).
/// </summary>
/// <param name="HorizontalOffset">How far the columns are scrolled sideways.</param>
/// <param name="Widths">Column widths by column index; columns past its end have the default width.</param>
public sealed record ColumnBrowserLayout(double HorizontalOffset, ImmutableArray<double> Widths)
{
    /// <summary>
    /// For a pane that has not been shown yet: every column at the default width, scrolled only as far
    /// as its active column needs.
    /// </summary>
    public static ColumnBrowserLayout Default { get; } = new(0, []) { RevealsActiveColumn = true };

    /// <summary>
    /// Whether <see cref="HorizontalOffset"/> gives way to the active column of a pane without the
    /// focus too. Not so for a captured one: it is where the user left that pane.
    /// </summary>
    public bool RevealsActiveColumn { get; init; }
}

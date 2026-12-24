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
    /// <summary>Scrolled fully left, every column at the default width.</summary>
    public static ColumnBrowserLayout Default { get; } = new(0, []);
}

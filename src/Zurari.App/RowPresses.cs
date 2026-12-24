using Zurari.Core;

namespace Zurari.App;

/// <summary>
/// Which pane each row showed when the mouse button last went down in it. A click, drag or rubber
/// band is finished by a later release or move, and Ctrl+Tab (or a swap) in between puts another
/// pane under the pointer, which the gesture was not aimed at.
/// </summary>
internal sealed class RowPresses(int rowCount)
{
    private readonly PaneId?[] pressed = new PaneId?[rowCount];

    /// <summary>The button went down in <paramref name="row"/>, which shows <paramref name="pane"/>.</summary>
    public void Press(int row, PaneId? pane) => pressed[row] = pane;

    /// <summary>
    /// Whether what the pointer raises in <paramref name="row"/> now may act on
    /// <paramref name="pane"/>, the one it shows: the pane the button went down on, or any pane when
    /// no press was seen.
    /// </summary>
    public bool StillApplies(int row, PaneId? pane) =>
        pane is not null && (pressed[row] is null || pressed[row] == pane);
}

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Zurari.Controls;
using Zurari.Core;

namespace Zurari.App;

/// <summary>The preview width a splitter drag has reached, read from the view that was dragged.</summary>
/// <param name="width">The preview column's width in device-independent pixels.</param>
/// <param name="finished">The drag ended here; otherwise it is still going on.</param>
internal sealed class PreviewWidthChangedEventArgs(double width, bool finished) : EventArgs
{
    /// <summary>Whether the drag ended here (the width to store) or is still going on.</summary>
    public bool Finished { get; } = finished;

    /// <summary>The preview column's width in device-independent pixels.</summary>
    public double Width { get; } = width;
}

/// <summary>
/// One pane on screen: its column browser, its preview, and the splitter between them. Holds no
/// state of its own beyond what WPF needs; MainWindow renders into it and listens to it.
/// </summary>
internal partial class PaneView : UserControl
{
    /// <summary>
    /// Caps decode resolution (Phase 5 fix P1) so a huge photo cannot make the UI thread's decode
    /// pass itself sluggish - roughly the preview pane's width; <see cref="BitmapImage.DecodePixelWidth"/>
    /// alone (leaving <see cref="BitmapImage.DecodePixelHeight"/> at its default 0) preserves aspect
    /// ratio automatically.
    /// </summary>
    private const int PreviewDecodePixelWidth = 1024;

    /// <summary>
    /// Which preview the image most recently decoded into <see cref="PreviewImage"/>'s source came
    /// from - lets <see cref="RenderPreview"/> skip re-decoding the same <c>BitmapImage</c> on every
    /// unrelated re-render (e.g. a job progress tick) and only pay the decode cost when the previewed
    /// file actually changed.
    /// </summary>
    /// <remarks>
    /// The generation alone is not enough: it counts per pane, and this view shows a different pane
    /// after a swap (or when the split closes), so two panes' previews can share a generation number.
    /// </remarks>
    private DecodedImage? lastDecodedImage;

    /// <summary>The pane and <see cref="StateProjection.PreviewVm.Generation"/> an image was decoded for.</summary>
    private readonly record struct DecodedImage(PaneId Pane, int Generation);

    /// <summary>The preview header's two lines, kept so a pane resize can re-fit them - see <see cref="FitPreviewHeader"/>.</summary>
    private string? previewFileName;

    private string? previewOriginalDirectory;

    public PaneView()
    {
        InitializeComponent();

        // The header's two lines are shortened to fit, so a resize has to re-shorten them - the
        // splitter drag is the whole reason the preview pane's width is not a constant.
        PreviewPane.SizeChanged += (_, _) => FitPreviewHeader();
    }

    /// <summary>The pane's column browser, for MainWindow to wire events to and focus.</summary>
    public ColumnBrowser ColumnBrowser => Browser;

    /// <summary>
    /// The preview column's width, shared by both panes (MainWindow keeps them equal). Reads
    /// <c>ActualWidth</c>, which is 0 while this row is collapsed or the preview hidden: only ever
    /// read it from the view a drag just happened in (see <see cref="PreviewWidthChanged"/>), never
    /// from "the other" one. Set while the preview is hidden, it applies once it is shown.
    /// </summary>
    public double PreviewWidth
    {
        get => PreviewColumn.ActualWidth;
        set
        {
            if (previewHidden)
            {
                shownPreviewWidth = new GridLength(value);
            }
            else
            {
                PreviewColumn.Width = new GridLength(value);
            }
        }
    }

    private bool previewHidden;

    /// <summary>The preview column's width and minimum from before it was hidden, to put back.</summary>
    private GridLength shownPreviewWidth;

    private double shownPreviewMinWidth;

    /// <summary>Shows or hides the preview and its splitter; hidden, the columns take the whole width.</summary>
    public void ShowPreview(bool show)
    {
        if (show != previewHidden)
        {
            return;
        }

        if (show)
        {
            previewHidden = false;
            PreviewColumn.MinWidth = shownPreviewMinWidth;
            PreviewColumn.Width = shownPreviewWidth;
        }
        else
        {
            // A focused element that collapses leaves the keyboard nowhere.
            if (PreviewPane.IsKeyboardFocusWithin)
            {
                Keyboard.Focus(Browser);
            }

            shownPreviewWidth = PreviewColumn.Width;
            shownPreviewMinWidth = PreviewColumn.MinWidth;
            PreviewColumn.MinWidth = 0;
            PreviewColumn.Width = new GridLength(0);
            previewHidden = true;
        }

        PreviewPane.Visibility = PreviewSplitter.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Raised at every step of a preview splitter drag and when it finishes, carrying the new width,
    /// so MainWindow can mirror it into the other row as it moves and store it at the end.
    /// </summary>
    public event EventHandler<PreviewWidthChangedEventArgs>? PreviewWidthChanged;

    /// <summary>Raised when the timed-out preview's retry link is clicked.</summary>
    public event EventHandler? RetryRequested;

    private void OnPreviewRetryClick(object sender, RoutedEventArgs e) => RetryRequested?.Invoke(this, EventArgs.Empty);

    private void OnPreviewSplitterDragDelta(object sender, DragDeltaEventArgs e)
    {
        // GridSplitter's own (class) handler ran first, so the column already has the new length.
        // Read from there: ActualWidth would need a layout pass at every step.
        if (PreviewColumn.Width is { IsAbsolute: true } width)
        {
            PreviewWidthChanged?.Invoke(this, new PreviewWidthChangedEventArgs(width.Value, finished: false));
        }
    }

    private void OnPreviewSplitterDragCompleted(object sender, DragCompletedEventArgs e)
    {
        // The width is read from ActualWidth, so let the last drag delta's layout pass finish first.
        UpdateLayout();
        PreviewWidthChanged?.Invoke(this, new PreviewWidthChangedEventArgs(PreviewWidth, finished: true));
    }

    /// <summary>
    /// Renders the preview header - the folder a deleted file came from, then its name - shortening
    /// each from the middle to fit the pane's current width.
    /// </summary>
    /// <remarks>
    /// Called both when the preview changes and when the pane is resized, so it reads its text from
    /// <see cref="previewFileName"/>/<see cref="previewOriginalDirectory"/> rather than taking it as
    /// an argument: a resize has no new state to project from.
    /// </remarks>
    private void FitPreviewHeader()
    {
        var width = PreviewPane.ActualWidth;
        TextFitter.Fit(PreviewFileName, previewFileName, width, TextTrim.Middle);
        TextFitter.Fit(PreviewOriginalPath, previewOriginalDirectory, width, TextTrim.Path);
        PreviewOriginalPath.Visibility =
            string.IsNullOrEmpty(previewOriginalDirectory) ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>
    /// Draws how full a volume is: a summary line, a bar, and what is left.
    /// </summary>
    /// <remarks>
    /// The bar is two star-sized grid columns rather than a width computed here, so it follows the
    /// splitter without this method being told about it. The recycle bin has a size but no capacity,
    /// so it gets the figures and no bar - a bar with nothing to be full of would be a lie.
    /// </remarks>
    private void RenderCapacity(StateProjection.CapacityVm capacity)
    {
        PreviewCapacitySummary.Text = capacity.Summary;

        if (capacity.UsedFraction is { } fraction)
        {
            PreviewCapacityUsed.Width = new GridLength(fraction, GridUnitType.Star);
            PreviewCapacityFree.Width = new GridLength(1 - fraction, GridUnitType.Star);
            PreviewCapacityBar.Visibility = Visibility.Visible;
        }
        else
        {
            PreviewCapacityBar.Visibility = Visibility.Collapsed;
        }

        PreviewCapacityFreeText.Text = capacity.Free is { } free ? $"空き {free}" : string.Empty;
        PreviewCapacityFreeText.Visibility =
            capacity.Free is null ? Visibility.Collapsed : Visibility.Visible;
        PreviewCapacityPanel.Visibility = Visibility.Visible;
    }

    /// <summary>
    /// Empties the preview and drops the decoded image, for a row whose pane has gone: a closed
    /// split must not keep the last picture it showed alive until the split reopens.
    /// </summary>
    public void ClearPreview()
    {
        RenderPreview(new PaneId(-1), StateProjection.PreviewVm.Empty);
        PreviewImage.Source = null;
        PreviewTextBox.Text = string.Empty;
        lastDecodedImage = null;
    }

    /// <summary>
    /// Wires a <see cref="StateProjection.PreviewVm"/> onto the preview pane's four
    /// mutually-exclusive content views (image / text-or-hex / capacity bar / status message), toggling
    /// visibility by <see cref="PreviewKind"/>, plus the Finder-style metadata block underneath
    /// (<c>PreviewMetadataBlock</c>, shown whenever <c>vm.MetadataText</c> is non-empty -
    /// independent of <see cref="PreviewKind"/>, since it applies to every kind alike).
    /// <see cref="PreviewKind.Binary"/> shares the same monospace text box as
    /// <see cref="PreviewKind.Text"/> - its <c>vm.Text</c> is already the label header plus hex
    /// dump, composed in the projection. The only decision made here rather than in the projection
    /// is the <c>ImageBytes</c> -&gt; <c>BitmapImage</c> decode, which is wiring (WPF-specific, not
    /// a display-formatting choice) - cached by <see cref="lastDecodedImage"/> so it only
    /// runs once per distinct preview, not on every unrelated re-render.
    /// </summary>
    /// <param name="pane">The pane <paramref name="vm"/> belongs to; part of the decode cache's key.</param>
    /// <param name="vm">What to show.</param>
    public void RenderPreview(PaneId pane, StateProjection.PreviewVm vm)
    {
        ArgumentNullException.ThrowIfNull(vm);

        previewFileName = vm.FileName;
        previewOriginalDirectory = vm.OriginalDirectory;
        FitPreviewHeader();

        PreviewMetadataBlock.Text = vm.MetadataText;
        PreviewMetadataBlock.Visibility =
            string.IsNullOrEmpty(vm.MetadataText) ? Visibility.Collapsed : Visibility.Visible;

        PreviewImage.Visibility = Visibility.Collapsed;
        PreviewTextBox.Visibility = Visibility.Collapsed;
        PreviewMeta.Visibility = Visibility.Collapsed;
        PreviewCapacityPanel.Visibility = Visibility.Collapsed;

        switch (vm.Kind)
        {
            case PreviewKind.Image:
                var key = new DecodedImage(pane, vm.Generation);
                if (lastDecodedImage != key)
                {
                    PreviewImage.Source = DecodeImage(vm.ImageBytes);
                    lastDecodedImage = key;
                }

                PreviewImage.Visibility = Visibility.Visible;
                break;

            case PreviewKind.Text:
            case PreviewKind.Binary:
                // Binary's vm.Text is already the label header + hex dump (see
                // StateProjection.ProjectPreview) - the same monospace box as Text needs no
                // special-casing to show it.
                PreviewTextBox.Text = vm.Text ?? string.Empty;
                PreviewTextBox.Visibility = Visibility.Visible;
                break;

            case PreviewKind.Capacity when vm.Capacity is { } capacity:
                RenderCapacity(capacity);
                break;

            case PreviewKind.Loading:
                PreviewMeta.Text = "読み込み中…";
                PreviewMeta.Visibility = Visibility.Visible;
                break;

            case PreviewKind.None:
            default:
                if (vm.Error is not null)
                {
                    PreviewMeta.Text = vm.Error;
                    PreviewMeta.Visibility = Visibility.Visible;
                }

                break;
        }

        PreviewRetryText.Text = vm.RetryLink ?? string.Empty;
        PreviewRetry.Visibility = vm.RetryLink is null ? Visibility.Collapsed : Visibility.Visible;
        PreviewGaveUp.Text = vm.GaveUp ?? string.Empty;
        PreviewGaveUp.Visibility = vm.GaveUp is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>
    /// Decodes already-loaded image bytes (from <see cref="Msg.PreviewLoaded"/>, via
    /// <see cref="Effect.LoadPreview"/> - Runtime's job, not this method's) into a frozen
    /// <see cref="BitmapImage"/> so it is safe to hand to the UI thread's <see cref="Image"/>
    /// control from here regardless of which thread posted the underlying <see cref="Msg"/>.
    /// </summary>
    private static BitmapImage DecodeImage(System.Collections.Immutable.ImmutableArray<byte> bytes)
    {
        using var stream = new MemoryStream([.. bytes]);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = PreviewDecodePixelWidth;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }
}

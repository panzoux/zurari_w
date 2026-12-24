using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Shapes = System.Windows.Shapes;

namespace Zurari.Controls;

/// <summary>One tab of a <see cref="TabStrip"/>.</summary>
/// <param name="Id">The host's name for it; a tab keeps its header for as long as its id is shown.</param>
/// <param name="Main">What it is called.</param>
/// <param name="Rest">Shown after <c>|</c> when <paramref name="IsSplit"/>.</param>
/// <param name="Tooltip">May be several lines.</param>
/// <param name="IsActive">The one on screen.</param>
/// <param name="IsSplit">Marked with the split icon, and named by both parts.</param>
public sealed record TabStripItem(int Id, string Main, string Rest, string Tooltip, bool IsActive, bool IsSplit);

/// <summary>A tab the user pointed at in a <see cref="TabStrip"/>.</summary>
public sealed class TabStripEventArgs(int id) : EventArgs
{
    /// <summary>The tab's <see cref="TabStripItem.Id"/>.</summary>
    public int Id { get; } = id;
}

/// <summary>
/// A row of tabs with a close button on each, a new-tab button after the last and a tab-list button
/// at the right end.
/// </summary>
/// <remarks>
/// <para>
/// A dumb view like <see cref="ListPicker"/>: the host draws it with <see cref="Show"/> and hears
/// what the mouse asked for: a left press on a tab (<see cref="TabClicked"/>), a click on its × or a
/// middle click on it (<see cref="CloseRequested"/>), a click on + or a double click on the empty
/// part (<see cref="NewTabRequested"/>), a click on ▾ (<see cref="TabListRequested"/>). Nothing
/// changes until the host shows the result.
/// </para>
/// <para>
/// Nothing in it takes keyboard focus. Tabs that do not fit are scrolled to with the wheel, and the
/// active one is scrolled into view when the active tab, or which tabs there are and in what order,
/// changes.
/// </para>
/// </remarks>
public sealed class TabStrip : Border
{
    private const double StripHeight = 32;

    private const double WheelStep = 60;

    private static readonly Brush StripBrush = Frozen(Color.FromRgb(0xEC, 0xEC, 0xEC));

    private static readonly Brush LineBrush = Frozen(Color.FromRgb(0xC4, 0xC4, 0xC4));

    private static readonly Brush HoverBrush = Frozen(Color.FromRgb(0xE4, 0xE4, 0xE4));

    private static readonly Brush ButtonHoverBrush = Frozen(Color.FromRgb(0xD0, 0xD0, 0xD0));

    private static readonly Brush GlyphBrush = Frozen(Color.FromRgb(0x60, 0x60, 0x60));

    private static readonly Geometry SplitGlyph = Frozen(Geometry.Parse("M0.5,0.5 H11.5 V11.5 H0.5 Z M0.5,6 H11.5"));

    private static readonly Style FlatButton = BuildFlatButton();

    private readonly List<Header> headers = [];

    private readonly StackPanel tabsPanel = new() { Orientation = Orientation.Horizontal };

    private readonly ScrollViewer scroller;

    /// <summary>Whether the last press, and the one before it, were on the strip's empty part.</summary>
    private bool pressedEmpty;

    private bool pressedEmptyBefore;

    /// <summary>The tab the middle button went down on.</summary>
    private int? middlePressed;

    /// <summary>Builds an empty strip.</summary>
    public TabStrip()
    {
        Height = StripHeight;
        Background = StripBrush;
        Focusable = false;

        scroller = new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
            Content = tabsPanel,
        };

        NewTabButton = new Button
        {
            Style = FlatButton,
            Content = "+",
            FontSize = 16,
            Width = 24,
            Height = 22,
            Margin = new Thickness(4, 3, 4, 0),
            ToolTip = "新しいタブ (Ctrl+T)",
        };
        NewTabButton.Click += (_, _) => NewTabRequested?.Invoke(this, EventArgs.Empty);

        TabListButton = new Button
        {
            Style = FlatButton,
            Content = "▾",
            FontSize = 14,
            Width = 24,
            Height = 22,
            Margin = new Thickness(4, 3, 4, 0),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "タブ一覧 (Ctrl+Shift+T)",
        };
        TabListButton.Click += (_, _) => TabListRequested?.Invoke(this, EventArgs.Empty);

        var row = new TabsRow { Margin = new Thickness(4, 0, 0, 0) };
        row.Children.Add(scroller);
        row.Children.Add(NewTabButton);

        // Drawn first, so the active tab, which reaches the bottom, covers its part of the line.
        var content = new Grid();
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var line = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Bottom, Background = LineBrush };
        Grid.SetColumnSpan(line, 2);
        Grid.SetColumn(TabListButton, 1);
        content.Children.Add(line);
        content.Children.Add(row);
        content.Children.Add(TabListButton);
        Child = content;

        PreviewMouseDown += (_, _) =>
        {
            pressedEmptyBefore = pressedEmpty;
            pressedEmpty = false;
        };
        MouseLeftButtonDown += OnEmptyPressed;
        MouseLeave += (_, _) => middlePressed = null;
        PreviewMouseWheel += OnWheel;
    }

    /// <summary>A tab was pressed with the left button.</summary>
    public event EventHandler<TabStripEventArgs>? TabClicked;

    /// <summary>A tab's × was clicked, or the tab was middle-clicked.</summary>
    public event EventHandler<TabStripEventArgs>? CloseRequested;

    /// <summary>+ was clicked, or the empty part of the strip double-clicked.</summary>
    public event EventHandler? NewTabRequested;

    /// <summary>▾ was clicked.</summary>
    public event EventHandler? TabListRequested;

    /// <summary>The + button.</summary>
    public Button NewTabButton { get; }

    /// <summary>The ▾ button at the right end.</summary>
    public Button TabListButton { get; }

    /// <summary>Tabs shown, for tests.</summary>
    public int TabCount => headers.Count;

    /// <summary>How far the tabs are scrolled, for tests.</summary>
    public double ScrollOffset => scroller.HorizontalOffset;

    /// <summary>The header of the tab at <paramref name="index"/>, for tests.</summary>
    public Border TabElement(int index) => headers[index].Root;

    /// <summary>The × of the tab at <paramref name="index"/>, for tests.</summary>
    public Button CloseButton(int index) => headers[index].Close;

    /// <summary>The name of the tab at <paramref name="index"/> as drawn, for tests.</summary>
    public string LabelText(int index)
    {
        var text = string.Empty;
        foreach (var inline in headers[index].Label.Inlines)
        {
            text += ((Run)inline).Text;
        }

        return text;
    }

    /// <summary>Whether the tab at <paramref name="index"/> carries the split icon, for tests.</summary>
    public bool HasSplitIcon(int index) => headers[index].Icon.Visibility == Visibility.Visible;

    /// <summary>
    /// Draws <paramref name="items"/> in order. A tab already shown keeps its header, and only what
    /// differs from the last call is touched: showing the same tabs again does nothing.
    /// </summary>
    public void Show(IReadOnlyList<TabStripItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (IsShown(items))
        {
            return;
        }

        // Read before the headers change: whether the tabs, their order or the active one differ.
        var moved = items.Count != headers.Count;
        for (var i = 0; !moved && i < items.Count; i++)
        {
            moved = items[i].Id != headers[i].Item.Id || items[i].IsActive != headers[i].Item.IsActive;
        }

        for (var i = 0; i < items.Count; i++)
        {
            var at = IndexOf(items[i].Id, i);
            if (at < 0)
            {
                var header = CreateHeader(items[i]);
                headers.Insert(i, header);
                tabsPanel.Children.Insert(i, header.Root);
                continue;
            }

            var found = headers[at];
            if (at != i)
            {
                headers.RemoveAt(at);
                tabsPanel.Children.RemoveAt(at);
                headers.Insert(i, found);
                tabsPanel.Children.Insert(i, found.Root);
            }

            if (found.Item != items[i])
            {
                found.Item = items[i];
                found.Draw();
            }
        }

        // What is left past the end is no longer shown.
        while (headers.Count > items.Count)
        {
            headers.RemoveAt(headers.Count - 1);
            tabsPanel.Children.RemoveAt(tabsPanel.Children.Count - 1);
        }

        if (moved)
        {
            // Once the new headers have been laid out.
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, RevealActive);
        }
    }

    private bool IsShown(IReadOnlyList<TabStripItem> items)
    {
        if (items.Count != headers.Count)
        {
            return false;
        }

        for (var i = 0; i < items.Count; i++)
        {
            if (items[i] != headers[i].Item)
            {
                return false;
            }
        }

        return true;
    }

    private int IndexOf(int id, int from)
    {
        for (var i = from; i < headers.Count; i++)
        {
            if (headers[i].Item.Id == id)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// Scrolls just far enough to show the active tab. By its own arithmetic, not
    /// <c>BringIntoView</c>, whose request would carry on to whatever scrolls outside the strip.
    /// </summary>
    private void RevealActive()
    {
        var active = headers.Find(header => header.Item.IsActive);
        if (active is null || scroller.ActualWidth <= 0)
        {
            return;
        }

        UpdateLayout();
        var left = active.Root.TranslatePoint(default, scroller).X;
        var over = left + active.Root.ActualWidth - scroller.ActualWidth;
        var offset = -tabsPanel.TranslatePoint(default, scroller).X;
        if (left < 0)
        {
            scroller.ScrollToHorizontalOffset(offset + left);
        }
        else if (over > 0)
        {
            scroller.ScrollToHorizontalOffset(offset + Math.Min(over, left));
        }
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        // Handled whether or not there is anything to scroll: nothing outside the strip may move.
        e.Handled = true;
        scroller.ScrollToHorizontalOffset(scroller.HorizontalOffset - (e.Delta / (double)Mouse.MouseWheelDeltaForOneLine * WheelStep));
    }

    /// <summary>
    /// A press that reached the strip itself: tabs and buttons keep theirs. A double click counts only
    /// if its first press was on the empty part too, so a double click on × (which moves what is
    /// under the pointer) does not open a tab.
    /// </summary>
    private void OnEmptyPressed(object sender, MouseButtonEventArgs e)
    {
        pressedEmpty = true;
        e.Handled = true;
        if (e.ClickCount == 2 && pressedEmptyBefore)
        {
            NewTabRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private Header CreateHeader(TabStripItem item)
    {
        var header = new Header(item);
        header.Root.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            TabClicked?.Invoke(this, new TabStripEventArgs(header.Item.Id));
        };
        header.Root.MouseDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Middle)
            {
                middlePressed = header.Item.Id;
                e.Handled = true;
            }
        };
        header.Root.MouseUp += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Middle)
            {
                return;
            }

            var pressed = middlePressed;
            middlePressed = null;
            e.Handled = true;
            if (pressed == header.Item.Id)
            {
                CloseRequested?.Invoke(this, new TabStripEventArgs(header.Item.Id));
            }
        };
        header.Close.Click += (_, _) => CloseRequested?.Invoke(this, new TabStripEventArgs(header.Item.Id));
        header.Draw();
        return header;
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Geometry Frozen(Geometry geometry)
    {
        if (!geometry.IsFrozen)
        {
            geometry.Freeze();
        }

        return geometry;
    }

    /// <summary>A button that is only its glyph until the mouse is over it.</summary>
    private static Style BuildFlatButton()
    {
        var back = new FrameworkElementFactory(typeof(Border), "back");
        back.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        back.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        back.AppendChild(content);

        var template = new ControlTemplate(typeof(Button)) { VisualTree = back };
        var over = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        over.Setters.Add(new Setter(Border.BackgroundProperty, ButtonHoverBrush, "back"));
        template.Triggers.Add(over);

        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        style.Setters.Add(new Setter(Control.ForegroundProperty, GlyphBrush));
        style.Setters.Add(new Setter(UIElement.FocusableProperty, false));
        style.Setters.Add(new Setter(ButtonBase.ClickModeProperty, ClickMode.Release));
        style.Seal();
        return style;
    }

    /// <summary>The elements of one tab and what they were last drawn from.</summary>
    private sealed class Header
    {
        private bool hovered;

        public Header(TabStripItem item)
        {
            Item = item;

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(Label, 1);
            Grid.SetColumn(Close, 2);
            grid.Children.Add(Icon);
            grid.Children.Add(Label);
            grid.Children.Add(Close);

            Root = new Border
            {
                Child = grid,
                CornerRadius = new CornerRadius(5, 5, 0, 0),
                BorderThickness = new Thickness(1, 1, 1, 0),
                Padding = new Thickness(8, 0, 4, 0),
                Margin = new Thickness(0, 3, 1, 0),
                MinWidth = 64,
                MaxWidth = 220,
            };
            Root.MouseEnter += (_, _) => Hover(true);
            Root.MouseLeave += (_, _) => Hover(false);
        }

        public TabStripItem Item { get; set; }

        public Border Root { get; }

        public Shapes.Path Icon { get; } = new()
        {
            Data = SplitGlyph,
            Stroke = GlyphBrush,
            StrokeThickness = 1,
            Width = 12,
            Height = 12,
            Margin = new Thickness(0, 0, 5, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };

        public TextBlock Label { get; } = new()
        {
            FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };

        // Hidden rather than collapsed when not offered, so the tab does not change width.
        public Button Close { get; } = new()
        {
            Style = FlatButton,
            Content = "×",
            FontSize = 14,
            Width = 18,
            Height = 18,
            Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };

        public void Draw()
        {
            Icon.Visibility = Item.IsSplit ? Visibility.Visible : Visibility.Collapsed;
            Label.Inlines.Clear();
            Label.Inlines.Add(new Run(Item.Main) { FontWeight = Item.IsSplit ? FontWeights.SemiBold : FontWeights.Normal });
            if (Item.IsSplit)
            {
                Label.Inlines.Add(new Run(" | " + Item.Rest));
            }

            Root.ToolTip = Item.Tooltip;
            Close.ToolTip = Item.IsActive ? "閉じる (Ctrl+F4)" : "閉じる";
            Paint();
        }

        private void Hover(bool over)
        {
            hovered = over;
            Paint();
        }

        private void Paint()
        {
            // Transparent, not null: the whole header takes the mouse.
            Root.Background = Item.IsActive ? Brushes.White : hovered ? HoverBrush : Brushes.Transparent;
            Root.BorderBrush = Item.IsActive ? LineBrush : Brushes.Transparent;
            Close.Visibility = Item.IsActive || hovered ? Visibility.Visible : Visibility.Hidden;
        }
    }

    /// <summary>
    /// The scrolled tabs and then the + button: the tabs get what the button leaves, and the button
    /// sits right after them. A grid or a dock panel can do one or the other, not both.
    /// </summary>
    private sealed class TabsRow : Panel
    {
        protected override Size MeasureOverride(Size availableSize)
        {
            var tabs = InternalChildren[0];
            var add = InternalChildren[1];
            add.Measure(new Size(double.PositiveInfinity, availableSize.Height));
            tabs.Measure(new Size(Math.Max(0, availableSize.Width - add.DesiredSize.Width), availableSize.Height));
            return new Size(
                Math.Min(availableSize.Width, tabs.DesiredSize.Width + add.DesiredSize.Width),
                Math.Max(tabs.DesiredSize.Height, add.DesiredSize.Height));
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var tabs = InternalChildren[0];
            var add = InternalChildren[1];
            var width = Math.Min(tabs.DesiredSize.Width, Math.Max(0, finalSize.Width - add.DesiredSize.Width));
            tabs.Arrange(new Rect(0, 0, width, finalSize.Height));
            add.Arrange(new Rect(width, 0, add.DesiredSize.Width, finalSize.Height));
            return finalSize;
        }
    }
}

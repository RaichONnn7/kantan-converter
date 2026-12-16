using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using KantanConverter.App.ViewModels;

namespace KantanConverter.App.Views;

/// <summary>
/// View plumbing for the page editor: lazy thumbnails (only tiles in view), drag-to-reorder and shortcuts.
/// All edits go to <see cref="PageEditorViewModel"/>.
/// </summary>
public partial class PageEditorView : UserControl
{
    const string PageDragFormat = "KantanConverter.Pages";
    const double PreloadMargin = 300; // px above/below the viewport that also get thumbnails
    const double AutoScrollZone = 40;

    PageEditorViewModel? _vm;
    ScrollViewer? _scroll;
    bool _visibilityPending;
    Point _dragStart;
    PageThumbViewModel? _pressed;
    bool _deferSelectOnly;

    public PageEditorView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        PageListBox.ItemContainerGenerator.StatusChanged += (_, _) => ScheduleVisibilityUpdate();
        PageListBox.Loaded += (_, _) => ScheduleVisibilityUpdate();
    }

    void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_vm is not null) _vm.PropertyChanged -= OnViewModelPropertyChanged;
        if (_subscribedPages is not null) _subscribedPages.CollectionChanged -= OnPagesChanged;
        _subscribedPages = null;
        _vm = e.NewValue as PageEditorViewModel;
        if (_vm is not null)
        {
            _vm.PropertyChanged += OnViewModelPropertyChanged;
            _subscribedPages = _vm.Pages;
            _subscribedPages.CollectionChanged += OnPagesChanged;
        }
        ScheduleVisibilityUpdate();
    }

    void OnPagesChanged(object? sender, NotifyCollectionChangedEventArgs e) => ScheduleVisibilityUpdate();

    INotifyCollectionChanged? _subscribedPages;

    void OnViewModelPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PageEditorViewModel.Pages) || _vm is null) return;
        if (_subscribedPages is not null) _subscribedPages.CollectionChanged -= OnPagesChanged;
        _subscribedPages = _vm.Pages;
        _subscribedPages.CollectionChanged += OnPagesChanged;
        ScheduleVisibilityUpdate();
    }
    void OnScrollChanged(object sender, ScrollChangedEventArgs e) => ScheduleVisibilityUpdate();
    void OnListSizeChanged(object sender, SizeChangedEventArgs e) => ScheduleVisibilityUpdate();

    // ---- lazy thumbnails ----

    void ScheduleVisibilityUpdate()
    {
        if (_visibilityPending) return;
        _visibilityPending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, UpdateVisibility);
    }

    void UpdateVisibility()
    {
        _visibilityPending = false;
        if (_vm is null || !IsVisible) return;
        _scroll ??= FindChild<ScrollViewer>(PageListBox);
        if (_scroll is null) return;

        var viewport = new Rect(0, -PreloadMargin, _scroll.ViewportWidth, _scroll.ViewportHeight + 2 * PreloadMargin);
        var generator = PageListBox.ItemContainerGenerator;
        for (var i = 0; i < PageListBox.Items.Count; i++)
        {
            if (generator.ContainerFromIndex(i) is not ListBoxItem item || item.DataContext is not PageThumbViewModel tile) continue;
            if (!item.IsVisible || !_scroll.IsAncestorOf(item)) { tile.SetVisible(false); continue; }
            var bounds = item.TransformToAncestor(_scroll).TransformBounds(new Rect(item.RenderSize));
            tile.SetVisible(viewport.IntersectsWith(bounds));
        }
    }

    // ---- drag to reorder ----
    // Mouse-down on an already selected tile would collapse a multi-selection before the drag starts,
    // so that case is deferred to mouse-up (select only that tile if no drag happened).

    void OnListMouseDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(PageListBox);
        _pressed = TileAt(e.OriginalSource as DependencyObject);
        _deferSelectOnly = false;
        if (_pressed is { IsSelected: true } && Keyboard.Modifiers == ModifierKeys.None && e.ClickCount == 1)
        {
            _deferSelectOnly = true;
            PageListBox.Focus();
            e.Handled = true;
        }
    }

    void OnListMouseMove(object sender, MouseEventArgs e)
    {
        if (_pressed is null || e.LeftButton != MouseButtonState.Pressed || _vm is null) return;
        var delta = e.GetPosition(PageListBox) - _dragStart;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        if (!_pressed.IsSelected) _vm.SelectOnly(_pressed);
        _deferSelectOnly = false;
        _pressed = null;
        DragDrop.DoDragDrop(PageListBox, new DataObject(PageDragFormat, true), DragDropEffects.Move);
    }

    void OnListMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_deferSelectOnly && _pressed is not null) _vm?.SelectOnly(_pressed);
        _deferSelectOnly = false;
        _pressed = null;
    }

    void OnListDragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(PageDragFormat)) return; // files bubble up to the window
        e.Effects = DragDropEffects.Move;
        e.Handled = true;

        // WPF does not auto-scroll during drag & drop
        if (_scroll is null) return;
        var y = e.GetPosition(_scroll).Y;
        if (y < AutoScrollZone) _scroll.LineUp();
        else if (y > _scroll.ActualHeight - AutoScrollZone) _scroll.LineDown();
    }

    void OnListDrop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(PageDragFormat) || _vm is null) return;
        e.Handled = true;
        _vm.MoveSelectedTo(InsertIndexAt(e));
    }

    /// <summary>Index to insert before: left half of a tile = before it, right half = after it; empty space = the end.</summary>
    int InsertIndexAt(DragEventArgs e)
    {
        var hit = PageListBox.InputHitTest(e.GetPosition(PageListBox)) as DependencyObject;
        var item = FindAncestor<ListBoxItem>(hit);
        if (item is null) return PageListBox.Items.Count;
        var index = PageListBox.ItemContainerGenerator.IndexFromContainer(item);
        return e.GetPosition(item).X > item.ActualWidth / 2 ? index + 1 : index;
    }

    // ---- preview & shortcuts ----

    void OnListDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_vm is null || TileAt(e.OriginalSource as DependencyObject) is not { } tile) return;
        new PreviewWindow(_vm.Thumbnails, tile.Source, tile.Rotation, tile.Label) { Owner = Window.GetWindow(this) }.Show();
    }

    void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_vm is null || e.OriginalSource is TextBox) return; // keep text editing keys for the file name box
        var ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        var command = (e.Key, ctrl) switch
        {
            (Key.Delete, false) => _vm.DeleteCommand,
            (Key.Z, true) => _vm.UndoCommand,
            (Key.Y, true) => _vm.RedoCommand,
            (Key.Left or Key.Up, true) => _vm.MoveEarlierCommand,
            (Key.Right or Key.Down, true) => _vm.MoveLaterCommand,
            _ => null,
        };
        if (command is null) return;
        if (command.CanExecute(null)) command.Execute(null);
        e.Handled = true;
    }

    // ---- helpers ----

    static PageThumbViewModel? TileAt(DependencyObject? source) =>
        FindAncestor<ListBoxItem>(source)?.DataContext as PageThumbViewModel;

    static T? FindAncestor<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d is not null and not T)
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as T;
    }

    static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) return match;
            if (FindChild<T>(child) is { } found) return found;
        }
        return null;
    }
}

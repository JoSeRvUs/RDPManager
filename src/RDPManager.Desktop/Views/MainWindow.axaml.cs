using System.ComponentModel;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using RDPManager.Desktop.Controls;
using RDPManager.Desktop.ViewModels;
using Serilog;

namespace RDPManager.Desktop.Views;

public partial class MainWindow : ChromeWindow
{
    private const double DefaultPanelWidth = 280;
    private const double MinPanelWidth = 220;
    private const double MaxPanelWidth = 800;
    private const double DragThreshold = 6;

    private MainViewModel? _viewModel;
    private double _panelWidth = DefaultPanelWidth;
    private bool _closeConfirmed;

    private FullScreenBar? _fullScreenBar;

    internal FullScreenBar? FullScreenBarWindow => _fullScreenBar;
    private bool _inFullScreen;
    private bool _applyingFullScreen;
    private WindowState _restoreState;
    private WindowState _beforeMinimized = WindowState.Normal;

    private PixelPoint _restorePosition;
    private Size _restoreSize;
    private Thickness _rootMargin;

    private PointerPressedEventArgs? _dragStartArgs;
    private Point _dragStartPoint;
    private LibraryNodeViewModel? _dragNode;
    private ListBoxItem? _dropHighlight;

    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Opened += OnOpened;
        Opened += (_, _) => UpdateSessionClickTracking();
        Closing += OnClosing;

        Tree.DoubleTapped += OnTreeDoubleTapped;
        Tree.AddHandler(KeyDownEvent, OnTreeKeyDown, RoutingStrategies.Tunnel);
        Tree.AddHandler(PointerPressedEvent, OnTreePointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        Tree.AddHandler(PointerMovedEvent, OnTreePointerMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        Tree.AddHandler(PointerReleasedEvent, (_, _) => _dragStartArgs = null, RoutingStrategies.Tunnel, handledEventsToo: true);
        Tree.AddHandler(DragDrop.DragOverEvent, OnTreeDragOver);
        Tree.AddHandler(DragDrop.DragLeaveEvent, (_, _) => SetDropHighlight(null));
        Tree.AddHandler(DragDrop.DropEvent, OnTreeDrop);

        SearchBox.AddHandler(KeyDownEvent, OnSearchKeyDown, RoutingStrategies.Tunnel);
        ResultList.DoubleTapped += OnSearchResultDoubleTapped;
        ResultList.AddHandler(KeyDownEvent, OnSearchKeyDown, RoutingStrategies.Tunnel);
        ResultList.AddHandler(ContextRequestedEvent, (_, e) =>
            e.Handled = e.Source is StyledElement { DataContext: SearchResultViewModel { Node: null } }, RoutingStrategies.Tunnel); // a typed host has no menu

        SessionTabs.AddHandler(PointerWheelChangedEvent, OnTabsWheel, RoutingStrategies.Tunnel);
        StartTabDragTracking();
        UpdatePanel.AddHandler(Button.ClickEvent, (_, _) =>
        {
            if (_viewModel?.IsUpdateReady == true)
            {
                Dispatcher.UIThread.Post(() => UpdateButton.Flyout?.Hide()); // restarting may ask about open sessions
            }
        }, handledEventsToo: true);
        SessionTabs.LayoutUpdated += (_, _) =>
        {
            if (SessionTabs.ItemsPanelRoot is TabStripPanel strip)
            {
                TabScroll.Follow(strip);
            }
        };
        PanelSplitter.DragCompleted += (_, _) =>
        {
            _panelWidth = Root.ColumnDefinitions[0].ActualWidth;
            _viewModel?.RememberPanelWidth(_panelWidth);
        };
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel.Sessions.CollectionChanged -= OnSessionsChanged;
            _viewModel.SessionDetached -= OnSessionDetached;
            _viewModel.SessionShowRequested -= OnSessionShowRequested;
            _viewModel.OwnWindowFullScreenRequested -= OnOwnWindowFullScreenRequested;
            _viewModel.SearchRequested -= OnSearchRequested;
            _viewModel.RowRevealed -= OnRowRevealed;
            _viewModel.CloseForUpdateRequested -= OnCloseForUpdate;
        }

        _viewModel = DataContext as MainViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            _viewModel.Sessions.CollectionChanged += OnSessionsChanged;
            _viewModel.SessionDetached += OnSessionDetached;
            _viewModel.SessionShowRequested += OnSessionShowRequested;
            _viewModel.OwnWindowFullScreenRequested += OnOwnWindowFullScreenRequested;
            _viewModel.SearchRequested += OnSearchRequested;
            _viewModel.RowRevealed += OnRowRevealed;
            _viewModel.CloseForUpdateRequested += OnCloseForUpdate;
            WatchSessions();
            _viewModel.SessionAreaPixels = SessionAreaPixels;
            _panelWidth = Math.Clamp(_viewModel.SettingsSnapshot.LibraryPaneWidth, MinPanelWidth, MaxPanelWidth);
        }

        UpdatePanelLayout();
    }

    private void OnSessionsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => WatchSessions();

    private void OnSessionShowRequested(object? sender, SessionViewModel session)
    {
        SessionWindows.Find(w => w.Session == session)?.BringToFront();
    }

    private async void OnOpened(object? sender, EventArgs e)
    {
#if !PRODUCTION
        if (Services.DiagnosticHooks.StartOffScreen)
        {
            Position = Services.DiagnosticHooks.OffScreen;
        }

#endif
        if (_viewModel is null)
        {
            return;
        }

        try
        {
            await _viewModel.InitializeAsync();
#if !PRODUCTION
            await Services.DiagnosticHooks.RunAsync(this, _viewModel);
#endif
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Log.Error(ex, "Start-up tasks failed");
        }
    }

    public void ShowFromElsewhere()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = _beforeMinimized;
        }

        Activate();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty && change.GetNewValue<WindowState>() != WindowState.Minimized)
        {
            _beforeMinimized = change.GetNewValue<WindowState>();
        }

        if (change.Property == WindowStateProperty)
        {
            FollowWindowState(change.GetNewValue<WindowState>());
        }

    }

    /// <summary>
    /// In physical pixels; side by side the cell of the newest session. It starts at that size instead of being resized after
    /// sign-in.
    /// </summary>
    private PixelSize SessionAreaPixels()
    {
        var size = SessionArea.Bounds.Size;
        if (_viewModel is { IsGridShown: true } viewModel)
        {
            size = SessionLayoutPanel.Cells(viewModel.Tabs.Count, size)[^1].Deflate(SessionLayoutPanel.Frame).Size;
        }

        return new PixelSize((int)(size.Width * RenderScaling) & ~1, (int)(size.Height * RenderScaling));
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.IsLibraryVisible):
                UpdatePanelLayout();
                break;
            case nameof(MainViewModel.IsFullScreen):
            case nameof(MainViewModel.SpanAllMonitors):
                ArrangeFullScreen();
                break;
            case nameof(MainViewModel.IsGridShown):
                Dispatcher.UIThread.Post(UpdateSessionClickTracking, DispatcherPriority.Background);
                break;
            case nameof(MainViewModel.IsMovingTab) when _viewModel is { IsMovingTab: false } viewModel:
                SessionTabs.SelectedItem = viewModel.SelectedSession; // the list lost it while the tab changed places
                break;
            case nameof(MainViewModel.SelectedSession):
                // Keyboard goes straight into the session after switching tabs.
                Dispatcher.UIThread.Post(FocusSelectedSession, DispatcherPriority.Background);
                break;
        }
    }

    private void ArrangeFullScreen()
    {
        if (_viewModel is not { } vm)
        {
            return;
        }

        vm.IsArrangingFullScreen = true;
        _applyingFullScreen = true;
        try
        {
            ApplyFullScreen();
        }
        finally
        {
            _applyingFullScreen = false;

            // After the window messages of the change have been handled.
            Dispatcher.UIThread.Post(() => vm.IsArrangingFullScreen = false, DispatcherPriority.Background);
        }
    }

    /// <summary>
    /// Windows can end full screen by itself (taskbar, Win+Down). The layout has to follow, or a window without title bar and
    /// buttons stays behind.
    /// </summary>
    private void FollowWindowState(WindowState state)
    {
        if (_inFullScreen && !_applyingFullScreen && _viewModel is { SpanAllMonitors: false } vm && state is WindowState.Normal or WindowState.Maximized)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (_inFullScreen && WindowState is WindowState.Normal or WindowState.Maximized && !vm.SpanAllMonitors)
                {
                    vm.IsFullScreen = false;
                }
            });
        }
    }

    /// <summary>All chrome hides, the session fills the window, and the window covers its monitor (or every monitor).</summary>
    private void ApplyFullScreen()
    {
        var want = _viewModel?.IsFullScreen ?? false;
        if (want && !_inFullScreen)
        {
            _restoreState = WindowState;
            _restorePosition = NormalPosition();
            _restoreSize = new Size(Width, Height);
            _inFullScreen = true;
            if (_fullScreenFrom is { } own)
            {
                // Full screen on the monitor the session's own window is on: this window goes there first.
                WindowState = WindowState.Normal;
                (Width, Height) = (MinWidth, MinHeight);
                Position = (Screens.ScreenFromPoint(own.Position) ?? Screens.Primary)?.WorkingArea.Position ?? own.Position;
            }
        }
        else if (!want && !_inFullScreen)
        {
            return;
        }

        if (want)
        {
            TopLeft.IsVisible = false;
            TopRight.IsVisible = false;
            PanelCard.IsVisible = false;
            PanelSplitter.IsVisible = false;
            Root.RowDefinitions[0].Height = new GridLength(0);
            _rootMargin = Root.Margin;
            Root.Margin = default;
            Grid.SetColumn(SessionArea, 0);
            Grid.SetColumnSpan(SessionArea, 3);

            var area = TargetArea(_viewModel!.SpanAllMonitors);
            if (_viewModel.SpanAllMonitors)
            {
                WindowState = WindowState.Normal;
                WindowDecorations = WindowDecorations.None;
                Position = area.Position;
                Width = area.Width / RenderScaling;
                Height = area.Height / RenderScaling;
            }
            else
            {
                WindowDecorations = WindowDecorations.Full;
                if (WindowState == WindowState.FullScreen)
                {
                    WindowState = WindowState.Normal;
                }

                WindowState = WindowState.FullScreen;
            }

            _fullScreenBar ??= new FullScreenBar(this) { DataContext = _viewModel };
            _fullScreenBar.Attach(area);
            Log.Information("Full screen on ({Area}), all monitors {All}", area, _viewModel.SpanAllMonitors);
        }
        else
        {
            _inFullScreen = false;
            _fullScreenBar?.Detach();
            WindowDecorations = WindowDecorations.Full;
            WindowState = WindowState.Normal;
            Position = _restorePosition;
            Width = _restoreSize.Width;
            Height = _restoreSize.Height;
            WindowState = _restoreState == WindowState.FullScreen ? WindowState.Normal : _restoreState;
            TopLeft.IsVisible = true;
            TopRight.IsVisible = true;
            Root.RowDefinitions[0].Height = new GridLength(36);
            Root.Margin = _rootMargin;
            UpdatePanelLayout();
            Log.Information("Full screen left");
            if (_fullScreenFrom is { } own)
            {
                _fullScreenFrom = null;
                Dispatcher.UIThread.Post(() => ReopenOwnWindow(own));
            }
        }

        Dispatcher.UIThread.Post(FocusSelectedSession, DispatcherPriority.Background);
    }

    /// <summary>Where the window is when it is not maximized (a maximized one reports the corner of its screen).</summary>
    private PixelPoint NormalPosition()
    {
        var placement = new WindowPlacement { Length = Marshal.SizeOf<WindowPlacement>() };
        if (WindowState == WindowState.Normal || TryGetPlatformHandle()?.Handle is not { } window || !GetWindowPlacement(window, ref placement))
        {
            return Position;
        }

        // Windows gives it relative to the working area (next to a taskbar on the left or top).
        var position = new PixelPoint(placement.NormalLeft, placement.NormalTop);
        var screen = Screens.ScreenFromPoint(position) ?? Screens.Primary;
        return screen is null ? position : position + (screen.WorkingArea.Position - screen.Bounds.Position);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPlacement
    {
        public int Length;
        public int Flags;
        public int ShowCommand;
        public int MinimizedX;
        public int MinimizedY;
        public int MaximizedX;
        public int MaximizedY;
        public int NormalLeft;
        public int NormalTop;
        public int NormalRight;
        public int NormalBottom;
    }

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowPlacement(IntPtr hwnd, ref WindowPlacement placement);

    /// <summary>The monitor the window is on, or the union of all monitors (physical pixels).</summary>
    private PixelRect TargetArea(bool allMonitors)
    {
        var screens = Screens;
        if (allMonitors && screens.All.Count > 0)
        {
            var union = screens.All[0].Bounds;
            foreach (var screen in screens.All)
            {
                union = union.Union(screen.Bounds);
            }

            return union;
        }

        return (screens.ScreenFromWindow(this) ?? screens.Primary)?.Bounds ?? new PixelRect(Position, new PixelSize(1280, 800));
    }

    /// <summary>
    /// The left column is as wide as the panel, or as the two buttons while it is hidden, so the tabs start exactly above the
    /// session.
    /// </summary>
    private void UpdatePanelLayout()
    {
        var show = _viewModel?.IsLibraryVisible ?? true;
        var column = Root.ColumnDefinitions[0];
        if (!show && column.ActualWidth > 0 && PanelCard.IsVisible)
        {
            _panelWidth = column.ActualWidth;
        }

        column.MinWidth = show ? MinPanelWidth : 0;
        column.MaxWidth = show ? MaxPanelWidth : double.PositiveInfinity;
        column.Width = show ? new GridLength(_panelWidth) : GridLength.Auto;
        PanelCard.IsVisible = show;
        PanelSplitter.IsVisible = show;
        SearchBox.IsVisible = show;
        SearchButton.IsVisible = !show;
        PanelButton.Classes.Set("small", show); // inside the field
        PanelButton.Margin = new Thickness(0, 0, show ? 8 : 0, 0); // above the "..." of the panel
        Grid.SetColumn(SessionArea, show ? 2 : 0);
        Grid.SetColumnSpan(SessionArea, show ? 1 : 3);
    }

    /// <summary>
    /// Closed only after the click: a button that is taken away while it is being clicked never runs its command.
    /// </summary>
    private void OnCyberArkFlyoutDone(object? sender, RoutedEventArgs e) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(() => CyberArkButton.Flyout?.Hide());

    /// <summary>One notch of the wheel over the tabs: half a tab.</summary>
    private const double WheelStep = 62;

    /// <summary>The mouse wheel (or a touchpad) scrolls the tabs that don't fit; it never changes the session.</summary>
    private void OnTabsWheel(object? sender, PointerWheelEventArgs e)
    {
        if (SessionTabs.ItemsPanelRoot is TabStripPanel strip)
        {
            var delta = Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y) ? e.Delta.X : e.Delta.Y;
            strip.ScrollTo(strip.Offset - (delta * WheelStep));
            e.Handled = true;
        }
    }

    private void OnSearchRequested(object? sender, EventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }, DispatcherPriority.Input);

    /// <summary>After the layout: the tree may only just have taken the place of the results. Its folder comes into sight too.</summary>
    private void OnRowRevealed(object? sender, LibraryNodeViewModel row) => Dispatcher.UIThread.Post(() =>
    {
        if (row.Parent is { } folder)
        {
            Tree.ScrollIntoView(folder);
        }

        Tree.ScrollIntoView(row);
    }, DispatcherPriority.Loaded);

    /// <summary>The arrow keys move through the results while the keyboard stays in the search field.</summary>
    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (_viewModel is not { } viewModel)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Down or Key.Up or Key.PageDown or Key.PageUp when viewModel.IsSearching:
                viewModel.MoveSearchSelection(e.Key switch { Key.Down => 1, Key.Up => -1, Key.PageDown => 10, _ => -10 });
                if (viewModel.SelectedSearchResult is { } item)
                {
                    ResultList.ScrollIntoView(item);
                }

                break;
            case Key.Down when sender == SearchBox:
                Tree.Focus();
                break;
            case Key.Enter when e.KeyModifiers == KeyModifiers.Alt:
                viewModel.EditSearchResultCommand.Execute(null);
                break;
            case Key.Enter:
                viewModel.OpenSearchResultCommand.Execute(null);
                break;
            case Key.Escape:
                viewModel.ClearSearchCommand.Execute(null);
                Tree.Focus();
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    /// <summary>As in the tree: a click selects, a double-click connects.</summary>
    private void OnSearchResultDoubleTapped(object? sender, TappedEventArgs e)
    {
        if ((e.Source as StyledElement)?.DataContext is SearchResultViewModel item)
        {
            _viewModel?.OpenSearchResultCommand.Execute(item);
            e.Handled = true;
        }
    }

    private void OnTreeDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (_viewModel is null || IsInChevron(e.Source))
        {
            return;
        }

        switch (NodeFromSource(e.Source))
        {
            case ConnectionNodeViewModel { IsRenaming: false } connection:
                _viewModel.ConnectCommand.Execute(connection);
                e.Handled = true;
                break;
            case CyberArkNodeViewModel { IsSignedIn: false }:
                _viewModel.SignInToCyberArkCommand.Execute(null);
                e.Handled = true;
                break;
            case { HasChildren: true, IsRenaming: false } container:
                container.IsExpanded = !container.IsExpanded;
                e.Handled = true;
                break;
        }
    }

    private void OnTreeKeyDown(object? sender, KeyEventArgs e)
    {
        if (_viewModel is null || e.Source is TextBox)
        {
            return;
        }

        var node = _viewModel.SelectedNode;
        switch (e.Key)
        {
            case Key.Enter when node is ConnectionNodeViewModel connection:
                _viewModel.ConnectCommand.Execute(connection);
                e.Handled = true;
                break;
            case Key.Enter when node is CyberArkNodeViewModel { IsSignedIn: false }:
                _viewModel.SignInToCyberArkCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Enter when node is { HasChildren: true }:
            case Key.Space when node is { HasChildren: true }:
                node.IsExpanded = !node.IsExpanded;
                e.Handled = true;
                break;
            case Key.Right when node is { HasChildren: true, IsExpanded: false }:
                node.IsExpanded = true;
                e.Handled = true;
                break;
            case Key.Left when node is { HasChildren: true, IsExpanded: true }:
                node.IsExpanded = false;
                e.Handled = true;
                break;
            case Key.Left when node is { Level: > 0 }:
                SelectParent(node);
                e.Handled = true;
                break;
            case Key.F2 when node is not null:
                _viewModel.BeginRenameCommand.Execute(node);
                e.Handled = true;
                break;
            case Key.Delete when node is not null:
                _viewModel.DeleteCommand.Execute(node);
                e.Handled = true;
                break;
        }
    }

    private void SelectParent(LibraryNodeViewModel node)
    {
        if (_viewModel is null || node.Parent is not { } parent)
        {
            return;
        }

        _viewModel.SelectedNode = parent;
        Tree.ScrollIntoView(parent);
    }

    private static bool IsInChevron(object? source)
    {
        for (var visual = source as Visual; visual is not null; visual = visual.GetVisualParent())
        {
            if (visual is Border { Name: "Chevron" })
            {
                return true;
            }

            if (visual is ListBoxItem)
            {
                return false;
            }
        }

        return false;
    }

    // Enter commits, Escape cancels, losing focus commits.

    private void OnRenameKeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not TextBox { DataContext: LibraryNodeViewModel node } || _viewModel is null)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            _viewModel.CommitRename(node);
            Tree.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            MainViewModel.CancelRename(node);
            Tree.Focus();
            e.Handled = true;
        }
    }

    private void OnRenameLostFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is TextBox { DataContext: LibraryNodeViewModel node } && _viewModel is not null)
        {
            _viewModel.CommitRename(node);
        }
    }

    private void OnRenameBoxPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty && sender is TextBox { IsVisible: true } box)
        {
            Dispatcher.UIThread.Post(() =>
            {
                box.Focus();
                box.SelectAll();
            });
        }
    }

    private void OnTreePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(Tree);
        if (!point.Properties.IsLeftButtonPressed || e.Source is TextBox or Button)
        {
            return;
        }

        if (IsInChevron(e.Source) && NodeFromSource(e.Source) is { HasChildren: true } container)
        {
            container.IsExpanded = !container.IsExpanded;
            e.Handled = true;
            return;
        }

        _dragNode = NodeFromSource(e.Source) is { } node and (ConnectionNodeViewModel or FolderNodeViewModel) && node.Level >= 0
            ? node
            : null;
        _dragStartArgs = _dragNode is null ? null : e;
        _dragStartPoint = e.GetPosition(Tree);
    }

    private async void OnTreePointerMoved(object? sender, PointerEventArgs e)
    {
        if (_dragStartArgs is null || _dragNode is null || _viewModel is null)
        {
            return;
        }

        var delta = e.GetPosition(Tree) - _dragStartPoint;
        if (Math.Abs(delta.X) < DragThreshold && Math.Abs(delta.Y) < DragThreshold)
        {
            return;
        }

        var trigger = _dragStartArgs;
        _dragStartArgs = null;
        try
        {
            var data = new DataTransfer();
            data.Add(DataTransferItem.CreateText(_dragNode.Name));
            await DragDrop.DoDragDropAsync(trigger, data, DragDropEffects.Move);
        }
        catch (InvalidOperationException ex)
        {
            Log.Warning(ex, "Drag and drop failed");
        }
        finally
        {
            SetDropHighlight(null);
            _dragNode = null;
        }
    }

    private void OnTreeDragOver(object? sender, DragEventArgs e)
    {
        var (target, item) = DropTarget(e.Source);
        var allowed = _dragNode is not null && _viewModel is not null && _viewModel.CanMove(_dragNode, target);
        e.DragEffects = allowed ? DragDropEffects.Move : DragDropEffects.None;
        SetDropHighlight(allowed ? item : null);
        e.Handled = true;
    }

    private void OnTreeDrop(object? sender, DragEventArgs e)
    {
        var (target, _) = DropTarget(e.Source);
        SetDropHighlight(null);
        if (_dragNode is not null && _viewModel is not null && _viewModel.CanMove(_dragNode, target))
        {
            _viewModel.Move(_dragNode, target);
        }

        e.Handled = true;
    }

    /// <summary>Folder under the pointer (dropping on a connection means its folder; empty space means top level).</summary>
    private (FolderNodeViewModel? Folder, ListBoxItem? Item) DropTarget(object? source)
    {
        var item = (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true);
        return item?.DataContext switch
        {
            FolderNodeViewModel folder => (folder, item),
            ConnectionNodeViewModel connection => (_viewModel?.FindFolderNode(connection.Entry.FolderId), item),
            _ => (null, null),
        };
    }

    private void SetDropHighlight(ListBoxItem? item)
    {
        if (_dropHighlight == item)
        {
            return;
        }

        _dropHighlight?.Classes.Remove("dropTarget");
        _dropHighlight = item;
        _dropHighlight?.Classes.Add("dropTarget");
    }

    private static LibraryNodeViewModel? NodeFromSource(object? source) =>
        (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext as LibraryNodeViewModel
        ?? (source as StyledElement)?.DataContext as LibraryNodeViewModel;

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        Log.Information("Main window closing (reason {Reason}, programmatic {Programmatic})", e.CloseReason, e.IsProgrammatic);
        if (_viewModel is null || _closeConfirmed)
        {
            return;
        }

        var active = _viewModel.ActiveSessionCount;
        if (active == 0)
        {
            _viewModel.CloseAllSessions();
            return;
        }

        e.Cancel = true;
        var confirmed = await new MessageWindow(
            "Close RDPManager",
            $"Open sessions: {active}",
            "Disconnect and close",
            showCancel: true).ShowDialog<bool>(this);
        if (confirmed)
        {
            _closeConfirmed = true;
            _viewModel.CloseAllSessions();

            // Avalonia silently cancels a shutdown while the question is still an open window: the process would stay. So
            // close once it is gone.
            Dispatcher.UIThread.Post(Close);
        }
    }

    /// <summary>The setup of a newer version waits for the app to end. Asked already.</summary>
    private void OnCloseForUpdate(object? sender, EventArgs e)
    {
        _closeConfirmed = true;
        _viewModel?.CloseAllSessions();
        foreach (var dialog in OwnedWindows.ToList())
        {
            dialog.Close(); // the settings, when it was started there; an open dialog would keep the process alive
        }

        Dispatcher.UIThread.Post(Close);
    }

    protected override void OnClosed(EventArgs e)
    {
        UnhookSessionThreads();
        _fullScreenBar?.Close();
        base.OnClosed(e);
        _viewModel?.CloseAllSessions();
        _viewModel?.FlushStorage();
    }
}

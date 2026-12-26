using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Machitan.Config;
using Machitan.Core;
using Machitan.Interop;
using Machitan.Shell;
using Machitan.Visuals;
using Machitan.Widgets;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;
using Windows.Storage.Streams;
using Rectangle = Microsoft.UI.Xaml.Shapes.Rectangle;
using VirtualKey = Windows.System.VirtualKey;

namespace Machitan.Start;

/// <summary>
/// The Start menu: separate floating boxes on a see-through window, 480 DIP tall.
/// Top: the picture's own box (a full rounded square), then the user's box: a greeting
/// with the first name (opens Windows' account
/// settings), the folder buttons chosen in Settings, and the power button (its menu, with
/// icons, holds Lock, the entries chosen in Settings that this PC offers, and always Exit
/// Machitan).
/// Left: search (focused on open, filters both lists) over the pinned apps ("Pin to Start";
/// unpin on hover) in categories the user names, orders and adds (a category's menu: right-
/// click its name or its "..."; an app's "Move to"). Pinned apps drag to any place in any
/// category; an app dragged from All apps is pinned where it is dropped (and stays in All
/// apps). While searching, the matching pins show best first without categories; while
/// searching files, a preview of the pointed file takes their place.
/// Right: All apps: Most used first (Settings, off by default; folds away), then A to Z under
/// letters; a letter opens the letters' grid to jump to another, as in Windows' Start. Each
/// row's "..." button (on hover, always on touch devices, or a right-click) opens Windows'
/// Start menu entries and the app's jump list tasks.
/// No recent items, no widgets.
///
/// Search has two tabs while a query is typed: Apps (apps and actions together, best fit
/// first: the calculator's answer on top, Settings pages, Windows tools, power; see
/// SearchActions; one that asks first asks in the strip at the top, as the power menu does)
/// and Files (FileSearch). "apps:" and "files:" still work as shortcuts for the tabs.
/// There is deliberately no web scope.
/// Everything listed comes from Windows: Start menu shortcuts, store apps, the user's files;
/// Most used is Machitan's own count of apps opened from Start (AppUsage).
/// </summary>
public sealed partial class StartMenuWindow : Window
{
    private const double ColumnsWidthDip = 376 + 8 + 276;
    private const double MenuHeightDip = 480;
    private const double MinMenuWidthDip = 400;
    private const double MinMenuHeightDip = 300;
    private const double PadDip = 8;
    private const double GapToBarDip = 8;

    // Radius scale: 16 large surfaces, 10 medium controls, 8 small inner buttons; search is a capsule.
    private const double LargeRadius = Radii.Large;
    private const double MediumRadius = Radii.Medium;
    private const double SmallRadius = Radii.Small;
    private const double SearchRadius = 20;

    private const double RowIconDip = 24;
    private const double TileIconDip = 32;
    private const double FolderMiniIconDip = 20;
    private const double TileWidthDip = 84;
    private const double TileHeightDip = 88;

    // Dragging (pinned apps, and apps from All apps into Pinned): starts once the pointer moves
    // this far; the pinned box scrolls while the pointer is near its top or bottom.
    private const double DragStartDip = 6;
    private const double DimmedOpacity = 0.35;
    private const double DragScrollEdgeDip = 28;
    private const double DragScrollStepDip = 14;
    private const int MaxFileResults = 40;
    private const int MostUsedCount = 5;
    private const int CategoryNameMax = 40;

    // Opening and closing (Visuals/Motion.cs): Start rises from the bar's side and fades in,
    // and sinks back and fades out, as Windows' Start does.
    private const float OpenFromDip = 40;
    private const int OpenMs = 250;
    private const float CloseToDip = 24;
    private const int CloseMs = 150;

    private static readonly string UnpinGlyph = ((char)0xE77A).ToString();
    private static readonly string MoreGlyph = ((char)0xE712).ToString();
    private static readonly string FileGlyph = ((char)0xE8A5).ToString();
    private static readonly string ExpandedGlyph = ((char)0xE70D).ToString();
    private static readonly string FoldedGlyph = ((char)0xE76C).ToString();

    private const int RenameGlyph = 0xE8AC;
    private const int AddGlyph = 0xE710;
    private const int UpGlyph = 0xE74A;
    private const int DownGlyph = 0xE74B;
    private const int RemoveGlyph = 0xE74D;
    private const int MoveGlyph = 0xE8DE;
    private const int UnpinMenuGlyph = 0xE77A;
    private const int FolderGlyph = 0xE838;
    private const int BackGlyph = 0xE76B;

    /// <summary>The letters of All apps, in Windows' order: "#" (digits, signs and other scripts), then A to Z.</summary>
    private static readonly string[] Letters =
    {
        "#", "A", "B", "C", "D", "E", "F", "G", "H", "I", "J", "K", "L", "M",
        "N", "O", "P", "Q", "R", "S", "T", "U", "V", "W", "X", "Y", "Z",
    };

    private static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    private readonly ShellHost _host;
    private readonly nint _hwnd;
    private readonly WindowCutter _cutter;
    private readonly DispatcherQueueTimer _fileTimer;
    private readonly bool _hasTouch;
    private readonly Dictionary<string, ImageSource> _icons = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<AppRow> _appRows = new();
    private readonly Dictionary<SearchAction, Button> _actionRows = new();
    private readonly List<(PinnedApp Pin, FrameworkElement Tile)> _pinTiles = new();
    private readonly List<(StartAppFolder Folder, FrameworkElement Tile)> _folderTiles = new();
    private readonly List<PinSection> _pinSections = new();
    private readonly List<UIElement> _alphaChildren = new();
    private readonly Dictionary<string, Button> _letterHeaders = new(StringComparer.Ordinal);
    private readonly HashSet<string> _expandedFolders = new(StringComparer.Ordinal);

    /// <summary>An All apps folder row's name text, by folder id, for renaming in place.</summary>
    private readonly Dictionary<string, TextBlock> _folderRowNameBlocks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AppEntry> _byPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly ResultActions _actions;
    private readonly FilePreview _preview;

    private WindowSubclass? _subclass;
    private CancellationTokenSource? _fileSearch;
    private bool _retired;
    private bool _cleanedUp;
    private bool _open;
    private bool _dark = true;
    private string _fillLook = string.Empty;
    private long _closedByFocusLossAt;
    /// <summary>Which of the search tabs is showing: apps (and actions), files, or settings.</summary>
    private enum SearchTab
    {
        Apps,
        Files,
        Settings,
    }

    private SearchTab _tab;

    /// <summary>The current tab was picked by the no-app-match auto-jump, not by Sam.</summary>
    private bool _autoJumped;

    /// <summary>The auto-jump already ran (or Sam picked a tab) for the current query text.</summary>
    private bool _autoJumpDone;

    /// <summary>SwitchTab is stripping a typed prefix from the box; that text change is not typing.</summary>
    private bool _strippingPrefix;

    /// <summary>"apps:" was typed: apps only, no actions.</summary>
    private bool _appsOnly;

    /// <summary>"Update: 0.9.3", first in the top row's folder buttons, while a newer Machitan is known.</summary>
    private Button? _updateBadge;
    private string _query = string.Empty;
    private string _folderLook = string.Empty;
    private string _language = string.Empty;
    private int _popupsOpen;
    private DispatcherQueueTimer? _pressWatch;
    private bool _buttonWasDown;
    private AppRow? _asking;
    private StartAppFolder? _openFolder;
    private TextBlock? _folderNameText;
    private Grid? _folderHeader;
    private string _firstName = string.Empty;
    private bool _mostUsedShown;
    private bool _mostUsedOn;
    private List<UIElement>? _mostUsedRows;
    private DispatcherQueueTimer? _renameTimer;
    private StartPress? _press;
    private StartDrag? _drag;

    /// <summary>The menu's size in DIPs, from its segments' sizes (dragging a segment edge).</summary>
    private double _menuWidthDip = ColumnsWidthDip;
    private double _menuHeightDip = MenuHeightDip;
    private double _leftWidthDip = 376;
    private double _appsWidthDip = 276;
    private double _avatarWidthDip = 56;
    private bool _joinedApplied;

    /// <summary>How far the menu sits from where the bar's alignment would put it (px), after a manual resize.</summary>
    private PointInt32 _placeOffset;
    private ResizeEdges _resizing;
    private SegmentKind _resizingSegment;
    private POINT _resizePoint;
    private RectInt32 _rectFrom;
    private double _leftFrom;
    private double _appsFrom;
    private double _avatarFrom;
    private double _heightFrom;
    private DispatcherQueueTimer? _dragTimer;
    private FontIcon? _mostUsedChevron;
    private Button? _mostUsedHeader;

    private enum SegmentKind
    {
        Avatar,
        Header,
        Search,
        Pinned,
        Apps,
    }

    [Flags]
    private enum ResizeEdges
    {
        None = 0,
        Left = 1,
        Top = 2,
        Right = 4,
        Bottom = 8,
    }

    internal StartMenuWindow(ShellHost host)
    {
        _host = host;
        InitializeComponent();
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        _hasTouch = User32.GetSystemMetrics(User32.SM_MAXIMUMTOUCHES) > 0;

        // Text from the string table (the XAML's own text is the English fallback).
        ApplyChromeText();
        _language = _host.Settings.Current.Language;

        ScrollbarAutoHide.Attach(PinnedScroller);
        ScrollbarAutoHide.Attach(AppsList);
        ScrollbarAutoHide.Attach(FilesList);
        ScrollbarAutoHide.Attach(SettingsList);

        SeeThrough.Prepare(this, _hwnd, alwaysOnTop: true);
        _subclass = new WindowSubclass(_hwnd, OnWindowMessage);

        ShellSettings startSettings = _host.Settings.Current;
        _leftWidthDip = startSettings.StartLeftWidth;
        _appsWidthDip = startSettings.StartAppsWidth;
        _avatarWidthDip = startSettings.StartAvatarWidth;
        _menuHeightDip = startSettings.StartMenuHeight;

        _cutter = new WindowCutter(_hwnd, Root);
        _cutter.Add(SearchBox, SearchRadius);
        _cutter.Add(PinnedBox, LargeRadius);
        _cutter.Add(AppsBox, LargeRadius);
        _cutter.Add(UserStrip, LargeRadius);
        _cutter.Add(AvatarBox, LargeRadius);
        Layout.LayoutUpdated += (_, _) => _cutter.Update();
        ApplySegmentSizes();

        // Every segment resizes by its own edges. The picture, header and search never
        // resize vertically; Pinned and All apps have no bottom grips (the menu sits on
        // the taskbar), so their height drags from the top.
        AddSegmentGrip(AvatarBox, SegmentKind.Avatar, ResizeEdges.Left);
        AddSegmentGrip(AvatarBox, SegmentKind.Avatar, ResizeEdges.Right);
        AddSegmentGrip(UserStrip, SegmentKind.Header, ResizeEdges.Left);
        AddSegmentGrip(UserStrip, SegmentKind.Header, ResizeEdges.Right);
        AddSegmentGrip(SearchBox, SegmentKind.Search, ResizeEdges.Left);
        AddSegmentGrip(SearchBox, SegmentKind.Search, ResizeEdges.Right);
        AddSegmentGrip(PinnedBox, SegmentKind.Pinned, ResizeEdges.Left);
        AddSegmentGrip(PinnedBox, SegmentKind.Pinned, ResizeEdges.Right);
        AddSegmentGrip(PinnedBox, SegmentKind.Pinned, ResizeEdges.Top);
        AddSegmentGrip(PinnedBox, SegmentKind.Pinned, ResizeEdges.Left | ResizeEdges.Top);
        AddSegmentGrip(PinnedBox, SegmentKind.Pinned, ResizeEdges.Right | ResizeEdges.Top);
        AddSegmentGrip(AppsBox, SegmentKind.Apps, ResizeEdges.Left);
        AddSegmentGrip(AppsBox, SegmentKind.Apps, ResizeEdges.Right);
        AddSegmentGrip(AppsBox, SegmentKind.Apps, ResizeEdges.Top);
        AddSegmentGrip(AppsBox, SegmentKind.Apps, ResizeEdges.Left | ResizeEdges.Top);
        AddSegmentGrip(AppsBox, SegmentKind.Apps, ResizeEdges.Right | ResizeEdges.Top);

        // While dragging, moves over Start redraw at once (the drag timer covers the rest).
        Root.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(OnRootDragMoved), true);
        Root.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(OnRootDragReleased), true);

        // The search box is a bare field inside its capsule: no fill or border of its own.
        var clear = new SolidColorBrush(Colors.Transparent);
        foreach (string key in new[]
                 {
                     "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused",
                     "TextControlBorderBrush", "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused",
                 })
        {
            SearchInput.Resources[key] = clear;
        }

        _actions = new ResultActions(host, _hwnd, HideMenu, () => _host.Catalog.RefreshIfStale(ListIconPixels, _dark));
        _preview = new FilePreview(_actions, Scale);
        PreviewHost.Children.Add(_preview);

        _fileTimer = DispatcherQueue.CreateTimer();
        _fileTimer.Interval = TimeSpan.FromMilliseconds(250);
        _fileTimer.IsRepeating = false;
        _fileTimer.Tick += (_, _) => _ = RunFileSearchAsync();

        Activated += OnActivated;
        Closed += (_, _) => CleanUp();
        // Windows switching light/dark changes no Machitan setting. Queued: a running refresh finishes first.
        Root.ActualThemeChanged += (_, _) => DispatcherQueue.TryEnqueue(OnThemeChanged);
        Root.Loaded += (_, _) => OnThemeChanged();

        _host.Catalog.Changed += OnCatalogChanged;
        _host.StartPins.Changed += OnPinsChanged;
        _host.StartFolders.Changed += OnFoldersChanged;
        _host.AllAppsFolders.Changed += OnAllAppsFoldersChanged;
        _host.Settings.Changed += OnSettingsChanged;
        _host.Updates.Changed += ShowUpdateBadge;
        _host.Accent.Changed += ShowUpdateBadge;

        try
        {
            ApplyLook();
            BuildFolders();
            BuildUpdateBadge();
            LoadUser();
            // Folders whose category is gone (a hand-edited file) move to the first one.
            _host.StartFolders.Rehome(GroupIds());
            RebuildApps();
        }
        catch
        {
            // The host drops a menu that failed to build: unhook it so it does not stay subscribed.
            ReleaseFills();
            CleanUp();
            Close();
            throw;
        }
    }

    /// <summary>One category of the pinned apps: its name row, its tiles, and the note shown while it is empty.</summary>
    private sealed class PinSection
    {
        internal PinSection(PinGroup group, StackPanel panel, Grid header, TextBlock title, VariableSizedWrapGrid grid, TextBlock empty)
        {
            Group = group;
            Panel = panel;
            Header = header;
            Title = title;
            TileGrid = grid;
            Empty = empty;
        }

        internal PinGroup Group { get; }

        internal StackPanel Panel { get; }

        internal Grid Header { get; }

        internal TextBlock Title { get; }

        internal VariableSizedWrapGrid TileGrid { get; }

        internal TextBlock Empty { get; }

        /// <summary>Indexes into _pinTiles, in pin order.</summary>
        internal List<int> Tiles { get; } = new();

        /// <summary>Indexes into _folderTiles, in folder order (after the pins).</summary>
        internal List<int> FolderTiles { get; } = new();
    }

    /// <summary>One All apps row: the app, its "..." button, and room for the uninstall question.</summary>
    private sealed class AppRow
    {
        internal AppRow(AppEntry app, Grid row, Button main, Button more)
        {
            App = app;
            Row = row;
            Main = main;
            More = more;
        }

        internal AppEntry App { get; }

        internal Grid Row { get; }

        internal Button Main { get; }

        internal Button More { get; }

        internal FrameworkElement? Question { get; set; }
    }

    internal bool IsOpen => _open;

    /// <summary>
    /// Raised on the UI thread when the menu opens (true) or closes (false). The bar's Start
    /// button keeps its pressed picture while the menu is open (Settings > Start > Start button).
    /// </summary>
    internal static event Action<bool>? OpenChanged;

    /// <summary>Icon size for the app list, in physical pixels (also used to build the catalog).</summary>
    internal int ListIconPixels => IconService.PickSize((int)Math.Ceiling(TileIconDip * Scale()));

    internal bool IsDark => _dark;

    /// <summary>
    /// The Start button. Pressing it while the menu is open first moves focus to the bar,
    /// which closes the menu (see OnActivated) before the click arrives. A click that comes
    /// right after such a close is that same click: it means "close", so the menu stays shut.
    /// </summary>
    internal void Toggle()
    {
        const long SameClickMs = 500;

        if (_open)
        {
            HideMenu();
        }
        else if (Environment.TickCount64 - _closedByFocusLossAt < SameClickMs)
        {
            _closedByFocusLossAt = 0;
        }
        else
        {
            Open();
        }
    }

    /// <summary>The Win key: open or close, with no click to account for (see <see cref="Toggle"/>).</summary>
    internal void ToggleFromKeyboard()
    {
        if (_open)
        {
            HideMenu();
        }
        else
        {
            _host.UsePopupBar(null);
            Open();
        }
    }

    /// <summary>
    /// The chrome labels, read from the string table again: Start is one window, so its labels
    /// follow a language change the next time it opens.
    /// </summary>
    private void ApplyChromeText()
    {
        SearchInput.PlaceholderText = Strings.StartSearchPlaceholder;
        AutomationProperties.SetName(SearchInput, Strings.SearchBoxName);
        PinnedHeader.Text = Upper(Strings.StartPinned);
        AppsHeader.Text = Upper(Strings.StartAllApps);
        AutomationProperties.SetName(UserButton, Strings.StartAccountSettings);
        ToolTipService.SetToolTip(UserButton, Strings.StartAccountSettings);
        AutomationProperties.SetName(PowerButton, Strings.StartPower);
        ToolTipService.SetToolTip(PowerButton, Strings.StartPower);
        AutomationProperties.SetName(AppsList, Strings.StartAllApps);
        AutomationProperties.SetName(FilesList, Strings.SearchFiles);
        AutomationProperties.SetName(SettingsList, Strings.SearchSettings);
        AppsTabText.Text = Strings.SearchApps;
        FilesTabText.Text = Strings.SearchFiles;
        SettingsTabText.Text = Strings.SearchSettings;
        AutomationProperties.SetName(AppsTab, Strings.SearchApps);
        AutomationProperties.SetName(FilesTab, Strings.SearchFiles);
        AutomationProperties.SetName(SettingsTab, Strings.SearchSettings);
    }

    /// <summary>Opens the menu above the bar with the search box focused. Does nothing extra when already open.</summary>
    internal void Open()
    {
        try
        {
            if (_open)
            {
                SearchInput.Focus(FocusState.Programmatic);
                return;
            }

            ApplyChromeText();

            _host.Catalog.RefreshIfStale(ListIconPixels, _dark);

            SearchInput.Text = string.Empty;
            UserName.Text = Greeting();
            HideLetterGrid();
            RebuildMostUsed();
            _tab = SearchTab.Apps;
            _autoJumped = false;
            _autoJumpDone = false;
            ParseQuery();
            ApplyFilter();
            ResetPowerPanel();
            PlaceAboveBar();
            _cutter.Invalidate();

            // Animated: the cut is lifted while the boxes move (else their edges would clip),
            // and the motion starts before the window shows, so its first frame is already the
            // start of it. Still on screen means it was closing: it turns back from where it is.
            Layout.IsHitTestVisible = true;
            if (Motion.IsOn(_host.Settings.Current))
            {
                _cutter.Suspend();
                Action settled = () =>
                {
                    if (_open)
                    {
                        _cutter.Resume();
                    }
                };

                if (User32.IsWindowVisible(_hwnd))
                {
                    Motion.Return(Layout, OpenMs, settled);
                }
                else
                {
                    Motion.Arrive(Layout, FromBarSide(OpenFromDip), OpenMs, settled);
                }
            }
            else
            {
                Motion.Reset(Layout);
                _cutter.Resume();
            }

            User32.ShowWindow(_hwnd, User32.SW_SHOW);
            Activate();

            // Opened by the Win key, Windows may not hand over the keyboard by itself.
            WindowActivator.BringToFront(_hwnd);
            HideFolderView();
            _open = true;
            WatchPresses(true);
            Log.Info("Start menu opened.");
            RaiseOpenChanged(true);

            if (AppsList.Items.Count > 0)
            {
                AppsList.ScrollIntoView(AppsList.Items[0]);
            }
            DispatcherQueue.TryEnqueue(() => SearchInput.Focus(FocusState.Programmatic));
        }
        catch (Exception ex)
        {
            Log.Error("The Start menu could not be opened.", ex);
        }
    }

    internal void HideMenu()
    {
        if (!_open)
        {
            return;
        }

        _press = null;
        if (_resizing != ResizeEdges.None)
        {
            _resizing = ResizeEdges.None;
            _cutter.Resume();
        }

        EndDrag(apply: false);
        _open = false;
        WatchPresses(false);
        _fileSearch?.Cancel();
        if (Motion.IsOn(_host.Settings.Current) && User32.IsWindowVisible(_hwnd))
        {
            // Hidden once it has sunk away; nothing in it takes a click meanwhile.
            Layout.IsHitTestVisible = false;
            _cutter.Suspend();
            Motion.Leave(Layout, FromBarSide(CloseToDip), CloseMs, () =>
            {
                if (!_open)
                {
                    User32.ShowWindow(_hwnd, User32.SW_HIDE);
                }
            });
        }
        else
        {
            User32.ShowWindow(_hwnd, User32.SW_HIDE);
        }

        Log.Info("Start menu closed.");
        RaiseOpenChanged(false);
    }

    /// <summary>Stops the menu's timers and subscriptions, then closes the window for replacement.</summary>
    internal void Retire()
    {
        if (_retired)
        {
            return;
        }

        _retired = true;
        try
        {
            HideMenu();
        }
        catch (Exception ex)
        {
            Log.Warn("Start menu: closing before replacement failed.", ex);
        }

        ReleaseFills();
        CleanUp();
        Close();
    }

    /// <summary>
    /// As the bar does: detaches the acrylic while the window is still open, so this window's
    /// backdrops stop listening for the "transparency is back" signal.
    /// </summary>
    private void ReleaseFills()
    {
        foreach (Grid box in new[] { SearchBox, PinnedBox, AppsBox, UserStrip, AvatarBox })
        {
            if (box.Children.Count > 0 && box.Children[0] is FrameworkElement { Tag: "fill" } fill)
            {
                SurfaceFill.Release(fill);
            }
        }
    }

    private void CleanUp()
    {
        if (_cleanedUp)
        {
            return;
        }

        _cleanedUp = true;
        _fileTimer.Stop();
        _pressWatch?.Stop();
        _renameTimer?.Stop();
        _dragTimer?.Stop();
        _fileSearch?.Cancel();
        Activated -= OnActivated;
        _host.Catalog.Changed -= OnCatalogChanged;
        _host.StartPins.Changed -= OnPinsChanged;
        _host.StartFolders.Changed -= OnFoldersChanged;
        _host.AllAppsFolders.Changed -= OnAllAppsFoldersChanged;
        _host.Settings.Changed -= OnSettingsChanged;
        _host.Updates.Changed -= ShowUpdateBadge;
        _host.Accent.Changed -= ShowUpdateBadge;
        _subclass?.Dispose();
        _subclass = null;
    }

    /// <summary>A distance towards the bar: down for a bottom bar, up for a top bar.</summary>
    private float FromBarSide(float distanceDip)
    {
        return _host.Settings.Current.DockEdge == DockEdge.Top ? -distanceDip : distanceDip;
    }

    private static void RaiseOpenChanged(bool open)
    {
        try
        {
            OpenChanged?.Invoke(open);
        }
        catch (Exception ex)
        {
            Log.Warn("Start menu: a part that follows it opening and closing failed.", ex);
        }
    }

    // ---------------------------------------------------------------- window plumbing

    /// <summary>
    /// A press on another Machitan window (Settings, say) closes Start. Focus loss alone
    /// does not: clicking Settings does not deactivate Start the way clicking another app
    /// does, so, like the flyouts, watch presses while open.
    /// </summary>
    private void WatchPresses(bool open)
    {
        if (!open)
        {
            _pressWatch?.Stop();
            return;
        }

        if (_pressWatch is null)
        {
            _pressWatch = DispatcherQueue.CreateTimer();
            _pressWatch.Interval = TimeSpan.FromMilliseconds(30);
            _pressWatch.IsRepeating = true;
            _pressWatch.Tick += (_, _) => CheckPress();
        }

        _buttonWasDown = AnyButtonDown();
        _pressWatch.Start();
    }

    private void CheckPress()
    {
        bool down = AnyButtonDown();
        bool pressed = down && !_buttonWasDown;
        _buttonWasDown = down;
        if (!pressed || !_open || _popupsOpen > 0 || !User32.GetCursorPos(out POINT at))
        {
            return;
        }

        if (User32.GetWindowRect(_hwnd, out RECT mine) && mine.Contains(at, 0))
        {
            return;
        }

        nint hit = User32.WindowFromPoint(at);
        nint top = hit == 0 ? 0 : User32.GetAncestor(hit, User32.GA_ROOTOWNER);
        if (top == 0 || top == _hwnd)
        {
            return;
        }

        nint popup = User32.GetAncestor(hit, User32.GA_ROOT);
        if (WindowInfo.GetClassName(popup).StartsWith("Xaml_WindowedPopup", StringComparison.Ordinal))
        {
            return;
        }

        User32.GetWindowThreadProcessId(top, out uint processId);
        if (processId != (uint)Environment.ProcessId)
        {
            return;
        }

        Log.Info("Start menu: closed by a press on another part of Machitan.");
        HideMenu();
        _closedByFocusLossAt = Environment.TickCount64;
    }

    private static bool AnyButtonDown()
    {
        return (User32.GetAsyncKeyState(User32.VK_LBUTTON) & 0x8000) != 0
            || (User32.GetAsyncKeyState(User32.VK_RBUTTON) & 0x8000) != 0;
    }

    private void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        // A click anywhere else closes the menu, like Windows' own Start. Start's own menus
        // ("...", power) are windows of their own: focus moving to them is not "elsewhere".
        if (args.WindowActivationState == WindowActivationState.Deactivated && _open
            && _popupsOpen == 0 && !OwnsForeground())
        {
            HideMenu();
            _closedByFocusLossAt = Environment.TickCount64;
        }
    }

    /// <summary>True when the foreground window is Start or one of its menus.</summary>
    private bool OwnsForeground()
    {
        nint foreground = User32.GetForegroundWindow();
        return foreground == _hwnd
            || (foreground != 0 && User32.GetAncestor(foreground, User32.GA_ROOTOWNER) == _hwnd);
    }

    /// <summary>
    /// Opens one of Start's menus. While it is open, Start does not close on focus loss; once it
    /// closes, Start closes too if the click that closed it went to another window.
    /// </summary>
    private void ShowPopup(FlyoutBase menu, FrameworkElement target, FlyoutShowOptions options)
    {
        menu.Opening += (_, _) => _popupsOpen++;
        menu.Closed += (_, _) =>
        {
            _popupsOpen = Math.Max(0, _popupsOpen - 1);
            DispatcherQueue.TryEnqueue(() =>
            {
                if (_open && _popupsOpen == 0 && !OwnsForeground())
                {
                    HideMenu();
                    _closedByFocusLossAt = Environment.TickCount64;
                }
            });
        };
        menu.ShowAt(target, options);
    }

    private bool OnWindowMessage(uint message, nint wParam, nint lParam, out nint result)
    {
        return SeeThrough.TryHandleErase(_hwnd, message, wParam, out result);
    }

    private void OnRootKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Escape)
        {
            return;
        }

        e.Handled = true;
        if (_drag is not null)
        {
            EndDrag(apply: false);
        }
        else if (LetterGrid.Visibility == Visibility.Visible)
        {
            HideLetterGrid();
        }
        else if (_asking is AppRow row)
        {
            EndQuestion(row);
        }
        else if (PowerPanel.Children.Count > 0)
        {
            ResetPowerPanel();
        }
        else
        {
            HideMenu();
        }
    }

    /// <summary>
    /// Lines the boxes up with the bar the way the bar is aligned, 8 DIP above it (below a
    /// top bar). The same rule places the calendar and quick settings (PopupPlacement).
    /// </summary>
    private void PlaceAboveBar()
    {
        uint anchorDpi = User32.GetDpiForWindow(_host.PopupBarHandle);
        double scale = anchorDpi == 0 ? Scale() : anchorDpi / 96.0;
        int pad = (int)Math.Round(PadDip * scale);
        int gap = (int)Math.Round(GapToBarDip * scale);
        int width = (int)Math.Round((_menuWidthDip + (2 * PadDip)) * scale);
        int height = (int)Math.Round((_menuHeightDip + (2 * PadDip)) * scale);
        RectInt32 rect = PopupPlacement.BesideBar(_host, width, height, pad, gap);
        if (_placeOffset.X != 0 || _placeOffset.Y != 0)
        {
            int x = rect.X + _placeOffset.X;
            int y = rect.Y + _placeOffset.Y;
            if (User32.TryGetWorkArea(_host.PopupBarHandle, out RECT area))
            {
                x = Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - rect.Width));
                y = Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - rect.Height));
            }

            rect = new RectInt32(x, y, rect.Width, rect.Height);
        }

        AppWindow.MoveAndResize(rect);
    }

    /// <summary>The segments' sizes applied to the layout; the menu's width follows them.</summary>
    private void ApplySegmentSizes()
    {
        Layout.ColumnDefinitions[0].Width = new GridLength(_leftWidthDip);
        Layout.ColumnDefinitions[1].Width = new GridLength(_appsWidthDip);
        // A circular picture is square whatever width is stored; the stored width
        // comes back when circular is turned off again.
        bool circular = _host.Settings.Current.StartProfileCircular;
        AvatarBox.Width = circular ? 56 : _avatarWidthDip;
        _menuWidthDip = _leftWidthDip + 8 + _appsWidthDip;

        bool joined = _host.Settings.Current.StartProfileJoined;
        TopStrip.ColumnSpacing = joined ? 0 : 8;
        // The box fill and the cut stay rounded-square; only the picture itself
        // goes round, and round wins over the joined seam's square corners.
        // Circular sits inset in the box, like the old iteration, not full-bleed:
        // a 40 DIP circle centred in the 56 DIP strip.
        var avatarRadius = circular
            ? new CornerRadius(20)
            : joined
                ? new CornerRadius(LargeRadius, 0, 0, LargeRadius)
                : new CornerRadius(LargeRadius);
        AvatarButton.CornerRadius = avatarRadius;
        AvatarButton.Margin = circular ? new Thickness(8) : new Thickness(0);
        AvatarPictureBorder.CornerRadius = avatarRadius;
        if (joined != _joinedApplied)
        {
            _joinedApplied = joined;
            if (joined)
            {
                _cutter.Remove(AvatarBox);
                _cutter.Remove(UserStrip);
                _cutter.Add(TopStrip, LargeRadius);
            }
            else
            {
                _cutter.Remove(TopStrip);
                _cutter.Add(UserStrip, LargeRadius);
                _cutter.Add(AvatarBox, LargeRadius);
            }

            _cutter.Invalidate();
        }
    }

    /// <summary>An invisible strip on one segment's edge that drags that segment's size.</summary>
    private void AddSegmentGrip(Grid box, SegmentKind segment, ResizeEdges edges)
    {
        bool corner = edges is (ResizeEdges.Left | ResizeEdges.Top) or (ResizeEdges.Right | ResizeEdges.Top);
        var shape = corner
            ? (edges & ResizeEdges.Left) != 0
                ? InputSystemCursorShape.SizeNorthwestSoutheast
                : InputSystemCursorShape.SizeNortheastSouthwest
            : edges == ResizeEdges.Top
                ? InputSystemCursorShape.SizeNorthSouth
                : InputSystemCursorShape.SizeWestEast;
        var grip = new SizeGrip(shape)
        {
            Width = corner ? 12 : 8,
            Height = corner ? 12 : 8,
            Background = new SolidColorBrush(Colors.Transparent),
            HorizontalAlignment = (edges & ResizeEdges.Left) != 0
                ? HorizontalAlignment.Left
                : (edges & ResizeEdges.Right) != 0
                    ? HorizontalAlignment.Right
                    : HorizontalAlignment.Stretch,
            VerticalAlignment = (edges & ResizeEdges.Top) != 0
                ? VerticalAlignment.Top
                : VerticalAlignment.Stretch,
        };
        if (edges == ResizeEdges.Top)
        {
            grip.Width = double.NaN;
        }
        else if (!corner)
        {
            grip.Height = double.NaN;
        }

        grip.PointerPressed += (_, e) =>
        {
            if (_resizing != ResizeEdges.None || !e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed
                || !User32.GetCursorPos(out POINT at) || !grip.CapturePointer(e.Pointer))
            {
                return;
            }

            _resizing = edges;
            _resizingSegment = segment;
            _resizePoint = at;
            _rectFrom = new RectInt32(AppWindow.Position.X, AppWindow.Position.Y,
                AppWindow.Size.Width, AppWindow.Size.Height);
            _leftFrom = _leftWidthDip;
            _appsFrom = _appsWidthDip;
            _avatarFrom = _avatarWidthDip;
            _heightFrom = _menuHeightDip;
            _cutter.Suspend();
            e.Handled = true;
        };
        grip.PointerMoved += (_, e) =>
        {
            if (_resizing != ResizeEdges.None)
            {
                ResizeSegment();
                e.Handled = true;
            }
        };
        grip.PointerReleased += (_, e) =>
        {
            grip.ReleasePointerCapture(e.Pointer);
            EndResize();
            e.Handled = true;
        };
        grip.PointerCaptureLost += (_, _) => EndResize();
        if ((segment == SegmentKind.Avatar && edges is ResizeEdges.Left or ResizeEdges.Right)
            || (segment == SegmentKind.Header && edges == ResizeEdges.Left))
        {
            // Double-clicking the picture's side border makes it square again.
            grip.DoubleTapped += (_, e) =>
            {
                _avatarWidthDip = 56;
                ApplySegmentSizes();
                _host.Settings.Update(s => s.StartAvatarWidth = 56);
                PlaceAboveBar();
                e.Handled = true;
            };
        }

        box.Children.Add(grip);
    }

    /// <summary>
    /// While dragging a segment edge: that segment follows the pointer. A divider between
    /// two segments moves size from one to the other; an outer edge grows the menu; the
    /// Pinned/All apps top edge grows the menu's height with the bottom staying put.
    /// </summary>
    private void ResizeSegment()
    {
        if (!User32.GetCursorPos(out POINT at))
        {
            return;
        }

        double scale = Scale();
        double dx = (at.X - _resizePoint.X) / scale;
        double dy = (at.Y - _resizePoint.Y) / scale;
        bool left = (_resizing & ResizeEdges.Left) != 0;
        bool right = (_resizing & ResizeEdges.Right) != 0;
        bool top = (_resizing & ResizeEdges.Top) != 0;
        bool anchorRight = false;

        _leftWidthDip = _leftFrom;
        _appsWidthDip = _appsFrom;
        _avatarWidthDip = _avatarFrom;
        _menuHeightDip = _heightFrom;

        if ((_resizingSegment == SegmentKind.Avatar && right)
            || (_resizingSegment == SegmentKind.Header && left))
        {
            // The divider between the picture and the greeting.
            _avatarWidthDip = Math.Clamp(_avatarFrom + dx, 40, 120);
        }
        else if (left && _resizingSegment is SegmentKind.Avatar or SegmentKind.Search or SegmentKind.Pinned)
        {
            _leftWidthDip = Math.Clamp(_leftFrom - dx,
                ShellSettings.MinStartColumnWidth, ShellSettings.MaxStartColumnWidth);
            anchorRight = true;
        }
        else if (right && _resizingSegment is SegmentKind.Header or SegmentKind.Apps)
        {
            _appsWidthDip = Math.Clamp(_appsFrom + dx,
                ShellSettings.MinStartColumnWidth, ShellSettings.MaxStartColumnWidth);
        }
        else if (((_resizingSegment is SegmentKind.Search or SegmentKind.Pinned) && right)
            || (_resizingSegment == SegmentKind.Apps && left))
        {
            // The divider between the left column and All apps.
            double moved = Math.Clamp(dx,
                ShellSettings.MinStartColumnWidth - _leftFrom,
                _appsFrom - ShellSettings.MinStartColumnWidth);
            moved = Math.Clamp(moved,
                _leftFrom - ShellSettings.MaxStartColumnWidth,
                ShellSettings.MaxStartColumnWidth - _appsFrom);
            _leftWidthDip = _leftFrom + moved;
            _appsWidthDip = _appsFrom - moved;
        }

        if (top)
        {
            _menuHeightDip = Math.Clamp(_heightFrom - dy, MinMenuHeightDip, 1200);
        }

        ApplySegmentSizes();
        int width = (int)Math.Round((_menuWidthDip + (2 * PadDip)) * scale);
        int height = (int)Math.Round((_menuHeightDip + (2 * PadDip)) * scale);
        int x = anchorRight ? _rectFrom.X + _rectFrom.Width - width : _rectFrom.X;
        int y = _rectFrom.Y + _rectFrom.Height - height;
        if (CenteredOnBar())
        {
            RectInt32 ideal = PopupPlacement.BesideBar(_host, width, height,
                (int)Math.Round(PadDip * scale), (int)Math.Round(GapToBarDip * scale));
            x = ideal.X;
            y = ideal.Y;
        }

        AppWindow.MoveAndResize(new RectInt32(x, y, width, height));
    }

    private void EndResize()
    {
        if (_resizing == ResizeEdges.None)
        {
            return;
        }

        _resizing = ResizeEdges.None;
        _cutter.Resume();

        // The segment sizes are settings, so the menu keeps its shape next time.
        int left = (int)Math.Round(_leftWidthDip);
        int apps = (int)Math.Round(_appsWidthDip);
        int avatar = (int)Math.Round(_avatarWidthDip);
        int height = (int)Math.Round(_menuHeightDip);
        bool circular = _host.Settings.Current.StartProfileCircular;
        _host.Settings.Update(s =>
        {
            s.StartLeftWidth = left;
            s.StartAppsWidth = apps;
            if (!circular)
            {
                // While circular the box is forced square; dragging its edge must
                // not overwrite the width stored for the rounded-square shape.
                s.StartAvatarWidth = avatar;
            }

            s.StartMenuHeight = height;
        });

        try
        {
            double scale = Scale();
            int pad = (int)Math.Round(PadDip * scale);
            int gap = (int)Math.Round(GapToBarDip * scale);
            int width = (int)Math.Round((_menuWidthDip + (2 * PadDip)) * scale);
            int heightPx = (int)Math.Round((_menuHeightDip + (2 * PadDip)) * scale);
            RectInt32 ideal = PopupPlacement.BesideBar(_host, width, heightPx, pad, gap);
            PointInt32 pos = AppWindow.Position;
            _placeOffset = CenteredOnBar()
                ? default
                : new PointInt32(pos.X - ideal.X, pos.Y - ideal.Y);
            PlaceAboveBar();
        }
        catch (Exception ex)
        {
            Log.Warn("The Start menu could not keep its dragged position.", ex);
        }
    }

    /// <summary>Same rule BesideBar uses: centred unless Classic mode or a side alignment.</summary>
    private bool CenteredOnBar()
    {
        ShellSettings settings = _host.Settings.Current;
        return settings.TaskbarMode != TaskbarMode.Classic && settings.DockAlignment == DockAlignment.Center;
    }

    private double Scale()
    {
        uint dpi = User32.GetDpiForWindow(_hwnd);
        return (dpi == 0 ? 96 : dpi) / 96.0;
    }

    // ---------------------------------------------------------------- look

    private void OnSettingsChanged()
    {
        ShellSettings current = _host.Settings.Current;
        if (_resizing == ResizeEdges.None)
        {
            _leftWidthDip = current.StartLeftWidth;
            _appsWidthDip = current.StartAppsWidth;
            _avatarWidthDip = current.StartAvatarWidth;
            _menuHeightDip = current.StartMenuHeight;
            ApplySegmentSizes();
        }

        ApplyLook();

        // SearchActions makes a new list after a settings change: drop the old rows.
        _actionRows.Clear();
        if (current.Language != _language)
        {
            // Rows, headings and folder buttons keep their text: build them again.
            _language = current.Language;
            _folderLook = string.Empty;
            ApplyChromeText();
            RebuildApps();
            ShowUpdateBadge();
        }

        BuildFolders();
        ShellSettings settings = _host.Settings.Current;
        _host.Usage.SetOn(settings.StartMostUsed);
        if (settings.StartMostUsed != _mostUsedOn)
        {
            RebuildMostUsed();
            ApplyFilter();
        }
        else
        {
            ApplyMostUsedFold();
        }
    }

    private void OnThemeChanged()
    {
        try
        {
            if (!_cleanedUp)
            {
                ApplyLook();
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Start: the new theme could not be applied.", ex);
        }
    }

    private void ApplyLook()
    {
        ShellSettings settings = _host.Settings.Current;
        Root.RequestedTheme = settings.Theme switch
        {
            ThemeMode.Dark => ElementTheme.Dark,
            ThemeMode.Light => ElementTheme.Light,
            _ => ElementTheme.Default,
        };

        _dark = settings.Theme switch
        {
            ThemeMode.Dark => true,
            ThemeMode.Light => false,
            _ => Root.ActualTheme == ElementTheme.Dark
                || (Root.ActualTheme == ElementTheme.Default && Application.Current.RequestedTheme == ApplicationTheme.Dark),
        };

        // Replace the fills only when their look changes, not on every settings change.
        string fillLook = settings.EnableAcrylic + "|" + settings.Opacity.ToString(CultureInfo.InvariantCulture)
            + "|" + _dark + "|" + settings.StartProfileJoined + "|" + settings.StartProfileCircular;
        if (fillLook == _fillLook)
        {
            return;
        }

        _fillLook = fillLook;
        SetFill(SearchBox, settings, new CornerRadius(SearchRadius));
        SetFill(PinnedBox, settings, new CornerRadius(LargeRadius));
        SetFill(AppsBox, settings, new CornerRadius(LargeRadius));
        SetFill(UserStrip, settings, settings.StartProfileJoined
            ? new CornerRadius(0, LargeRadius, LargeRadius, 0)
            : new CornerRadius(LargeRadius));
        SetFill(AvatarBox, settings, settings.StartProfileJoined
            ? new CornerRadius(LargeRadius, 0, 0, LargeRadius)
            : new CornerRadius(LargeRadius));
    }

    /// <summary>Puts a fresh fill behind the box's content (replacing an earlier one).</summary>
    private void SetFill(Grid box, ShellSettings settings, CornerRadius radius)
    {
        if (box.Children.Count > 0 && box.Children[0] is FrameworkElement { Tag: "fill" } old)
        {
            // Detached on the UI thread before it is dropped.
            SurfaceFill.Release(old);
            box.Children.RemoveAt(0);
        }

        FrameworkElement fill = SurfaceFill.Create(settings, _dark, radius);
        fill.Tag = "fill";
        box.Children.Insert(0, fill);
    }
}
